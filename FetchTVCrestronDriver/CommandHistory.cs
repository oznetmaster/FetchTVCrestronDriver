// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// The Commons Clause and system integration exception in LICENSE apply.

using System.Diagnostics;
using System.Globalization;

namespace FetchTVCrestronDriver;

// Mutated only on ReceiverLoop. Never store a remote, a command delegate, an
// exception message, a title or a key argument in the diagnostic window.
internal sealed class CommandHistory (Action changed)
	{
	internal const int CAPACITY = 40;
	private readonly Queue<Entry> _entries = new ();

	internal sealed class Entry (string name, Action notify)
		{
		private readonly string _time = DateTime.UtcNow.ToString ("HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
		private readonly Stopwatch _age = Stopwatch.StartNew ();
		private string _phase = "queued";
		private string _dispatch = "";
		private string _first = "";
		private string _later = "";
		private string _guard = "";
		private long _started = -1;

		internal void Dispatch (string playback)
			{
			_started = _age.ElapsedMilliseconds;
			_dispatch = $" q{_started}ms {Safe (playback)}";
			_phase = "running";
			notify ();
			}

		internal void RouteDenied ()
			{
			_guard = " route-denied";
			notify ();
			}

		internal void Finish (string result)
			{
			_phase = result + " +" + _age.ElapsedMilliseconds + "ms";
			notify ();
			}

		// A client call can return without sending a key. Reports during a call
		// include playback prechecks. Later reports are observations, not ACKs.
		internal void Observe (string playback)
			{
			long elapsed = _age.ElapsedMilliseconds - _started;
			if (_started < 0 || elapsed > 30000)
				{
				return;
				}

			string state = Safe (playback);
			if (_phase == "running" && _first.Length == 0)
				{
				_first = $" during={state}@{elapsed}ms";
				}
			else if (_later.Length == 0 || !_later.StartsWith (" seen=" + state + "@", StringComparison.Ordinal))
				{
				_later = $" seen={state}@{elapsed}ms";
				}
			else
				{
				return;
				}

			notify ();
			}

		private static string Safe (string playback) => playback switch
			{
				"PLAYING" or "PAUSED" or "IDLE" or "LIVE" or "FORWARD" or "REWIND" => playback,
				_ => "?"
				};

		public override string ToString () => _time + " " + name + _dispatch + " " + _phase + _guard + _first + _later;
		}

	internal Entry Receive (string name)
		{
		if (_entries.Count == CAPACITY)
			{
			_ = _entries.Dequeue ();
			}

		var entry = new Entry (name, changed);
		_entries.Enqueue (entry);
		changed ();
		return entry;
		}

	internal void Clear ()
		{
		_entries.Clear ();
		changed ();
		}

	public override string ToString () => string.Join ("\n", _entries);
	}