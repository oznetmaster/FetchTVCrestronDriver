// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// The Commons Clause and system integration exception in LICENSE apply.

using FetchTVClient;

namespace FetchTVCrestronDriver;

public sealed partial class Receiver
	{
	internal enum PresenceStep
		{
		Park, LearnIdentity, CheckOutage
		}

	internal static PresenceStep PlanPresence (bool outage, bool addressed, bool needsIdentity) =>
		 (outage, addressed, needsIdentity) switch
			 {
				 (true, _, _) => PresenceStep.CheckOutage,
				 (_, true, true) => PresenceStep.LearnIdentity,
				 _ => PresenceStep.Park
				 };

	private async Task MonitorPresenceAsync (Session session)
		{
		CancellationToken token = session._stop.Token;
		var binding = new FetchLanBinding ();
		using var lan = new FetchLanPresence ();
		try
			{
			while (!token.IsCancellationRequested)
				{
				(string address, DateTime? outage, bool active) = await _loop.ReadAsync (() =>
				{
					_ = session._presenceChanged.Wait (0);
					return (session._lastCloudAddress, session._cloudLostAt, _current == session && !Disposed);
				}).ConfigureAwait (false);
				if (!active)
					{
					return;
					}

				binding.UseCloudAddress (address);
				PresenceStep step = PlanPresence (outage.HasValue, binding.Address.Length > 0, binding.NeedsIdentity);
				if (step == PresenceStep.Park)
					{
					await session._presenceChanged.WaitAsync (token).ConfigureAwait (false);
					continue;
					}

				bool verified = false;
				if (binding.Address.Length > 0)
					{
					bool ping = await FetchLanPresence.RepliesToPingAsync (binding.Address, token).ConfigureAwait (false);
					string? mac = FetchLanNeighbors.ReadMac (binding.Address);
					string? found = await lan.ReadIdentityAsync (binding.Address, token).ConfigureAwait (false);
					if (!await _loop.ReadAsync (() => _current == session && !Disposed &&
						 session._lastCloudAddress == address && session._cloudLostAt == outage).ConfigureAwait (false))
						{
						continue;
						}

					bool present = binding.Observe (found, mac, ping, !outage.HasValue, DateTime.UtcNow);
					verified = binding.VerifiedNow;
					if (step == PresenceStep.CheckOutage && !present &&
						 await binding.RediscoverAsync (DateTime.UtcNow, FetchLanNeighbors.FindAsync, token).ConfigureAwait (false))
						{
						verified = true;
						_log.Info ($"Fetch LAN rediscovered the receiver at {binding.Address} using its verified MAC.");
						}
					}

				if (outage is DateTime lost)
					{
					_ = await _loop.ReadAsync (() =>
					{
						if (_current == session && !Disposed && !token.IsCancellationRequested &&
									session._lastCloudAddress == address && session._cloudLostAt == lost && session._lastCloudState is { } cached)
							{
							ApplyPresence (session, binding, verified, lost, cached);
							}

						return true;
					}).ConfigureAwait (false);
					}

				if (step == PresenceStep.LearnIdentity && !binding.NeedsIdentity)
					{
					continue;
					}

				_ = await session._presenceChanged.WaitAsync (5000, token).ConfigureAwait (false);
				}
			}
		catch (OperationCanceledException) when (token.IsCancellationRequested)
			{
			}
		}

	private void ApplyPresence (Session session, FetchLanBinding binding, bool verified, DateTime lost, BoxState cached)
		{
		DateTime now = DateTime.UtcNow;
		session._retry.Observe (verified, session._clock.ElapsedMilliseconds, session._active?._link);
		if (verified)
			{
			_ = session._timeline.Returned (session._clock.ElapsedMilliseconds);
			ConfirmReceiver ();
			}

		if (binding.Evidence != null && now - binding.LastSeenAt < FetchLanPresence._lanEvidenceLifetime)
			{
			string action = session._active?._link.State == ControlLink.Phase.Recovering
				? "Waiting for receiver feedback." : "Reconnecting to Fetch cloud.";
			string message = $"LAN reachable ({binding.Evidence}). Control unavailable. {action}";
			if (_lastOnline)
				{
				UpdateStatus (session, message);
				}
			else
				{
				Publish (session, cached, message, fromCloud: false);
				}
			}
		else if (_lastOnline && !FetchLanPresence.KeepOnline (now - lost, now - binding.LastSeenAt))
			{
			Publish (session, new BoxState (), "Receiver unreachable", fromCloud: false);
			}
		}
	}