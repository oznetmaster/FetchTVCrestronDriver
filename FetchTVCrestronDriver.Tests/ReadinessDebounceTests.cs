// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// The Commons Clause and system integration exception in LICENSE apply.

using NUnit.Framework;

using ReadinessDebounce = HomeMediaAvailability.MediaAvailability;

namespace FetchTVCrestronDriver.Tests;

[TestFixture]
public class ReadinessDebounceTests
	{
	[Test]
	public async Task RecoveryAndResetCancelOnlyTheirOwnLoss ()
		{
		var events = new List<bool> ();
		object gate = new ();
		var signal = new ReadinessDebounce (gate, events.Add);
		Task first;
		Task second;
		lock (gate)
			{
			first = signal.LostAsync ();
			signal.SetNow (true);
			second = signal.LostAsync ();
			signal.Cancel ();
			}

		await Task.WhenAll (first, second);
		Assert.That (events, Is.EqualTo ([true]));
		}

	[Test]
	public async Task RepeatedLossCannotExtendDeadlineAndAnotherReceiverCanRecover ()
		{
		var first = new List<bool> ();
		var other = new List<bool> ();
		object gate = new ();
		var a = new ReadinessDebounce (gate, first.Add);
		var b = new ReadinessDebounce (gate, other.Add);
		Assert.That (ReadinessDebounce.Grace, Is.EqualTo (TimeSpan.FromSeconds (10)));
		Task longLoss;
		Task shortLoss;
		var elapsed = System.Diagnostics.Stopwatch.StartNew ();
		lock (gate)
			{
			longLoss = a.LostAsync ();
			shortLoss = b.LostAsync ();
			}

		await Task.Delay (4000);
		lock (gate)
			{
			Assert.That (first, Is.Empty);
			Assert.That (other, Is.Empty);
			Assert.That (a.LostAsync ().IsCompleted, Is.True);
			b.SetNow (true);
			}

		await shortLoss;
		Assert.That (await Task.WhenAny (longLoss, Task.Delay (8500)), Is.SameAs (longLoss));
		await longLoss;
		Assert.That (elapsed.ElapsedMilliseconds, Is.GreaterThanOrEqualTo (9950));
		Assert.That (first, Is.EqualTo ([false]));
		Assert.That (other, Is.EqualTo ([true]));
		lock (gate)
			{
			a.SetNow (true);
			}

		Assert.That (first, Is.EqualTo ([false, true]));
		}
	}