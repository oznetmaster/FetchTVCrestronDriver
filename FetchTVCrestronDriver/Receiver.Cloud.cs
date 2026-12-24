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
					int seconds = await _loop.ReadAsync (() =>
					{
						if (_current != session || Disposed || token.IsCancellationRequested)
							{
							return 0;
							}

						LoseControl (session, "Reconnecting to Fetch");
						++session._failures;
						return session._retry.DelaySeconds (session._failures, session._clock.ElapsedMilliseconds);
					}).ConfigureAwait (false);
					if (seconds == 0)
						{
						return;
						}

					int delay = 1000 * seconds + jitter.Next (0, 500);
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
		using var stop = CancellationTokenSource.CreateLinkedTokenSource (token);
		try
			{
			token.ThrowIfCancellationRequested ();
			_loop.Post (() =>
			{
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

				socket._link.BootProbe = session._retry.Fast (session._clock.ElapsedMilliseconds);
				session._active = socket;
				socket._commands = new FetchCommands (_loop,
						() => _current == session && session._active == socket && CanControl (session),
						e => CommandFailed (session, socket, e));
				return true;
			}).ConfigureAwait (false))
				{
				return CloudStep.Stop;
				}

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
			_log.Warning ("Fetch connection interrupted (" + e.GetType ().Name + ").");
			}

		return CloudStep.Backoff;
		}

	private async Task MonitorSocketAsync (Session session, Connection socket, string terminal)
		{
		CancellationToken token = socket._stop.Token;
		FetchRemote remote = socket._remote;
		void Changed (BoxState report) => _loop.Post (() =>
			{
				if (_current != session || session._active != socket || socket._link.Closed || Disposed || token.IsCancellationRequested)
					{
					return;
					}

				if (report.Online && socket._link.Accept (report.ReportUtc, DateTime.UtcNow))
					{
					Publish (session, report, "Receiver reporting. Control ready.");
					}
				else if (!report.Online && _lastReady && session._cloudLostAt == null)
					{
					LoseControl (session, "Feedback lost");
					}
			});

		Task monitor = Task.CompletedTask;
		remote.Changed += Changed;
		try
			{
			monitor = remote.MonitorAsync (terminal, token);
			while (!monitor.IsCompleted && !token.IsCancellationRequested)
				{
				(ControlLink.Step step, TimeSpan wait) = await _loop.ReadAsync (() =>
				{
					if (session._active != socket || _current != session || token.IsCancellationRequested)
						{
						return (ControlLink.Step.Reconnect, TimeSpan.Zero);
						}

					DateTime now = DateTime.UtcNow;
					ControlLink.Step action = socket._link.Tick (now);
					if (action == ControlLink.Step.Reconnect)
						{
						LoseControl (session, "Receiver reply timed out");
						}

					return (action, socket._link.Delay (now));
				}).ConfigureAwait (false);
				if (step == ControlLink.Step.Reconnect)
					{
					return;
					}

				if (step == ControlLink.Step.Probe)
					{
					using var deadline = CancellationTokenSource.CreateLinkedTokenSource (token);
					deadline.CancelAfter (TimeSpan.FromSeconds (9));
					_ = await remote.RefreshAsync (deadline.Token).ConfigureAwait (false);
					continue;
					}

				_ = await Task.WhenAny (monitor, Task.Delay (wait, token)).ConfigureAwait (false);
				}

			if (monitor.IsCompleted)
				{
				await monitor.ConfigureAwait (false);
				}
			}
		finally
			{
			remote.Changed -= Changed;
			_ = await _loop.ReadAsync (() =>
			{
				if (socket._link.Stable)
					{
					session._failures = 0;
					}

				if (_current == session && !session._stop.IsCancellationRequested && !socket._link.Closed)
					{
					LoseControl (session, "Control connection interrupted");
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

	private void LoseControl (Session session, string reason)
		{
		if (_current != session || Disposed)
			{
			return;
			}

		session._active?._link.Close ();
		session._active?._commands?.Close ();
		InvalidatePlaybackRoute ();
		SetControlReady (false);
		if (!session._cloudLostAt.HasValue)
			{
			session._cloudLostAt = DateTime.UtcNow;
			session.SignalPresence ();
			if (_lastReady)
				{
				_ = _readiness.LostAsync ();
				}

			UpdateStatus (session, reason + ". Control unavailable.");
			_log.Warning ("Fetch control unavailable. " + reason + ".");
			}

		session._active?._stop.Cancel ();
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
			LoseControl (session, "Command send interrupted");
			}
		}

	private void Queue (Func<FetchRemote, CancellationToken, Task> command) => _ = QueueAsync (command);

	private Task QueueAsync (Func<FetchRemote, CancellationToken, Task> command) =>
		_loop.ReadAsync (() =>
		{
			if (_current?._active is not { _commands: { } commands } socket)
				{
				return Task.CompletedTask;
				}

			CancellationToken token = socket._stop.Token;
			return commands.Enqueue (() => command (socket._remote, token));
		}).Unwrap ();
	}
