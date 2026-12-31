// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// The Commons Clause and system integration exception in LICENSE apply.

using System.Globalization;

namespace FetchTVCrestronDriver;

// Owned by the receiver loop. No timers, disk writes, identity or exception data.
internal sealed class RecoveryTimeline
	{
	private const int CAPACITY = 48;
	private const int HISTORY_CAPACITY = 12;
	private readonly Queue<(long Time, string Stage)> _history = new (HISTORY_CAPACITY);
	private readonly Queue<string> _events = new (CAPACITY);
	private string _prefix = "";
	private long _start;
	private bool _running;
	private bool _returned;

	// Only store numeric times and fixed labels until the first loss.
	internal void Before (long now, string stage)
		{
		if (_running)
			{
			return;
			}

		if (_history.Count == HISTORY_CAPACITY)
			{
			_ = _history.Dequeue ();
			}

		_history.Enqueue ((now, stage));
		}

	internal void Report (long received, long processed)
		{
		if (_running)
			{
			return;
			}

		_history.Clear ();
		Before (received, "Received");
		Before (processed, "Accepted");
		}

	internal void Refresh (long requested, long finished, string outcome)
		{
		if (_running)
			{
			Mark (finished, outcome);
			return;
			}

		// A report delivered during RefreshAsync already started a fresh interval.
		if (_history.Count > 0 && _history.Peek ().Time > requested)
			{
			return;
			}

		Before (requested, "Refresh");
		Before (finished, outcome);
		}

	internal string Snapshot ()
		{
		string tail = string.Join (",", _events);
		return (_prefix.Length, tail.Length) switch
			{
				(0, _) => tail,
				(_, 0) => _prefix,
				_ => _prefix + "," + tail
				};
		}

	internal void Begin (long now)
		{
		_start = now;
		_prefix = "";
		if (_history.Count > 0)
			{
			_prefix = string.Join (",", _history.Select (item => Format (item.Time, item.Stage)));
			}

		_events.Clear ();
		_running = true;
		_returned = false;
		}

	internal void Mark (long now, string stage)
		{
		if (!_running)
			{
			return;
			}

		if (_events.Count >= CAPACITY - _history.Count)
			{
			_ = _events.Dequeue ();
			}

		_events.Enqueue (Format (now, stage));
		}

	private string Format (long now, string stage) =>
		(now - _start).ToString (CultureInfo.InvariantCulture) + ":" + stage;

	internal bool Returned (long now)
		{
		if (!_running || _returned)
			{
			return false;
			}

		_returned = true;
		Mark (now, "LAN");
		return true;
		}

	internal string End (long now)
		{
		if (!_running)
			{
			return "";
			}

		Mark (now, "Ready");
		_running = false;
		_history.Clear ();
		return Snapshot ();
		}
	}