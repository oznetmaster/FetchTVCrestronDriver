// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// The Commons Clause and system integration exception in LICENSE apply.

using Crestron.DeviceDrivers.EntityModel.Data;
using Crestron.DeviceDrivers.SDK.EntityModel.Attributes;

using FetchTVClient;

using HomePlaybackProtection;

namespace FetchTVCrestronDriver;

public sealed partial class Receiver
	{
	internal static Task<bool> DeclineLivePause (CancellationToken _) => Task.FromResult (false);

	private CancellationTokenSource? _observation;
	private volatile string _queueStatus = "Disabled";

	[EntityProperty (Id = "roomQueueStatus")]
	public string RoomQueueStatus => _queueStatus;

	[EntityProperty (Id = "roomQueueChecks")]
	public long RoomQueueChecks => 0L;

	// Called on the receiver loop.
	private void SetQueueStatus (string status)
		{
		string previous = _queueStatus;
		_queueStatus = status;
		if (!Disposed && previous != status)
			{
			NotifyPropertyChanged ("roomQueueStatus", new DriverEntityValue (previous), new DriverEntityValue (status));
			}
		}

	private static string MediaIdentity (FetchTVClient.BoxState s) =>
		string.IsNullOrWhiteSpace (s.Title) && s.ChannelId == null ? "" : s.ChannelId + "|" + s.Title;

	private async Task<bool> ChangeForSelectionAsync (bool play, Func<bool> commit, CancellationToken token)
		{
		bool sent = false;
		await QueueAsync (play ? "SelectionPlay" : "SelectionPause", async (remote, ct) =>
		{
			using var operation = CancellationTokenSource.CreateLinkedTokenSource (token, ct);
			BoxState? fresh = await remote.RefreshAsync (operation.Token).ConfigureAwait (false);
			string expected = play ? "PAUSED" : "PLAYING";
			if (fresh == null || !fresh.Online || fresh.Standby == true || fresh.Playback != expected)
				{
				return;
				}

			if (!await _loop.ReadAsync (() =>
					_state.Playback == expected && MediaIdentity (_state) == MediaIdentity (fresh) &&
					_current?._active?._remote == remote && !operation.IsCancellationRequested && commit ()).ConfigureAwait (false))
				{
				return;
				}

			await remote.SetPlaybackPausedAsync (!play, DeclineLivePause, operation.Token).ConfigureAwait (false);
			sent = true;
		}).ConfigureAwait (false);
		return sent;
		}

	private void StopRoomObservation ()
		{
		_observation?.Cancel ();
		_observation?.Dispose ();
		_observation = null;
		InvalidatePlaybackRoute ();
		SetQueueStatus ("Disabled");
		}

	private void StartRoomObservation (Session session)
		{
		StopRoomObservation ();
		FetchPauseRouteGuard? guard = _routeGuard;
		if (guard?.Settings is not { SourceId: int source } settings)
			{
			return;
			}

		_observation = CancellationTokenSource.CreateLinkedTokenSource (session._stop.Token);
		CancellationToken token = _observation.Token;
		SetQueueStatus ("Armed - monitoring room");
		_ = Task.Run (() => ObserveRoomAsync (session, guard, source, token));
		}

	// Called on the receiver loop. The Mini's state notifications wake a parked reader.
	private int RouteDelay () => RouteCadence.Delay (
		_state.Online && _state.Standby != true && _state.Playback == "PLAYING",
		_state.Online && _state.Standby == true, _feedback.NeedsConfirmation, _resume);

	private enum RouteStep
		{
		Parked, Connect, Read, Wait, Backoff
		}

	private bool NeedsRoutes () => RouteDelay () != Timeout.Infinite ||
		(_state.Online && _state.Standby != true && _state.Playback == "LIVE");

	private RouteStep NextRouteStep () => NeedsRoutes () ? RouteStep.Connect : RouteStep.Parked;

	private bool Observing (Session session, FetchPauseRouteSettings settings, CancellationToken token) =>
		!token.IsCancellationRequested && !Disposed && _current == session && ReferenceEquals (_routeGuard?.Settings, settings);

	private async Task ObserveRoomAsync (Session session, FetchPauseRouteGuard guard, int source, CancellationToken token)
		{
		FetchPauseRouteSettings settings = guard.Settings;
		var selection = new FetchWakeSelection ();
		FetchHomeRoutes? routes = null;
		RouteStep step;
		try
			{
			// Start with a read if needed, even before the first change event.
			step = await _loop.ReadAsync (NextRouteStep).ConfigureAwait (false);
			while (!token.IsCancellationRequested)
				{
				try
					{
					switch (step)
						{
						case RouteStep.Parked:
							// LIVE needs an open reader for a Pause event, but no periodic reads.
							if (routes != null && !await _loop.ReadAsync (NeedsRoutes).ConfigureAwait (false))
								{
								guard.Detach (routes);
								routes.Dispose ();
								routes = null;
								}

							selection = new FetchWakeSelection ();
							await session._routeChanged.WaitAsync (token).ConfigureAwait (false);
							step = routes == null ? await _loop.ReadAsync (NextRouteStep).ConfigureAwait (false) : RouteStep.Read;
							break;
						case RouteStep.Connect:
							routes = new FetchHomeRoutes (settings);
							using (var opening = CancellationTokenSource.CreateLinkedTokenSource (token))
								{
								opening.CancelAfter (TimeSpan.FromSeconds (8));
								await routes.ConnectAsync (opening.Token).ConfigureAwait (false);
								}

							_ = await _loop.ReadAsync (() =>
								{
									if (Observing (session, settings, token))
										{
										guard.Attach (routes, token, () => _loop.Post (() =>
											{
												if (Observing (session, settings, token))
													{
													StartRoomObservation (session);
													}
											}));
										}

									return true;
								}).ConfigureAwait (false);
							step = RouteStep.Read;
							break;
						case RouteStep.Read:
							long? revision = await _loop.ReadAsync<long?> (() =>
							{
								if (!Observing (session, settings, token) || RouteDelay () == Timeout.Infinite)
									{
									return null;
									}

								_ = session._routeChanged.Wait (0);
								return _feedback.Revision;
							}).ConfigureAwait (false);
							if (revision == null)
								{
								step = RouteStep.Parked;
								break;
								}

							await ReadRouteAsync (session, settings, source, routes!, selection, revision.Value, token).ConfigureAwait (false);
							step = RouteStep.Wait;
							break;
						case RouteStep.Wait:
							int delay = await _loop.ReadAsync (RouteDelay).ConfigureAwait (false);
							if (delay == Timeout.Infinite)
								{
								step = RouteStep.Parked;
								break;
								}

							_ = await session._routeChanged.WaitAsync (delay, token).ConfigureAwait (false);
							step = RouteStep.Read;
							break;
						case RouteStep.Backoff:
							guard.Detach (routes);
							routes?.Dispose ();
							routes = null;
							await Task.Delay (TimeSpan.FromSeconds (8), token).ConfigureAwait (false);
							step = await _loop.ReadAsync (NextRouteStep).ConfigureAwait (false);
							break;
						}
					}
				catch (Exception error) when (!token.IsCancellationRequested)
					{
					if (!await _loop.ReadAsync (() =>
					{
						if (!Observing (session, settings, token))
							{
							return false;
							}

						InvalidatePlaybackRoute ();
						return true;
					}).ConfigureAwait (false))
						{
						return;
						}

					_log.Warning ("Fetch source wake lookup unavailable (" + error.GetType ().Name + ").");
					step = RouteStep.Backoff;
					}
				}
			}
		catch (Exception) when (token.IsCancellationRequested)
			{
			}
		finally
			{
			guard.Detach (routes);
			routes?.Dispose ();
			}
		}

	private async Task ReadRouteAsync (Session session, FetchPauseRouteSettings settings, int source,
		FetchHomeRoutes routes, FetchWakeSelection selection, long revision, CancellationToken token)
		{
		string zones;
		using (var reading = CancellationTokenSource.CreateLinkedTokenSource (token))
			{
			reading.CancelAfter (TimeSpan.FromSeconds (8));
			zones = await routes.ReadZonesAsync (reading.Token).ConfigureAwait (false);
			}

		(bool selected, bool routed) = FetchPauseRouteGuard.Selection (source, zones);
		(bool checkPause, bool checkResume, bool wake) = await _loop.ReadAsync (() =>
		{
			if (!Observing (session, settings, token) || revision != _feedback.Revision)
				{
				return (false, false, false);
				}

			bool ready = CanControl (session);
			PlaybackStatus? previous = _feedback.Published;
			bool pause = _feedback.TakeUnroutedStart (revision, routed, ready);
			_feedback.Observe (revision, routed && ready);
			NotifyPlayback (previous);
			if (!ready)
				{
				_resume.Reset ();
				}

			return (pause, ready && _resume.Enabled, selection.Observe (selected, ready) && _state.Standby == true);
		}).ConfigureAwait (false);
		if (checkResume)
			{
			await _resume.CheckAsync (routes, FetchHomeRoutes.Use (source, zones), ChangeForSelectionAsync, token).ConfigureAwait (false);
			}

		if (checkPause)
			{
			await PauseUnselectedAsync (session, settings, routes, revision, token).ConfigureAwait (false);
			}

		if (wake)
			{
			await WakeSelectedAsync (session, settings, routes, source, token).ConfigureAwait (false);
			}
		}

	private Task PauseUnselectedAsync (Session session, FetchPauseRouteSettings settings, FetchHomeRoutes routes,
		long revision, CancellationToken token) => QueueAsync ("UnselectedPause", async (remote, ct) =>
	{
		using var confirm = CancellationTokenSource.CreateLinkedTokenSource (ct, token);
		confirm.CancelAfter (TimeSpan.FromSeconds (3));
		RouteUse final;
		try
			{
			final = await routes.ReadAsync (confirm.Token).ConfigureAwait (false);
			}
		catch (Exception error)
			{
			if (!token.IsCancellationRequested)
				{
				_log.Warning ("Fetch automatic pause withheld during route confirmation (" + error.GetType ().Name + ").");
				}

			return;
			}

		if (!await _loop.ReadAsync (() =>
		{
			if (!Observing (session, settings, confirm.Token) || session._active?._remote != remote ||
					!_feedback.StillPlaying (revision) || _state.Playback != "PLAYING")
				{
				return false;
				}

			if (final == RouteUse.Selected)
				{
				PlaybackStatus? previous = _feedback.Published;
				_feedback.Observe (revision, true);
				NotifyPlayback (previous);
				}

			return final == RouteUse.Unused;
		}).ConfigureAwait (false))
			{
			return;
			}
		// The client rechecks playback immediately before the key. Always decline
		// a live broadcast, including HLS streams that initially report PLAYING.
		using var pause = CancellationTokenSource.CreateLinkedTokenSource (ct, token);
		void CancelIfChanged (FetchTVClient.BoxState report)
			{
			if (report.Playback != "PLAYING" || !report.Online || report.Standby == true)
				{
				try
					{
					pause.Cancel ();
					}
				catch (ObjectDisposedException)
					{
					}
				}
			}

		remote.Changed += CancelIfChanged;
		try
			{
			await remote.SetPlaybackPausedAsync (true, DeclineLivePause, pause.Token).ConfigureAwait (false);
			}
		catch (OperationCanceledException) when (pause.IsCancellationRequested)
			{
			}
		finally
			{
			remote.Changed -= CancelIfChanged;
			}
	});

	private Task WakeSelectedAsync (Session session, FetchPauseRouteSettings settings, FetchHomeRoutes routes,
		int source, CancellationToken token) => QueueAsync ("SelectionWake", async (remote, ct) =>
	{
		if (token.IsCancellationRequested || (await remote.RefreshAsync (ct).ConfigureAwait (false))?.Standby != true)
			{
			return;
			}

		using var confirm = CancellationTokenSource.CreateLinkedTokenSource (ct, token);
		confirm.CancelAfter (TimeSpan.FromSeconds (8));
		try
			{
			if (!FetchPauseRouteGuard.IsFetchVideoSelected (source,
				await routes.ReadZonesAsync (confirm.Token).ConfigureAwait (false)))
				{
				return;
				}
			}
		catch (Exception error)
			{
			if (!token.IsCancellationRequested)
				{
				_log.Warning ("Fetch wake withheld during Home route confirmation (" + error.GetType ().Name + ").");
				}

			return;
			}

		if (!await _loop.ReadAsync (() => Observing (session, settings, confirm.Token) &&
			session._active?._remote == remote && _state.Standby == true).ConfigureAwait (false))
			{
			return;
			}

		_log.Info ("Fetch source selected in Home. Waking the receiver from confirmed standby.");
		await remote.PowerAsync (true, ct).ConfigureAwait (false);
	});
	}

internal sealed class FetchWakeSelection
	{
	internal enum Phase
		{
		Baseline, Unselected, PendingControl, Selected
		}

	internal Phase State
		{
		get;
		private set;
		}

	internal bool Observe (bool selected) => Observe (selected, true);

	internal bool Observe (bool selected, bool ready)
		{
		// First observation is the baseline, including when already selected.
		// Only an actual selection edge can survive a temporary cloud outage.
		(Phase next, bool wake) = (State, selected, ready) switch
			{
				(_, false, _) => (Phase.Unselected, false),
				(Phase.Unselected or Phase.PendingControl, true, false) => (Phase.PendingControl, false),
				(Phase.Unselected or Phase.PendingControl, true, true) => (Phase.Selected, true),
				_ => (Phase.Selected, false)
				};
		State = next;
		return wake;
		}
	}