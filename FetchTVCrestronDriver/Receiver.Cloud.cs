// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// The Commons Clause and system integration exception in LICENSE apply.

using FetchTVClient;

namespace FetchTVCrestronDriver;

public sealed partial class Receiver
	{
	// A session survives a reconnect. Each successful login owns a fresh link,
	// command FIFO and cancellation scope. Only that link can publish its reports.
	private sealed class Connection (FetchRemote remote, CancellationTokenSource stop)
		{
		internal readonly FetchRemote _remote = remote;
		internal readonly CancellationTokenSource _stop = stop;
		internal readonly ControlLink _link = new (DateTime.UtcNow);
		internal FetchCommands? _commands;
		}

	private enum CloudStep
		{
		Connect, Backoff, Rejected, UnknownTerminal, Stop
		}

	private async Task RunAsync (Session session)
		{
		CancellationToken token = session._stop.Token;
		var jitter = new Random (Guid.NewGuid ().GetHashCode ());
		var device = Guid.NewGuid ().ToString ("N")[..16];
		CloudStep step = CloudStep.Connect;
		while (!token.IsCancellationRequested)
			{
			switch (step)
				{
				case CloudStep.Connect:
					step = await ConnectOnceAsync (session, device).ConfigureAwait (false);
					break;
				case CloudStep.Backoff:
					int remaining = await _loop.ReadAsync (() =>
					{
						if (_current != session || Disposed || token.IsCancellationRequested)
							{
							return -1;
							}

						LoseControl (session, "Reconnecting to Fetch");
						session._timeline.Mark (session._clock.ElapsedMilliseconds, "Wait");
						++session._failures;
						return session._retry.RemainingDelayMs (session._failures, session._clock.ElapsedMilliseconds);
					}).ConfigureAwait (false);
					if (remaining < 0)
						{
						return;
						}

					int delay = remaining + jitter.Next (0, 500);
					try
						{
						_ = await session._retry.WaitAsync (delay, token).ConfigureAwait (false);
						}
					catch (OperationCanceledException) when (token.IsCancellationRequested)
						{
						return;
						}

					step = CloudStep.Connect;
					break;
				case CloudStep.Rejected:
				case CloudStep.UnknownTerminal:
					_ = await _loop.ReadAsync (() =>
					{
						RecordFailure (session, step == CloudStep.Rejected ? CloudFault.SignInRejected : CloudFault.TerminalNotFound);
						return true;
					}).ConfigureAwait (false);
					session._stop.Cancel ();
					_loop.Post (() => Publish (session, new BoxState (), step == CloudStep.Rejected
						? "Sign-in rejected. Check settings." : "Enter a unique terminal ID"));
					return;
				case CloudStep.Stop:
					return;
				}
			}
		}

	private async Task<CloudStep> ConnectOnceAsync (Session session, string device)
		{
		CancellationToken token = session._stop.Token;
		bool connecting = true;
		using var stop = CancellationTokenSource.CreateLinkedTokenSource (token);
		try
			{
			token.ThrowIfCancellationRequested ();
			long started = session._clock.ElapsedMilliseconds;
			_loop.Post (() =>
			{
				if (_current != session || Disposed || token.IsCancellationRequested)
					{
					return;
					}

				session._timeline.Mark (started, "Connect");
				if (_incident.Open)
					{
					SetIncident (_incident.Connecting ());
					}

				if (session._cloudLostAt == null)
					{
					UpdateStatus (session, "Connecting to Fetch. Control unavailable.");
					}
			});
			using FetchRemote remote = await FetchRemote.ConnectAsync (session._code, session._pin, device, stop.Token).ConfigureAwait (false);
			Terminal? target = Resolve (remote.Terminals, session._target);
			if (target == null)
				{
				return CloudStep.UnknownTerminal;
				}

			var socket = new Connection (remote, stop);
			if (!await _loop.ReadAsync (() =>
			{
				if (_current != session || Disposed || token.IsCancellationRequested)
					{
					return false;
					}

				// A cloud-only outage has no LAN return edge to trigger a second request.
				socket._link.ProbeFirstReport = session._retry.ProbeFirstReport (session._cloudLostAt.HasValue || _incident.Open);
				long opened = session._clock.ElapsedMilliseconds;
				session._timeline.Before (opened, "Open");
				session._timeline.Mark (opened, "Open");
				session._active = socket;
				socket._commands = new FetchCommands (_loop,
						() => _current == session && session._active == socket && CanControl (session),
						e => CommandFailed (session, socket, e), () => _state.Playback);
				return true;
			}).ConfigureAwait (false))
				{
				return CloudStep.Stop;
				}

			connecting = false;
			await MonitorSocketAsync (session, socket, target.Id).ConfigureAwait (false);
			}
		catch (Exception) when (token.IsCancellationRequested)
			{
			return CloudStep.Stop;
			}
		catch (SignInException)
			{
			return CloudStep.Rejected;
			}
		catch (OperationCanceledException) when (stop.IsCancellationRequested)
			{
			}
		catch (Exception e)
			{
			if (connecting)
				{
				CloudFault fault = CloudIncident.Classify (e, true);
				_loop.Post (() => RecordFailure (session, fault));
				}

			_log.Warning ("Fetch connection interrupted (" + e.GetType ().Name + ").");
			}

		return CloudStep.Backoff;
		}

	private async Task MonitorSocketAsync (Session session, Connection socket, string terminal)
		{
		CancellationToken token = socket._stop.Token;
		FetchRemote remote = socket._remote;
		void Changed (BoxState report)
			{
			long received = session._clock.ElapsedMilliseconds;
			_loop.Post (() => ProcessReport (report, received));
			}

		void ProcessReport (BoxState report, long received)
			{
			if (_current != session || session._active != socket || socket._link.Closed || Disposed || token.IsCancellationRequested)
				{
				return;
				}

			bool recovering = socket._link.State == ControlLink.Phase.Recovering;
			bool lateFirst = socket._link.State == ControlLink.Phase.FirstWait;
			DateTime? priorDue = socket._link.ProbeDue;
			if (report.Online && socket._link.Accept (report.ReportUtc, DateTime.UtcNow))
				{
				socket._commands?.Observe (report.Playback);
				long accepted = session._clock.ElapsedMilliseconds;
				if (lateFirst)
					{
					session._timeline.Mark (accepted, "LateFirst");
					}
				else if (recovering)
					{
					session._timeline.Mark (accepted, "SameLink");
					}

				Publish (session, report, "Receiver reporting. Control ready.");
				if (priorDue != socket._link.ProbeDue)
					{
					session._timeline.Report (received, accepted);
					}
				}
			else if (!report.Online && _lastReady && session._cloudLostAt == null)
				{
				LoseControl (session, "Feedback lost", CloudFault.FeedbackLost);
				}
			}

		CloudFault failure = CloudFault.MonitorStopped;
		Task monitor = Task.CompletedTask;
		remote.Changed += Changed;
		try
			{
			monitor = remote.MonitorAsync (terminal, token);
			while (!monitor.IsCompleted && !token.IsCancellationRequested)
				{
				long queued = session._clock.ElapsedMilliseconds;
				(ControlLink.Step step, TimeSpan wait, Task? wake) = await _loop.ReadAsync (() =>
				{
					if (session._active != socket || _current != session || token.IsCancellationRequested)
						{
						return (ControlLink.Step.Reconnect, TimeSpan.Zero, (Task?)null);
						}

					DateTime now = DateTime.UtcNow;
					DateTime? due = socket._link.ProbeDue;
					ControlLink.Step action = socket._link.Tick (now);
					long tick = session._clock.ElapsedMilliseconds;
					if (action != ControlLink.Step.Wait)
						{
						if (due.HasValue && action != ControlLink.Step.LanProbe)
							{
							session._timeline.Before (tick - (long)(now - due.Value).TotalMilliseconds, "ProbeDue");
							}

						session._timeline.Before (queued, "Queued");
						session._timeline.Before (tick, "Tick");
						}

					if (action is ControlLink.Step.Probe or ControlLink.Step.FirstProbe or ControlLink.Step.LanProbe)
						{
						session._timeline.Mark (tick, action.ToString ());
						}

					if (action == ControlLink.Step.Reconnect && session._cloudLostAt.HasValue &&
							session._retry.ListenDuringBackoff (socket._link, now, session._failures, tick))
						{
						action = ControlLink.Step.Wait;
						session._timeline.Mark (tick, "FirstWait");
						SetTimeline (session._timeline.Snapshot ());
						}
					else if (action == ControlLink.Step.Suspend)
						{
						socket._commands?.DiscardPending ();
						MarkUnavailable (session, "Waiting for receiver feedback", CloudFault.ReceiverReplyTimeout);
						session._timeline.Mark (session._clock.ElapsedMilliseconds, "Listening");
						SetTimeline (session._timeline.Snapshot ());
						}
					else if (action == ControlLink.Step.Reconnect)
						{
						session._timeline.Mark (session._clock.ElapsedMilliseconds, "Timeout");
						LoseControl (session, "Receiver reply timed out", socket._link.Reported ? CloudFault.ReceiverReplyTimeout : CloudFault.FirstReportTimeout);
						}

					return (action, socket._link.Delay (now), socket._link.Wake);
				}).ConfigureAwait (false);
				if (step == ControlLink.Step.Reconnect)
					{
					return;
					}

				if (step is ControlLink.Step.Probe or ControlLink.Step.FirstProbe or ControlLink.Step.LanProbe)
					{
					bool initial = step is ControlLink.Step.FirstProbe or ControlLink.Step.LanProbe;
					TimeSpan budget = initial
						? socket._link.FirstReportBudget (DateTime.UtcNow)
						: TimeSpan.FromSeconds (9);
					if (budget == TimeSpan.Zero)
						{
						continue;
						}

					using var deadline = CancellationTokenSource.CreateLinkedTokenSource (token);
					deadline.CancelAfter (budget);
					long requested = session._clock.ElapsedMilliseconds;
					string outcome = "RefreshFault";
					try
						{
						BoxState? reply = await remote.RefreshAsync (deadline.Token).ConfigureAwait (false);
						outcome = reply == null ? "NoReply" : "Reply";
						}
					catch (OperationCanceledException) when (initial &&
							deadline.IsCancellationRequested && !token.IsCancellationRequested)
						{
						// The original first-report deadline still owns the reconnect.
						outcome = "ProbeDeadline";
						}
					finally
						{
						long finished = session._clock.ElapsedMilliseconds;
						_loop.Post (() =>
						{
							if (_current == session && session._active == socket && !socket._link.Closed)
								{
								session._timeline.Refresh (requested, finished, outcome);
								}
						});
						}

					continue;
					}

				Task timer = Task.Delay (wait, token);
				_ = await (wake == null ? Task.WhenAny (monitor, timer) : Task.WhenAny (monitor, timer, wake)).ConfigureAwait (false);
				}

			if (monitor.IsCompleted)
				{
				await monitor.ConfigureAwait (false);
				}
			}
		catch (Exception error)
			{
			failure = CloudIncident.Classify (error, false);
			throw;
			}
		finally
			{
			remote.Changed -= Changed;
			_ = await _loop.ReadAsync (() =>
			{
				if (socket._link.Stable)
					{
					session._failures = 0;
					session._retry.Stabilized ();
					}

				if (_current == session && !session._stop.IsCancellationRequested && !socket._link.Closed)
					{
					LoseControl (session, "Control connection interrupted", failure);
					}
				else if (session._active == socket && failure is CloudFault.SocketClosed or CloudFault.SocketError or CloudFault.TransportError)
					{
					RecordFailure (session, failure);
					}

				socket._commands?.Close ();
				socket._link.Close ();
				session._active = null;
				return true;
			}).ConfigureAwait (false);
			socket._stop.Cancel ();
			await ControlLink.DrainAsync (monitor, 1000).ConfigureAwait (false);
			}
		}

	private bool CanControl (Session session) =>
		!Disposed && !session._stop.IsCancellationRequested && session._cloudLostAt == null &&
		session._active?._link.Ready (DateTime.UtcNow) == true;

	private void LoseControl (Session session, string reason, CloudFault cause = CloudFault.None)
		{
		if (_current != session || Disposed)
			{
			return;
			}

		session._active?._link.Close ();
		session._active?._commands?.Close ();
		MarkUnavailable (session, reason, cause);
		session._active?._stop.Cancel ();
		}

	private void MarkUnavailable (Session session, string reason, CloudFault cause)
		{
		if (cause != CloudFault.None)
			{
			RecordFailure (session, cause);
			}

		InvalidatePlaybackRoute ();
		SetControlReady (false);
		if (!session._cloudLostAt.HasValue)
			{
			session._cloudLostAt = DateTime.UtcNow;
			long lost = session._clock.ElapsedMilliseconds;
			if (cause is CloudFault.FirstReportTimeout or CloudFault.ReceiverReplyTimeout)
				{
				session._timeline.Before (lost, "Timeout");
				}
			else
				{
				session._timeline.Before (lost, "Lost");
				}

			if (cause != CloudFault.None && session._active?._link.Reported == true &&
					!session._active._link.Stable && session._retry.RequestAfterLoss (lost))
				{
				session._timeline.Before (lost, "Immediate");
				}

			session._timeline.Begin (lost);
			session.SignalPresence ();
			if (_lastReady)
				{
				_ = _readiness.LostAsync ();
				}

			UpdateStatus (session, reason + ". Control unavailable.");
			SetTimeline (session._timeline.Snapshot ());
			_log.Warning ("Fetch control unavailable. " + reason + ".");
			}
		}

	private void CommandFailed (Session session, Connection socket, Exception error)
		{
		if (_current != session || session._active != socket || session._stop.IsCancellationRequested)
			{
			return;
			}

		_log.Warning ("Fetch command skipped (" + error.GetType ().Name + ").");
		if (error is IOException or System.Net.WebSockets.WebSocketException or OperationCanceledException or ObjectDisposedException)
			{
			LoseControl (session, "Command send interrupted", CloudFault.CommandInterrupted);
			}
		}

	private void Queue (string name, Func<FetchRemote, CancellationToken, Task> command) => _ = QueueAsync (name, command);

	private Task QueueAsync (string name, Func<FetchRemote, CancellationToken, Task> command) =>
		QueueAsync (name, (remote, token, _) => command (remote, token));

	private Task QueueAsync (string name, Func<FetchRemote, CancellationToken, CommandHistory.Entry, Task> command) =>
		_loop.ReadAsync (() =>
		{
			CommandHistory.Entry entry = _commandHistory.Receive (name);
			if (_current?._active is not { _commands: { } commands } socket)
				{
				entry.Finish ("no-session");
				return Task.CompletedTask;
				}

			CancellationToken token = socket._stop.Token;
			return commands.Enqueue (() => command (socket._remote, token, entry), entry);
		}).Unwrap ();
	}