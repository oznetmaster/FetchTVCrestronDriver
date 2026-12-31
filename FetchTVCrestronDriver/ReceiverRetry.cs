// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// The Commons Clause and system integration exception in LICENSE apply.

namespace FetchTVCrestronDriver;

// Only the receiver loop changes the policy. One cloud worker waits for the
// next attempt. A LAN observation never establishes control or publishes power.
internal sealed class ReceiverRetry
	{
	private enum Presence
		{
		Unknown,
		Present,
		Missing,
		Returned
		}

	private readonly SemaphoreSlim _resume = new (0, 1);
	private Presence _presence;
	private long _fastUntil;
	private long? _recoveredAt;
	private long? _firstWaitStarted;
	private bool _immediateUsed;

	internal bool Fast (long now) => _presence == Presence.Returned && now < _fastUntil;

	internal bool ProbeFirstReport (bool reconnecting) => reconnecting && _presence != Presence.Missing;

	internal int DelaySeconds (int failures, long now)
		{
		int normal = ControlLink.RetrySeconds (failures);
		return Fast (now) ? Math.Min (4, normal) : normal;
		}

	// Spend the existing delay listening only after a previous failed attempt.
	// A missing receiver or a pending fast retry takes the ordinary path.
	internal bool ListenDuringBackoff (ControlLink link, DateTime utc, int failures, long now)
		{
		if (failures == 0 || _presence == Presence.Missing || _resume.CurrentCount != 0 || Fast (now) ||
				!link.ListenForFirst (utc, DelaySeconds (failures + 1, now)))
			{
			return false;
			}

		_firstWaitStarted = now;
		return true;
		}

	internal int RemainingDelayMs (int failures, long now)
		{
		long spent = _firstWaitStarted is long start ? Math.Max (0, now - start) : 0;
		_firstWaitStarted = null;
		return (int)Math.Max (0, DelaySeconds (failures, now) * 1000L - spent);
		}

	internal void Observe (bool verified, long now, ControlLink? link = null)
		{
		switch (_presence, verified)
			{
			case (Presence.Unknown, true) when link?.State != ControlLink.Phase.AwaitingReport:
				_presence = Presence.Present;
				break;

			case (Presence.Unknown or Presence.Present, false):
				_presence = Presence.Missing;
				if (link?.State == ControlLink.Phase.AwaitingReport)
					{
					link.ProbeFirstReport = false;
					}

				break;

			// A single identity check can span the entire LAN outage. Its first
			// verified result may arrive after the new socket has already opened.
			case (Presence.Unknown, true):
			case (Presence.Missing, true):
				_presence = Presence.Returned;
				_fastUntil = now + 60000;
				link?.LanReturned ();
				Request ();
				break;
			}
		}

	internal void Request ()
		{
		if (_resume.CurrentCount == 0)
			{
			_ = _resume.Release ();
			}
		}

	internal Task<bool> WaitAsync (int milliseconds, CancellationToken token) =>
		_resume.WaitAsync (milliseconds, token);

	// A brief run of good feedback can skip one wait. Only a stable link
	// restores that allowance, even if subsequent logins each get one report.
	internal bool RequestAfterLoss (long now)
		{
		if (_immediateUsed || _recoveredAt is not long recovered || now < recovered ||
				now - recovered >= ControlLink.STABLE_SECONDS * 1000L)
			{
			return false;
			}

		_immediateUsed = true;
		Request ();
		return true;
		}

	internal void Stabilized ()
		{
		_recoveredAt = null;
		_immediateUsed = false;
		}

	internal void Recovered (long now)
		{
		_firstWaitStarted = null;
		_recoveredAt = now;
		_presence = Presence.Unknown;
		_ = _resume.Wait (0);
		}
	}