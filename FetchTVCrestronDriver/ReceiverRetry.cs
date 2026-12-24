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
		Missing,
		Returned
		}

	private readonly SemaphoreSlim _resume = new (0, 1);
	private Presence _presence;
	private long _fastUntil;

	internal bool Fast (long now) => _presence == Presence.Returned && now < _fastUntil;

	internal int DelaySeconds (int failures, long now)
		{
		int normal = ControlLink.RetrySeconds (failures);
		return Fast (now) ? Math.Min (4, normal) : normal;
		}

	internal void Observe (bool verified, long now)
		{
		switch (_presence, verified)
			{
			case (Presence.Unknown, false):
				_presence = Presence.Missing;
				break;

			case (Presence.Missing, true):
				_presence = Presence.Returned;
				_fastUntil = now + 60000;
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

	internal void Recovered ()
		{
		_presence = Presence.Unknown;
		_ = _resume.Wait (0);
		}
	}
