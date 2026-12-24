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
		Assert.That (link.Tick (At (28)), Is.EqualTo (ControlLink.Step.Reconnect));
		Assert.That (link.Ready (At (28)), Is.False);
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
		var wait = retry.WaitAsync (10000, CancellationToken.None);
		retry.Observe (false, 1);
		Assert.That (wait.IsCompleted, Is.False);
		retry.Observe (true, 2);
		Assert.That (await wait, Is.True);
		retry.Observe (false, 4);
		retry.Observe (true, 5);
		Assert.That (await retry.WaitAsync (0, CancellationToken.None), Is.False);
		Assert.That (retry.DelaySeconds (8, 60001), Is.EqualTo (4));
		Assert.That (retry.DelaySeconds (8, 60002), Is.EqualTo (30));
		retry.Recovered ();
		retry.Observe (false, 70000);
		retry.Observe (true, 72000);
		Assert.That (retry.Fast (72001), Is.True);
		retry.Recovered ();
		Assert.That (retry.Fast (72002), Is.False);
		Assert.That (await retry.WaitAsync (0, CancellationToken.None), Is.False);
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
		var wait = retry.WaitAsync (30000, stop.Token);
		stop.Cancel ();
		await Assert.CatchAsync<OperationCanceledException> (() => wait);
		}

	[Test]
	public void OnlyOneExtraProbeAfterVerifiedBootAndNoFalseControl ()
		{
		var link = new ControlLink (_start) { BootProbe = true };
		Assert.That (link.Tick (At (3)), Is.EqualTo (ControlLink.Step.Wait));
		Assert.That (link.Tick (At (4)), Is.EqualTo (ControlLink.Step.Probe));
		Assert.That (link.Tick (At (5)), Is.EqualTo (ControlLink.Step.Wait));
		Assert.That (link.Ready (At (6)), Is.False);
		Assert.That (link.Tick (At (12)), Is.EqualTo (ControlLink.Step.Reconnect));
		var next = new ControlLink (_start) { BootProbe = true };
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
