// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// The Commons Clause and system integration exception in LICENSE apply.

using NUnit.Framework;

namespace FetchTVCrestronDriver.Tests;

[TestFixture]
public class RecoveryTests
	{
	private static readonly DateTime _start = new (2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

	private static DateTime At (double seconds) => _start.AddSeconds (seconds);

	[Test]
	public void ColdLoginAndFastRetriesDoNotBorrowBackoff ()
		{
		var retry = new ReceiverRetry ();
		var link = new ControlLink (_start);
		Assert.That (retry.ListenDuringBackoff (link, At (12), 0, 12000), Is.False);
		retry.Observe (false, 1000);
		Assert.That (retry.ListenDuringBackoff (link, At (12), 6, 12000), Is.False);
		retry.Observe (true, 2000);
		Assert.That (retry.ListenDuringBackoff (link, At (12), 6, 12000), Is.False);
		Assert.That (link.Tick (At (12)), Is.EqualTo (ControlLink.Step.Reconnect));
		}

	[TestCase (1, 2)]
	[TestCase (2, 4)]
	[TestCase (3, 8)]
	[TestCase (4, 15)]
	[TestCase (5, 30)]
	[TestCase (14, 30)]
	public void SilentLoginNeverPaysTheRetryDelayTwice (int failures, int seconds)
		{
		var retry = new ReceiverRetry ();
		var link = new ControlLink (_start) { ProbeFirstReport = true };
		Assert.That (link.Tick (At (4)), Is.EqualTo (ControlLink.Step.FirstProbe));
		Assert.That (retry.ListenDuringBackoff (link, At (11.999), failures, 11999), Is.False);
		Assert.That (link.Tick (At (12)), Is.EqualTo (ControlLink.Step.Reconnect));
		Assert.That (retry.ListenDuringBackoff (link, At (12), failures, 12000), Is.True);
		Assert.That (link.FirstReportBudget (At (12)), Is.EqualTo (TimeSpan.Zero));
		Assert.That (link.Delay (At (12)), Is.EqualTo (TimeSpan.FromSeconds (seconds)));
		Assert.That (link.Tick (At (12 + seconds - 0.001)), Is.EqualTo (ControlLink.Step.Wait));
		Assert.That (link.Tick (At (12 + seconds)), Is.EqualTo (ControlLink.Step.Reconnect));
		Assert.That (retry.ListenDuringBackoff (link, At (12 + seconds), failures, 12000 + seconds * 1000), Is.False);
		Assert.That (retry.RemainingDelayMs (failures + 1, 12000 + seconds * 1000), Is.Zero);
		Assert.That (retry.RemainingDelayMs (failures + 1, 12000 + seconds * 1000), Is.EqualTo (seconds * 1000));
		}

	[Test]
	public void FreshFirstReportWakesListenerAndDoesNotDiscountLaterFailures ()
		{
		var retry = new ReceiverRetry ();
		var link = new ControlLink (_start);
		Assert.That (retry.ListenDuringBackoff (link, At (12), 9, 12000), Is.True);
		Task signal = link.Wake!;
		Assert.That (link.Accept (_start, At (31)), Is.False);
		Assert.That (signal.IsCompleted, Is.False);
		Assert.That (link.Ready (At (31)), Is.False);
		Assert.That (link.Accept (At (32), At (32)), Is.True);
		retry.Recovered (32000);
		Assert.That (signal.IsCompleted, Is.True);
		Assert.That (link.Wake, Is.Null);
		Assert.That (link.Tick (At (50)), Is.EqualTo (ControlLink.Step.Probe));
		Assert.That (retry.RemainingDelayMs (10, 54000), Is.EqualTo (30000));
		Assert.That (retry.ListenDuringBackoff (link, At (60), 10, 60000), Is.False);
		}

	[Test]
	public async Task VerifiedReturnInterruptsListeningWithoutEnablingControl ()
		{
		var retry = new ReceiverRetry ();
		var link = new ControlLink (_start);
		Assert.That (retry.ListenDuringBackoff (link, At (12), 6, 12000), Is.True);
		Task signal = link.Wake!;
		retry.Observe (false, 13000, link);
		retry.Observe (true, 14000, link);
		Assert.That (signal.IsCompleted, Is.True);
		Assert.That (link.Tick (At (14)), Is.EqualTo (ControlLink.Step.Reconnect));
		Assert.That (link.Ready (At (14)), Is.False);
		Assert.That (await retry.WaitAsync (0, CancellationToken.None), Is.True);
		}

	[Test]
	public void InterruptedFirstWaitCreditsOnlyElapsedTime ()
		{
		var retry = new ReceiverRetry ();
		var link = new ControlLink (_start);
		Assert.That (retry.ListenDuringBackoff (link, At (12), 6, 12000), Is.True);
		Task signal = link.Wake!;
		link.Close ();
		Assert.That (signal.IsCompleted, Is.True);
		Assert.That (link.Accept (At (13), At (13)), Is.False);
		Assert.That (retry.RemainingDelayMs (7, 15000), Is.EqualTo (27000));
		}

	[Test]
	public void AnOpenSocketIsNotReadyWithoutAReceiver ()
		{
		var link = new ControlLink (_start);
		Assert.That (link.Ready (At (1)), Is.False);
		Assert.That (link.Accept (default, At (2)), Is.False);
		Assert.That (link.Tick (At (11.9)), Is.EqualTo (ControlLink.Step.Wait));
		Assert.That (link.Tick (At (12)), Is.EqualTo (ControlLink.Step.Reconnect));
		}

	[Test]
	public void CachedOrOtherSessionFeedbackCannotRearmControl ()
		{
		var link = new ControlLink (_start);
		Assert.That (link.Accept (At (1), At (1)), Is.True);
		link.Close ();
		Assert.That (link.Ready (At (1)), Is.False);
		Assert.That (link.Accept (At (2), At (2)), Is.False);
		var replacement = new ControlLink (At (3));
		Assert.That (replacement.Accept (At (1), At (4)), Is.False);
		Assert.That (replacement.Ready (At (4)), Is.False);
		Assert.That (replacement.Accept (At (5), At (5)), Is.True);
		}

	[Test]
	public void OnlyOneProbeThenReconnectEvenWithUnrelatedSocketTraffic ()
		{
		var link = new ControlLink (_start);
		Assert.That (link.Accept (_start, _start), Is.True);
		Assert.That (link.Tick (At (17)), Is.EqualTo (ControlLink.Step.Wait));
		Assert.That (link.Tick (At (18)), Is.EqualTo (ControlLink.Step.Probe));
		Assert.That (link.Tick (At (19)), Is.EqualTo (ControlLink.Step.Wait));
		_ = link.Accept (_start, At (27));
		Assert.That (link.Tick (At (28)), Is.EqualTo (ControlLink.Step.Suspend));
		Assert.That (link.Ready (At (28)), Is.False);
		}

	[Test]
	public void SilentLinkSuspendsOnceAndNeverExtendsTheRecoveryDeadline ()
		{
		var link = new ControlLink (_start);
		_ = link.Accept (_start, _start);
		_ = link.Tick (At (18));
		Assert.That (link.Ready (At (27.999)), Is.True);
		Assert.That (link.Ready (At (28)), Is.False);
		Assert.That (link.Tick (At (28)), Is.EqualTo (ControlLink.Step.Suspend));
		Task signal = link.Wake!;
		link.LanReturned ();
		Assert.That (link.Accept (At (1), At (40)), Is.False);
		Assert.That (link.Accept (_start, At (60)), Is.False);
		Assert.That (signal.IsCompleted, Is.False);
		Assert.That (link.Delay (At (60)), Is.EqualTo (TimeSpan.FromSeconds (5)));
		Assert.That (link.Tick (At (64.999)), Is.EqualTo (ControlLink.Step.Wait));
		Assert.That (link.Tick (At (65)), Is.EqualTo (ControlLink.Step.Reconnect));
		link.Close ();
		Assert.That (signal.IsCompleted, Is.True);
		Assert.That (link.Accept (At (66), At (66)), Is.False);
		}

	[TestCase (28.001)]
	[TestCase (59.963)]
	[TestCase (60.652)]
	[TestCase (64.999)]
	public void ReportRecoversSameLinkAndReschedulesProbe (double seconds)
		{
		var link = new ControlLink (_start);
		_ = link.Accept (_start, _start);
		for (int i = 0; i < 2; i++)
			{
			double origin = i * seconds;
			Assert.That (link.Tick (At (origin + 18)), Is.EqualTo (ControlLink.Step.Probe));
			Assert.That (link.Tick (At (origin + 28)), Is.EqualTo (ControlLink.Step.Suspend));
			Task signal = link.Wake!;
			DateTime now = At (origin + seconds);
			Assert.That (link.Accept (now, now), Is.True);
			Assert.That (signal.IsCompleted, Is.True);
			Assert.That (link.Wake, Is.Null);
			Assert.That (link.Ready (now), Is.True);
			Assert.That (link.Stable, Is.False);
			Assert.That (link.Delay (now), Is.EqualTo (TimeSpan.FromSeconds (18)));
			}
		}

	[Test]
	public void FreshReceiverReplyCancelsReconnectAndResetsProbe ()
		{
		var link = new ControlLink (_start);
		_ = link.Accept (_start, _start);
		Assert.That (link.Tick (At (18)), Is.EqualTo (ControlLink.Step.Probe));
		Assert.That (link.Accept (At (21), At (21)), Is.True);
		Assert.That (link.Tick (At (28)), Is.EqualTo (ControlLink.Step.Wait));
		Assert.That (link.Ready (At (38)), Is.True);
		Assert.That (link.Tick (At (39)), Is.EqualTo (ControlLink.Step.Probe));
		Assert.That (link.Accept (At (36), At (39)), Is.True);
		Assert.That (link.Accept (At (35), At (39)), Is.False);
		Assert.That (link.Ready (At (39)), Is.True);
		}

	[Test]
	public async Task HungMonitorCannotDelayTheNextConnectionIndefinitely ()
		{
		var old = new TaskCompletionSource<bool> (TaskCreationOptions.RunContinuationsAsynchronously);
		Task draining = ControlLink.DrainAsync (old.Task, 10);
		Assert.That (await Task.WhenAny (draining, Task.Delay (1500)), Is.SameAs (draining));
		await draining;
		old.SetException (new IOException ("Old socket closed"));
		await ControlLink.DrainAsync (Task.FromCanceled (new CancellationToken (true)), 10);
		}

	[Test]
	public void FlappingDoesNotResetBackoffUntilStable ()
		{
		var link = new ControlLink (_start);
		_ = link.Accept (At (1), At (1));
		Assert.That (link.Stable, Is.False);
		_ = link.Accept (At (20), At (20));
		_ = link.Accept (At (39), At (39));
		_ = link.Accept (At (46), At (46));
		Assert.That (link.Stable, Is.True);
		Assert.That (Enumerable.Range (1, 8).Select (ControlLink.RetrySeconds),
			 Is.EqualTo ([1, 2, 4, 8, 15, 30, 30, 30]));
		}

	[Test]
	public async Task VerifiedReturnInterruptsOnlyOneWaitPerOutage ()
		{
		var retry = new ReceiverRetry ();
		retry.Observe (true, 0);
		Assert.That (await retry.WaitAsync (0, CancellationToken.None), Is.False);
		Task<bool> wait = retry.WaitAsync (10000, CancellationToken.None);
		retry.Observe (false, 1);
		Assert.That (wait.IsCompleted, Is.False);
		retry.Observe (true, 2);
		Assert.That (await wait, Is.True);
		retry.Observe (false, 4);
		retry.Observe (true, 5);
		Assert.That (await retry.WaitAsync (0, CancellationToken.None), Is.False);
		Assert.That (retry.DelaySeconds (8, 60001), Is.EqualTo (4));
		Assert.That (retry.DelaySeconds (8, 60002), Is.EqualTo (30));
		retry.Recovered (60003);
		retry.Observe (false, 70000);
		retry.Observe (true, 72000);
		Assert.That (retry.Fast (72001), Is.True);
		retry.Recovered (72002);
		Assert.That (retry.Fast (72002), Is.False);
		Assert.That (await retry.WaitAsync (0, CancellationToken.None), Is.False);
		}

	[Test]
	public async Task ReplayedMiniTimeoutSkipsTheThirtySecondWaitOnce ()
		{
		var retry = new ReceiverRetry ();
		retry.Observe (false, 1000);
		retry.Observe (true, 63220);
		var link = new ControlLink (At (104.574)) { ProbeFirstReport = retry.Fast (104574) };
		Assert.That (link.Accept (At (114.089), At (114.089)), Is.True);
		retry.Recovered (114089);
		Assert.That (await retry.WaitAsync (0, CancellationToken.None), Is.False);
		Assert.That (link.Tick (At (132.090)), Is.EqualTo (ControlLink.Step.Probe));
		Assert.That (link.Tick (At (142.090)), Is.EqualTo (ControlLink.Step.Suspend));
		Assert.That (link.Stable, Is.False);
		Assert.That (retry.RequestAfterLoss (142090), Is.True);
		Assert.That (retry.DelaySeconds (8, 142116), Is.EqualTo (30));
		Assert.That (await retry.WaitAsync (0, CancellationToken.None), Is.True);
		retry.Observe (true, 142144);
		Assert.That (retry.RequestAfterLoss (142145), Is.False);
		Assert.That (await retry.WaitAsync (0, CancellationToken.None), Is.False);
		Assert.That (retry.DelaySeconds (9, 154145), Is.EqualTo (30));
		}

	[Test]
	public async Task RepeatedShortSessionsKeepBackoffUntilStable ()
		{
		var retry = new ReceiverRetry ();
		Assert.That (retry.RequestAfterLoss (1), Is.False);
		retry.Recovered (50);
		Assert.That (retry.RequestAfterLoss (55), Is.True);
		Assert.That (await retry.WaitAsync (0, CancellationToken.None), Is.True);
		retry.Recovered (5000);
		Assert.That (retry.RequestAfterLoss (33000), Is.False);
		Assert.That (await retry.WaitAsync (0, CancellationToken.None), Is.False);
		retry.Stabilized ();
		Assert.That (retry.RequestAfterLoss (90000), Is.False);
		retry.Recovered (92000);
		Assert.That (retry.RequestAfterLoss (120000), Is.True);
		Assert.That (await retry.WaitAsync (0, CancellationToken.None), Is.True);
		}

	[TestCase (-1, false)]
	[TestCase (44999, true)]
	[TestCase (45000, false)]
	[TestCase (120000, false)]
	public async Task RecentWindowUsesElapsedTime (int elapsed, bool immediate)
		{
		var retry = new ReceiverRetry ();
		retry.Recovered (100000);
		Assert.That (retry.RequestAfterLoss (100000 + elapsed), Is.EqualTo (immediate));
		Assert.That (await retry.WaitAsync (0, CancellationToken.None), Is.EqualTo (immediate));
		}

	[Test]
	public async Task ExplicitReconnectSkipsOnlyThePendingDelay ()
		{
		var retry = new ReceiverRetry ();
		retry.Request ();
		retry.Request ();
		Assert.That (await retry.WaitAsync (0, CancellationToken.None), Is.True);
		Assert.That (await retry.WaitAsync (0, CancellationToken.None), Is.False);
		Assert.That (retry.DelaySeconds (8, 0), Is.EqualTo (30));
		using var stop = new CancellationTokenSource ();
		Task<bool> wait = retry.WaitAsync (30000, stop.Token);
		stop.Cancel ();
		_ = await Assert.CatchAsync<OperationCanceledException> (() => wait);
		}

	[Test]
	public async Task LanReturnWakesThePendingSessionFromTheBuild59Trace ()
		{
		var retry = new ReceiverRetry ();
		retry.Observe (false, 1500);
		var link = new ControlLink (At (18.490));
		Task wake = link.LanWake!;
		Assert.That (link.Tick (At (18.491)), Is.EqualTo (ControlLink.Step.Wait));
		Assert.That (wake.IsCompleted, Is.False);
		retry.Observe (true, 20472, link);
		Assert.That (await Task.WhenAny (wake, Task.Delay (500)), Is.SameAs (wake));
		Assert.That (link.Tick (At (20.472)), Is.EqualTo (ControlLink.Step.LanProbe));
		Assert.That (link.LanWake, Is.Null);
		Assert.That (link.Ready (At (20.472)), Is.False);
		Assert.That (link.FirstReportBudget (At (20.472)), Is.EqualTo (TimeSpan.FromSeconds (9)));
		Assert.That (link.Delay (At (20.472)), Is.EqualTo (TimeSpan.FromMilliseconds (10018)));
		retry.Observe (true, 22000, link);
		Assert.That (link.Tick (At (22)), Is.EqualTo (ControlLink.Step.Wait));
		Assert.That (link.Accept (At (22.5), At (22.5)), Is.True);
		retry.Recovered (22500);
		Assert.That (await retry.WaitAsync (0, CancellationToken.None), Is.False);
		Assert.That (link.Tick (At (30.490)), Is.EqualTo (ControlLink.Step.Wait));
		Assert.That (link.Ready (At (30.490)), Is.True);
		}

	[Test]
	public async Task LateLanProbeRetainsTheSocketDeadlineAndTheRetrySignal ()
		{
		var retry = new ReceiverRetry ();
		var link = new ControlLink (_start);
		retry.Observe (false, 1000, link);
		retry.Observe (true, 11000, link);
		Assert.That (link.Tick (At (11)), Is.EqualTo (ControlLink.Step.LanProbe));
		Assert.That (link.FirstReportBudget (At (11.250)), Is.EqualTo (TimeSpan.FromMilliseconds (750)));
		Assert.That (link.Tick (At (11.99)), Is.EqualTo (ControlLink.Step.Wait));
		Assert.That (link.FirstReportBudget (At (12)), Is.EqualTo (TimeSpan.Zero));
		Assert.That (link.Tick (At (12)), Is.EqualTo (ControlLink.Step.Reconnect));
		Assert.That (await retry.WaitAsync (0, CancellationToken.None), Is.True);
		Assert.That (await retry.WaitAsync (0, CancellationToken.None), Is.False);
		}

	[Test]
	public async Task FirstVerificationDuringOpenFromBuild60WakesLinkAndSkipsNextWait ()
		{
		var retry = new ReceiverRetry ();
		retry.Recovered (0);
		var link = new ControlLink (At (1.256));
		Task wake = link.LanWake!;
		retry.Observe (true, 12276, link);
		Assert.That (wake.IsCompleted, Is.True);
		Assert.That (link.Tick (At (12.276)), Is.EqualTo (ControlLink.Step.LanProbe));
		Assert.That (link.FirstReportBudget (At (12.276)), Is.EqualTo (TimeSpan.FromMilliseconds (980)));
		Assert.That (link.Tick (At (13.257)), Is.EqualTo (ControlLink.Step.Reconnect));
		Assert.That (await retry.WaitAsync (0, CancellationToken.None), Is.True);
		var next = new ControlLink (At (14));
		retry.Observe (true, 17000, next);
		Assert.That (next.LanWake!.IsCompleted, Is.False);
		Assert.That (await retry.WaitAsync (0, CancellationToken.None), Is.False);
		}

	[Test]
	public async Task FirstVerificationWithReportingSocketDoesNotShortenBackoff ()
		{
		var retry = new ReceiverRetry ();
		var link = new ControlLink (_start);
		Assert.That (link.Accept (At (1), At (1)), Is.True);
		retry.Observe (true, 2000, link);
		Assert.That (link.Tick (At (2)), Is.EqualTo (ControlLink.Step.Wait));
		Assert.That (retry.Fast (2000), Is.False);
		Assert.That (await retry.WaitAsync (0, CancellationToken.None), Is.False);
		}

	[Test]
	public void NoProbeOnContinuousPresenceOrRepeatedVerification ()
		{
		var retry = new ReceiverRetry ();
		var link = new ControlLink (_start);
		retry.Observe (true, 0);
		retry.Observe (true, 1, link);
		Assert.That (link.LanWake!.IsCompleted, Is.False);
		retry.Observe (false, 2, link);
		retry.Observe (true, 2000, link);
		Assert.That (link.Tick (At (2)), Is.EqualTo (ControlLink.Step.LanProbe));
		link.Close ();
		var next = new ControlLink (At (3)) { ProbeFirstReport = retry.Fast (3000) };
		retry.Observe (true, 4000, next);
		Assert.That (next.Tick (At (4)), Is.EqualTo (ControlLink.Step.Wait));
		Assert.That (next.Tick (At (7)), Is.EqualTo (ControlLink.Step.FirstProbe));
		next.LanReturned ();
		Assert.That (next.Tick (At (8)), Is.EqualTo (ControlLink.Step.Wait));
		}

	[Test]
	public void FeedbackWinsRaceAndExpiredOrClosedLinksCannotProbe ()
		{
		var link = new ControlLink (_start);
		link.LanReturned ();
		Assert.That (link.Accept (At (5), At (5)), Is.True);
		Assert.That (link.Tick (At (5)), Is.EqualTo (ControlLink.Step.Wait));
		Assert.That (link.LanWake, Is.Null);
		var expired = new ControlLink (_start);
		expired.LanReturned ();
		Assert.That (expired.Tick (At (12)), Is.EqualTo (ControlLink.Step.Reconnect));
		var closed = new ControlLink (_start);
		closed.Close ();
		closed.LanReturned ();
		Assert.That (closed.LanWake, Is.Null);
		Assert.That (closed.Tick (At (3)), Is.EqualTo (ControlLink.Step.Reconnect));
		}

	[Test]
	public void ContinuouslyPresentReceiverGetsOneSecondRequestPerSilentReconnect ()
		{
		var retry = new ReceiverRetry ();
		retry.Observe (true, 0);
		Assert.That (retry.ProbeFirstReport (false), Is.False);
		for (int attempt = 0; attempt < 10; attempt++)
			{
			int start = attempt * 32;
			var link = new ControlLink (At (start)) { ProbeFirstReport = retry.ProbeFirstReport (true) };
			Assert.That (link.Tick (At (start + 3.999)), Is.EqualTo (ControlLink.Step.Wait));
			Assert.That (link.Tick (At (start + 4)), Is.EqualTo (ControlLink.Step.FirstProbe));
			Assert.That (link.FirstReportBudget (At (start + 4)), Is.EqualTo (TimeSpan.FromSeconds (8)));
			link.LanReturned ();
			Assert.That (link.Tick (At (start + 5)), Is.EqualTo (ControlLink.Step.Wait));
			Assert.That (link.Tick (At (start + 12)), Is.EqualTo (ControlLink.Step.Reconnect));
			}
		}

	[Test]
	public void MissingReceiverReservesRequestForVerifiedReturn ()
		{
		var retry = new ReceiverRetry ();
		var link = new ControlLink (_start) { ProbeFirstReport = retry.ProbeFirstReport (true) };
		retry.Observe (false, 1500, link);
		Assert.That (retry.ProbeFirstReport (true), Is.False);
		Assert.That (link.Tick (At (4)), Is.EqualTo (ControlLink.Step.Wait));
		retry.Observe (true, 6000, link);
		Assert.That (link.Tick (At (6)), Is.EqualTo (ControlLink.Step.LanProbe));
		Assert.That (link.Tick (At (7)), Is.EqualTo (ControlLink.Step.Wait));
		}

	[Test]
	public void EarlyFeedbackOrLanWakeSuppressesTimedRefresh ()
		{
		var link = new ControlLink (_start) { ProbeFirstReport = true };
		Assert.That (link.Accept (At (2), At (2)), Is.True);
		Assert.That (link.Tick (At (4)), Is.EqualTo (ControlLink.Step.Wait));
		Assert.That (link.Tick (At (20)), Is.EqualTo (ControlLink.Step.Probe));
		var waiting = new ControlLink (_start) { ProbeFirstReport = true };
		waiting.LanReturned ();
		Assert.That (waiting.Tick (At (4)), Is.EqualTo (ControlLink.Step.LanProbe));
		Assert.That (waiting.Tick (At (5)), Is.EqualTo (ControlLink.Step.Wait));
		}

	[Test]
	public void OnlyOneExtraProbeAfterVerifiedBootAndNoFalseControl ()
		{
		var link = new ControlLink (_start) { ProbeFirstReport = true };
		Assert.That (link.Tick (At (3)), Is.EqualTo (ControlLink.Step.Wait));
		Assert.That (link.Tick (At (4)), Is.EqualTo (ControlLink.Step.FirstProbe));
		Assert.That (link.Tick (At (5)), Is.EqualTo (ControlLink.Step.Wait));
		Assert.That (link.Ready (At (6)), Is.False);
		Assert.That (link.Tick (At (12)), Is.EqualTo (ControlLink.Step.Reconnect));
		var next = new ControlLink (_start) { ProbeFirstReport = true };
		_ = next.Tick (At (4));
		Assert.That (next.Accept (At (7), At (7)), Is.True);
		Assert.That (next.Tick (At (12)), Is.EqualTo (ControlLink.Step.Wait));
		Assert.That (next.Tick (At (25)), Is.EqualTo (ControlLink.Step.Probe));
		}

	[Test]
	public void WrongClockOrLateFirstReportDoesNotEnableControl ()
		{
		var link = new ControlLink (_start);
		Assert.That (link.Accept (At (4), At (3)), Is.False);
		Assert.That (link.Accept (_start, At (34)), Is.False);
		Assert.That (link.Tick (At (34)), Is.EqualTo (ControlLink.Step.Reconnect));
		}
	}