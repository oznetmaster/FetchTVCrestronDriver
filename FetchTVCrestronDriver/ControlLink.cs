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
		Wait, Probe, FirstProbe, LanProbe, Suspend, Reconnect
		}

	internal const int FIRST_PROBE_SECONDS = 4;
	internal const int FIRST_REPORT_SECONDS = 12;
	internal const int PROBE_SECONDS = 18;
	internal const int STALE_SECONDS = 28;
	// Two observed gaps were about a minute. Allow the regular client status request to run.
	internal const int RECOVERY_SECONDS = 65;
	internal const int STABLE_SECONDS = 45;
	private readonly TaskCompletionSource<bool> _lanReturn = new (TaskCreationOptions.RunContinuationsAsynchronously);
	private DateTime _lastReport;
	private DateTime _steadySince;
	private TaskCompletionSource<bool>? _recovery;
	private DateTime _firstWaitUntil;

	internal enum Phase
		{
		AwaitingReport, Reporting, Probing, FirstWait, Recovering, Closed
		}

	internal Phase State
		{
		get;
		private set;
		} = Phase.AwaitingReport;

	internal bool ProbeFirstReport
		{
		get; set;
		}

	// Snapshot the wake task on the receiver loop. A retired socket can never
	// wake its replacement or keep a completed signal in the watchdog wait.
	internal Task? LanWake => State == Phase.AwaitingReport ? _lanReturn.Task : null;

	internal void LanReturned ()
		{
		if (State == Phase.AwaitingReport)
			{
			_ = _lanReturn.TrySetResult (true);
			}
		else if (State == Phase.FirstWait)
			{
			// A verified return already requests an immediate login.
			_ = _recovery?.TrySetResult (true);
			}
		}

	// Reuse only the retry delay. Keep the original probe budget and never
	// treat a live account socket or another sender as receiver feedback.
	internal bool ListenForFirst (DateTime now, int seconds)
		{
		if (Reported || State is not (Phase.AwaitingReport or Phase.Probing) ||
				seconds <= 0 || now < started.AddSeconds (FIRST_REPORT_SECONDS))
			{
			return false;
			}

		State = Phase.FirstWait;
		_firstWaitUntil = now.AddSeconds (seconds);
		_recovery = new (TaskCreationOptions.RunContinuationsAsynchronously);
		return true;
		}

	internal TimeSpan FirstReportBudget (DateTime now)
		{
		DateTime due = started.AddSeconds (FIRST_REPORT_SECONDS);
		return now < started || now >= due
			? TimeSpan.Zero
			: TimeSpan.FromMilliseconds (Math.Min (9000, Math.Ceiling ((due - now).TotalMilliseconds)));
		}

	internal bool Closed => State == Phase.Closed;

	internal bool Ready (DateTime now) => !Closed && State != Phase.Recovering && _lastReport != default &&
		 now >= _lastReport && now - _lastReport < TimeSpan.FromSeconds (STALE_SECONDS);

	internal DateTime? ProbeDue => State switch
		{
			Phase.Reporting => _lastReport.AddSeconds (PROBE_SECONDS),
			Phase.AwaitingReport when ProbeFirstReport => started.AddSeconds (FIRST_PROBE_SECONDS),
			_ => null
			};

	internal bool Reported => _lastReport != default;

	internal bool Stable => Reported && _lastReport - _steadySince >= TimeSpan.FromSeconds (STABLE_SECONDS);

	internal Task? Wake => _recovery?.Task ?? LanWake;

	internal void Close ()
		{
		State = Phase.Closed;
		EndRecovery ();
		}

	private void EndRecovery ()
		{
		_ = _recovery?.TrySetResult (true);
		_recovery = null;
		}

	internal bool Accept (DateTime report, DateTime now)
		{
		if (Closed || report == default || report < started || report > now || report < _lastReport ||
				now - report >= TimeSpan.FromSeconds (STALE_SECONDS))
			{
			return false;
			}

		if (report > _lastReport)
			{
			if (!Reported || report - _lastReport >= TimeSpan.FromSeconds (STALE_SECONDS))
				{
				_steadySince = report;
				}

			_lastReport = report;
			State = Phase.Reporting;
			EndRecovery ();
			}

		return Ready (now);
		}

	// A report during recovery can bring the next probe forward. Wake that
	// wait explicitly. Other timers may wake early and recompute their delay.
	internal TimeSpan Delay (DateTime now)
		{
		if (now < started || (_lastReport != default && now < _lastReport))
			{
			return TimeSpan.Zero;
			}

		DateTime due = ProbeDue ?? State switch
			{
				Phase.Probing when _lastReport == default => started.AddSeconds (FIRST_REPORT_SECONDS),
				Phase.AwaitingReport => started.AddSeconds (FIRST_REPORT_SECONDS),
				Phase.Probing => _lastReport.AddSeconds (STALE_SECONDS),
				Phase.FirstWait => _recovery?.Task.IsCompleted == true ? now : _firstWaitUntil,
				Phase.Recovering => _lastReport.AddSeconds (RECOVERY_SECONDS),
				_ => now
				};
		return due <= now ? TimeSpan.Zero : TimeSpan.FromMilliseconds (Math.Ceiling ((due - now).TotalMilliseconds));
		}

	internal Step Tick (DateTime now)
		{
		if (State == Phase.AwaitingReport && _lanReturn.Task.IsCompleted && FirstReportBudget (now) > TimeSpan.Zero)
			{
			State = Phase.Probing;
			return Step.LanProbe;
			}

		if (Delay (now) > TimeSpan.Zero)
			{
			return Step.Wait;
			}

		if (State == Phase.AwaitingReport && ProbeFirstReport && now >= started && now < started.AddSeconds (FIRST_REPORT_SECONDS))
			{
			State = Phase.Probing;
			return Step.FirstProbe;
			}

		if (State is Phase.Reporting or Phase.Probing && Reported &&
				now >= _lastReport.AddSeconds (STALE_SECONDS) && now < _lastReport.AddSeconds (RECOVERY_SECONDS))
			{
			State = Phase.Recovering;
			_recovery = new (TaskCreationOptions.RunContinuationsAsynchronously);
			return Step.Suspend;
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