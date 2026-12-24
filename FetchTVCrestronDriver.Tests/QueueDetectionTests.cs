// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// The Commons Clause and system integration exception in LICENSE apply.

using HomeQueueDetection;

using NUnit.Framework;

namespace FetchTVCrestronDriver.Tests;

[TestFixture]
public class QueueDetectionTests
	{
	private static readonly DateTime _start = new (2026, 1, 1, 3, 35, 40);
	private const string REJECTION = @"Drivers\Fetch TV Mighty and Mini\52192\Queue: Internal Error: Enqueue: ProducerConsumerQueue ""52192|Fetch Fetch TV Mighty and Mini"" is disposed and cannot queue any new work: Crestron.Tools.Runtime.Drivers.Capabilities.DeviceCapabilityComponent+<>c__DisplayClass26_0.Void <Execute>b__0()";
	private const string TRACE = "L:01 [03:35:47]: NotUserVisible|Warning|System|NA|GeneralMessage|[5071] [CSTP#3238   ] [WARNING] " + REJECTION;
	private const string ERR = "Warning: SimplSharpPro[App00] # 2026-01-01 03:35:47 # Crestron Home: " + REJECTION;

	private static FetchPauseRouteSettings Settings (int id) => new (id, 52194, "", "", "", "");

	[Test]
	public async Task RealMightySignatureNeedsIndependentConfirmationAndNeverEnablesAnotherDevice ()
		{
		QueueTarget target = Settings (52192).Queue;
		var trace = new NativeQueueTrace (target, _start);
		Assert.That (new NativeQueueTrace (Settings (52224).Queue, _start).Inspect (TRACE, _start), Is.Null);
		Assert.That (trace.Inspect (TRACE.Replace ("Fetch Fetch", "LG Fetch"), _start), Is.Null);
		NativeAttempt? attempt = trace.Inspect (TRACE, _start);
		Assert.That (attempt?.Rejected, Is.True);
		var probe = new RoomQueueProbe ();
		var demand = new RoomDemand ();
		int reads = 0;
		int zones = 0;
		Task<RoomQueueProbe.Outcome> Run (int id) => probe.DecideAsync (id, demand, _ => Task.FromResult (_start),
			 _ => Task.FromResult (zones++ == 0 ? 0 : 52194), (_, _) => Task.FromResult (attempt!.Value),
			 (after, _) =>
			 {
				 reads++;
				 var evidence = new QueueEvidence (target, after);
				 evidence.Inspect (ERR.Replace ("52192", "52224"));
				 Assert.That (evidence.Disposed, Is.False);
				 evidence.Inspect (ERR);
				 return Task.FromResult (evidence.Disposed);
			 }, () =>
 {
 }, default, (_, _) => Task.CompletedTask);
		Assert.That (await Run (52192), Is.EqualTo (RoomQueueProbe.Outcome.Disposed));
		Assert.That (await Run (52192), Is.EqualTo (RoomQueueProbe.Outcome.Disposed));
		Assert.That (await Run (52224), Is.EqualTo (RoomQueueProbe.Outcome.Changed));
		Assert.That (reads, Is.EqualTo (1));
		Assert.That (demand.SelectedSource, Is.EqualTo (52194));
		}

	[Test]
	public void WakeAndPauseRemainIndependent ()
		{
		Assert.That (FetchPauseRouteGuard.IsFetchRouted (18, "[{\"CurrentAudioSourceId\":18}]"), Is.True);
		Assert.That (FetchPauseRouteGuard.IsFetchRouted (18, "[{\"CurrentVideoSourceId\":19}]"), Is.False);
		}

	[Test]
	public void RecoveryRetainsOnlyNewSelectionAndWaitsForControl ()
		{
		var active = new FetchWakeSelection ();
		Assert.That (active.Observe (false), Is.False);
		Assert.That (active.Observe (true, false), Is.False);
		Assert.That (active.Observe (true, true), Is.True);
		Assert.That (active.Observe (true, true), Is.False);
		var retained = new FetchWakeSelection ();
		Assert.That (retained.Observe (true), Is.False);
		Assert.That (active.Observe (false), Is.False);
		Assert.That (active.Observe (true, false), Is.False);
		Assert.That (active.Observe (false), Is.False);
		}
	}