// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// The Commons Clause and system integration exception in LICENSE apply.

using NUnit.Framework;

namespace FetchTVCrestronDriver.Tests;

[TestFixture]
public sealed class StateMachineTests
	{
	private static readonly DateTime _start = new (2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

	[Test]
	public void WatchdogSchedulesOnlyOutstandingDeadlines ()
		{
		var link = new ControlLink (_start);
		Assert.That (link.Delay (_start), Is.EqualTo (TimeSpan.FromSeconds (12)));
		_ = link.Accept (_start.AddSeconds (3), _start.AddSeconds (3));
		Assert.That (link.Tick (_start.AddSeconds (12)), Is.EqualTo (ControlLink.Step.Wait));
		Assert.That (link.Delay (_start.AddSeconds (12)), Is.EqualTo (TimeSpan.FromSeconds (9)));
		Assert.That (link.Tick (_start.AddSeconds (21)), Is.EqualTo (ControlLink.Step.Probe));
		Assert.That (link.State, Is.EqualTo (ControlLink.Phase.Probing));
		Assert.That (link.Delay (_start.AddSeconds (21)), Is.EqualTo (TimeSpan.FromSeconds (10)));
		_ = link.Accept (_start.AddSeconds (3), _start.AddSeconds (25));
		Assert.That (link.State, Is.EqualTo (ControlLink.Phase.Probing));
		_ = link.Accept (_start.AddSeconds (26), _start.AddSeconds (26));
		Assert.That (link.State, Is.EqualTo (ControlLink.Phase.Reporting));
		Assert.That (link.Delay (_start.AddSeconds (31)), Is.EqualTo (TimeSpan.FromSeconds (13)));
		link.Close ();
		Assert.That (link.Tick (_start.AddSeconds (31)), Is.EqualTo (ControlLink.Step.Reconnect));
		}

	[Test]
	public void MissedProbeWindowSuspendsUntilTheAbsoluteDeadline ()
		{
		var link = new ControlLink (_start);
		_ = link.Accept (_start, _start);
		Assert.That (link.Delay (_start.AddSeconds (18).AddTicks (-1)), Is.EqualTo (TimeSpan.FromMilliseconds (1)));
		Assert.That (link.Tick (_start.AddSeconds (28)), Is.EqualTo (ControlLink.Step.Suspend));
		Assert.That (link.Delay (_start.AddSeconds (28)), Is.EqualTo (TimeSpan.FromSeconds (37)));
		Assert.That (link.Tick (_start.AddSeconds (65)), Is.EqualTo (ControlLink.Step.Reconnect));
		}

	[TestCase (false, false, true, "Park")]
	[TestCase (false, true, false, "Park")]
	[TestCase (false, true, true, "LearnIdentity")]
	[TestCase (true, true, false, "CheckOutage")]
	[TestCase (true, false, false, "CheckOutage")]
	public void LanScheduling (bool outage, bool address, bool needsIdentity, string phase) =>
		Assert.That (Receiver.PlanPresence (outage, address, needsIdentity).ToString (), Is.EqualTo (phase));

	[Test]
	public void WakeNeedsAnEdgeAndCanBeCancelledWhileWaiting ()
		{
		var selection = new FetchWakeSelection ();
		Assert.That (selection.Observe (true, false), Is.False);
		Assert.That (selection.Observe (true), Is.False);
		_ = selection.Observe (false);
		_ = selection.Observe (true, false);
		Assert.That (selection.State, Is.EqualTo (FetchWakeSelection.Phase.PendingControl));
		_ = selection.Observe (false, false);
		Assert.That (selection.Observe (false), Is.False);
		Assert.That (selection.Observe (true), Is.True);
		Assert.That (selection.Observe (true), Is.False);
		}

	private sealed class CommandFixture
		{
		private readonly ReceiverLoop _loop = new (error => throw error);
		private readonly FetchCommands _commands;

		internal CommandFixture (Func<bool> ready, Action<Exception> failed) => _commands = new (_loop, ready, failed);

		internal Task Enqueue (Func<Task> send) => _loop.ReadAsync (() => _commands.Enqueue (send)).Unwrap ();

		internal void Suspend () => _loop.Post (_commands.DiscardPending);

		internal void CloseFromTransition () => _commands.Close ();

		internal void Close () => _loop.Post (_commands.Close);

		internal FetchCommands.Phase State => _commands.State;

		internal Task FlushAsync () => _loop.ReadAsync (() => true);
		}

	[Test]
	public async Task QuickRecoveryDoesNotReplayQueuedOrUnavailableKeys ()
		{
		bool ready = true;
		var queue = new CommandFixture (() => ready, e => throw e);
		TaskCompletionSource<bool> block = Signal ();
		int sends = 0;
		Task Send ()
			{
			_ = Interlocked.Increment (ref sends);
			return Task.CompletedTask;
			}

		Task first = queue.Enqueue (() => block.Task);
		Task pending = queue.Enqueue (Send);
		await queue.FlushAsync ();
		ready = false;
		queue.Suspend ();
		await queue.Enqueue (Send);
		Assert.That (await Task.WhenAny (pending, Task.Delay (1500)), Is.SameAs (pending));
		ready = true;
		Task next = queue.Enqueue (Send);
		block.SetResult (true);
		await Task.WhenAll (first, pending, next);
		Assert.That (sends, Is.EqualTo (1));
		}

	[Test]
	public async Task ReentrantCallbacksCannotInterruptATransition ()
		{
		var order = new List<int> ();
		TaskCompletionSource<bool> done = Signal ();
		var events = new ReceiverLoop (e => done.TrySetException (e));
		events.Post (() =>
		{
			order.Add (1);
			events.Post (() =>
			{
				order.Add (3);
				done.SetResult (true);
			});
			order.Add (2);
		});
		_ = await done.Task;
		Assert.That (order, Is.EqualTo ([1, 2, 3]));
		}

	[Test]
	public async Task ConcurrentProducersNeverShareTheConsumer ()
		{
		int inside = 0;
		int overlap = 0;
		int received = 0;
		var events = new ReceiverLoop (_ => Interlocked.Increment (ref overlap));
		await Task.WhenAll (Enumerable.Range (0, 8).Select (_ => Task.Run (() =>
		{
			for (int n = 0; n < 250; n++)
				{
				events.Post (() =>
			{
				if (Interlocked.Increment (ref inside) != 1)
					{
					_ = Interlocked.Increment (ref overlap);
					}

				received++;
				_ = Interlocked.Decrement (ref inside);
			});
				}
		})));
		Assert.That (await events.ReadAsync (() => received), Is.EqualTo (2000));
		Assert.That (overlap, Is.Zero);
		}

	[Test]
	public async Task CallbackFailureDoesNotStrandTheQueue ()
		{
		int errors = 0;
		var events = new ReceiverLoop (_ => errors++);
		events.Post (() => throw new IOException ());
		Assert.That (await events.ReadAsync (() => errors), Is.EqualTo (1));
		}

	private static TaskCompletionSource<bool> Signal () => new (TaskCreationOptions.RunContinuationsAsynchronously);

	[Test]
	public async Task OneWriterPreservesOrderAndBoundsTheOutstandingWork ()
		{
		var sent = new List<int> ();
		TaskCompletionSource<bool> first = Signal ();
		var queue = new CommandFixture (() => true, _ =>
 {
 });
		Task[] jobs = [.. Enumerable.Range (0, 20).Select (i => queue.Enqueue (async () =>
		{
			_ = await first.Task;
			sent.Add (i);
		}))];
		await queue.FlushAsync ();
		first.SetResult (true);
		await Task.WhenAll (jobs);
		Assert.That (sent, Is.EqualTo (Enumerable.Range (0, 16)));
		}

	[Test]
	public async Task ReplacementDoesNotBlockBehindOrReplayOldSocketWork ()
		{

		var old = new CommandFixture (() => true, _ =>
 {
 });
		TaskCompletionSource<bool> started = Signal ();
		TaskCompletionSource<bool> release = Signal ();
		Task held = old.Enqueue (async () =>
		{
			started.SetResult (true);
			_ = await release.Task;
		});
		_ = await started.Task;
		int sent = 0;
		Task Key ()
			{
			sent++;
			return Task.CompletedTask;
			}

		Task dropped = old.Enqueue (Key);
		old.Close ();
		await old.FlushAsync ();
		var fresh = new CommandFixture (() => true, _ =>
 {
 });
		try
			{
			await fresh.Enqueue (Key);
			Assert.That (dropped.IsCompleted, Is.True);
			Assert.That (held.IsCompleted, Is.False);
			}
		finally
			{
			release.SetResult (true);
			}

		await held;
		await old.Enqueue (Key);
		Assert.That (sent, Is.EqualTo (1));
		Assert.That (old.State, Is.EqualTo (FetchCommands.Phase.Closed));
		}

	[Test]
	public async Task CommandFailureCanCloseItsOwnQueueAndSuppressFollowingKeys ()
		{
		TaskCompletionSource<bool> gate = Signal ();
		int failures = 0;
		int later = 0;
		CommandFixture? queue = null;
		queue = new CommandFixture (() => true, _ =>
		{
			failures++;
			queue!.CloseFromTransition ();
		});
		Task failing = queue.Enqueue (async () =>
		{
			_ = await gate.Task;
			throw new IOException ();
		});
		Task next = queue.Enqueue (() =>
		{
			later++;
			return Task.CompletedTask;
		});
		gate.SetResult (true);
		await Task.WhenAll (failing, next);
		Assert.That ((failures, later), Is.EqualTo ((1, 0)));
		}

	[Test]
	public async Task ReadinessIsCheckedAgainAtDispatch ()
		{
		bool ready = true;
		int sent = 0;
		var queue = new CommandFixture (() => ready, _ =>
 {
 });
		TaskCompletionSource<bool> gate = Signal ();
		Task head = queue.Enqueue (async () =>
		{
			_ = await gate.Task;
			ready = false;
		});
		Task next = queue.Enqueue (() =>
		{
			sent++;
			return Task.CompletedTask;
		});
		gate.SetResult (true);
		await Task.WhenAll (head, next);
		Assert.That (sent, Is.Zero);
		}

	[Test]
	public async Task FailingLoggerCannotStrandLaterTransitions ()
		{
		var loop = new ReceiverLoop (_ => throw new InvalidOperationException ());
		loop.Post (() => throw new IOException ());
		Task<int> next = loop.ReadAsync (() => 42);
		Assert.That (await Task.WhenAny (next, Task.Delay (3000)), Is.SameAs (next));
		Assert.That (await next, Is.EqualTo (42));
		}
	}