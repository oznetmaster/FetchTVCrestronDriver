// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// The Commons Clause and system integration exception in LICENSE apply.

using HomeMediaAvailability;

using NUnit.Framework;

namespace FetchTVCrestronDriver.Tests;

[TestFixture]
public class AvailabilityTests
	{
	[Test]
	public async Task ConfirmationsSustainOnlyAPendingLossAndStopOnRecovery ()
		{
		object gate = new ();
		var events = new List<bool> ();
		var signal = new MediaAvailability (gate, events.Add);
		signal.Enable (true);
		signal.ConfirmPresence (TimeSpan.FromSeconds (25));
		Assert.That (events, Is.Empty);
		signal.SetNow (true);
		Task pending = signal.LostAsync ();
		signal.ConfirmPresence (TimeSpan.FromSeconds (25));
		await Task.Delay (10600);
		lock (gate)
			{
			Assert.That (events, Is.EqualTo ([true]));
			Assert.That (pending.IsCompleted, Is.False);
			signal.SetNow (true);
			}

		await pending;
		signal.SetNow (false);
		signal.ConfirmPresence (TimeSpan.FromSeconds (25));
		Assert.That (events, Is.EqualTo ([true, true, false]));
		}

	[Test]
	public async Task NoEvidenceDisabledAndExpiredHoldsFailClosed ()
		{
		var states = new bool[4];
		MediaAvailability[] guards = [.. Enumerable.Range (0, 4).Select (i => new MediaAvailability (new object (), x => states[i] = x))];
		var tasks = new List<Task> ();
		for (int i = 0; i < 4; i++)
			{
			guards[i].Enable (i != 0);
			guards[i].SetNow (true);
			tasks.Add (guards[i].LostAsync ());
			if (i != 1)
				{
				guards[i].ConfirmPresence (TimeSpan.FromSeconds (i == 2 ? 12 : 25));
				}
			}

		await Task.Delay (10800);
		Assert.That (states, Is.EqualTo ([false, false, true, true]));
		guards[3].Enable (false);
		Assert.That (states[3], Is.False);
		await Task.WhenAll (tasks);
		foreach (MediaAvailability? g in guards)
			{
			g.ConfirmPresence (TimeSpan.FromSeconds (25));
			}

		Assert.That (states, Is.EqualTo ([false, false, false, false]));
		}

	[Test]
	public void PingAloneOrWrongIdentityMustNotExtend ()
		{
		var binding = new FetchLanBinding ();
		binding.UseCloudAddress ("192.0.2.1");
		DateTime now = DateTime.UtcNow;
		_ = binding.Observe ("id", null, true, true, now);
		_ = binding.Observe (null, null, true, false, now);
		Assert.That (binding.VerifiedNow, Is.False);
		_ = binding.Observe ("id", null, false, false, now);
		Assert.That (binding.VerifiedNow, Is.True);
		_ = binding.Observe ("other", null, true, false, now);
		Assert.That (binding.VerifiedNow, Is.False);
		binding.UseCloudAddress ("192.0.2.2");
		_ = binding.Observe (null, "mac", true, true, now);
		_ = binding.Observe (null, "mac", true, false, now);
		Assert.That (binding.VerifiedNow, Is.True);
		_ = binding.Observe (null, "wrong", true, false, now);
		Assert.That (binding.VerifiedNow, Is.False);
		}
	}