// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// The Commons Clause and system integration exception in LICENSE apply.

namespace FetchTVCrestronDriver;

// A socket open to the account is not proof that the selected box is replying.
// All state transitions run on the receiver loop. Each attempt gets a new instance.
internal sealed class ControlLink (DateTime started)
	{
	internal enum Step
		{
		Wait, Probe, Reconnect
		}

	internal const int FIRST_REPORT_SECONDS = 12;
	internal const int PROBE_SECONDS = 18;
	internal const int STALE_SECONDS = 28;
	private DateTime _lastReport;
	private DateTime _firstReport;

	internal enum Phase
		{
		AwaitingReport, Reporting, Probing, Closed
		}

	internal Phase State
		{
		get;
		private set;
		} = Phase.AwaitingReport;

	internal bool BootProbe { get; set; }

	internal bool Closed => State == Phase.Closed;

	internal bool Ready (DateTime now) => !Closed && _lastReport != default &&
		 now >= _lastReport && now - _lastReport < TimeSpan.FromSeconds (STALE_SECONDS);

	internal bool Stable => _firstReport != default && _lastReport - _firstReport >= TimeSpan.FromSeconds (45);

	internal void Close () => State = Phase.Closed;

	internal bool Accept (DateTime report, DateTime now)
		{
		if (Closed || report == default || report < started || report > now || report < _lastReport)
			{
			return false;
			}

		if (report > _lastReport)
			{
			if (_firstReport == default)
				{
				_firstReport = report;
				}

			_lastReport = report;
			State = Phase.Reporting;
			}

		return Ready (now);
		}

	// A report can only push the next deadline later. The existing timer may
	// wake early and recompute it. There is no per-second watchdog poll.
	internal TimeSpan Delay (DateTime now)
		{
		if (now < started || (_lastReport != default && now < _lastReport))
			{
			return TimeSpan.Zero;
			}

		DateTime due = State switch
			{
				Phase.AwaitingReport when BootProbe => started.AddSeconds (4),
				Phase.Probing when _lastReport == default => started.AddSeconds (FIRST_REPORT_SECONDS),
				Phase.AwaitingReport => started.AddSeconds (FIRST_REPORT_SECONDS),
				Phase.Reporting => _lastReport.AddSeconds (PROBE_SECONDS),
				Phase.Probing => _lastReport.AddSeconds (STALE_SECONDS),
				_ => now
				};
		return due <= now ? TimeSpan.Zero : TimeSpan.FromMilliseconds (Math.Ceiling ((due - now).TotalMilliseconds));
		}

	internal Step Tick (DateTime now)
		{
		if (Delay (now) > TimeSpan.Zero)
			{
			return Step.Wait;
			}

		if (State == Phase.AwaitingReport && BootProbe && now >= started && now < started.AddSeconds (FIRST_REPORT_SECONDS))
			{
			State = Phase.Probing;
			return Step.Probe;
			}

		if (State != Phase.Reporting || !Ready (now))
			{
			return Step.Reconnect;
			}

		State = Phase.Probing;
		return Step.Probe;
		}

	internal static async Task DrainAsync (Task monitor, int milliseconds)
		{
		if (!monitor.IsCompleted)
			{
			_ = await Task.WhenAny (monitor, Task.Delay (milliseconds)).ConfigureAwait (false);
			}
		// Observe a late fault even if the socket was disposed after the grace period.
		_ = monitor.ContinueWith (t =>
 {
	 _ = t.Exception;
 }, CancellationToken.None,
			 TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
			 TaskScheduler.Default);
		}

	internal static int RetrySeconds (int failures) => failures switch
		{
			<= 1 => 1,
			2 => 2,
			3 => 4,
			4 => 8,
			5 => 15,
			_ => 30
			};
	}
