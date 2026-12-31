// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// The Commons Clause and system integration exception in LICENSE apply.

using NUnit.Framework;

namespace FetchTVCrestronDriver.Tests;

[TestFixture]
public class CommandHistoryTests
	{
	[Test]
	public void RingEvictsOldestAndClearsOnReconfiguration ()
		{
		var history = new CommandHistory (() => { });
		CommandHistory.Entry old = history.Receive ("Old");
		for (int i = 0; i < CommandHistory.CAPACITY; i++)
			{
			history.Receive ("Play").Finish ("no-session");
			}

		old.Finish ("returned");
		Assert.That (history.ToString ().Split ('\n'), Has.Length.EqualTo (40));
		Assert.That (history.ToString (), Does.Not.Contain ("Old"));
		history.Clear ();
		Assert.That (history.ToString (), Is.Empty);
		}

	[Test]
	public void FeedbackIsIndependentOfReturnAndFiltersUnknownState ()
		{
		var history = new CommandHistory (() => { });
		CommandHistory.Entry entry = history.Receive ("Pause");
		entry.Dispatch ("private");
		entry.Observe ("LIVE");
		entry.RouteDenied ();
		entry.Finish ("returned");
		entry.Observe ("private");
		Assert.That (history.ToString (), Does.Contain ("during=LIVE").And.Contain ("route-denied").And.Contain ("seen=?").And.Not.Contain ("private"));
		}

	[Test]
	public async Task OnlyMostRecentDispatchOnOpenSocketObservesFeedback ()
		{
		var history = new CommandHistory (() => { });
		var loop = new ReceiverLoop (error => throw error);
		var queue = new FetchCommands (loop, () => true, _ => { }, () => "PAUSED");
		await loop.ReadAsync (() => queue.Enqueue (() => Task.CompletedTask, history.Receive ("Play"))).Unwrap ();
		await loop.ReadAsync (() => queue.Enqueue (() => Task.CompletedTask, history.Receive ("Menu"))).Unwrap ();
		string text = await loop.ReadAsync (() =>
			{
				queue.Observe ("PLAYING");
				queue.Close ();
				queue.Observe ("IDLE");
				return history.ToString ();
			});
		Assert.That (text.Split ('\n')[0], Does.Contain ("returned").And.Not.Contain ("seen="));
		Assert.That (text.Split ('\n')[1], Does.Contain ("seen=PLAYING").And.Not.Contain ("IDLE"));
		}

	[Test]
	public async Task RejectedAndFailedCommandsAreDistinguishable ()
		{
		var history = new CommandHistory (() => { });
		bool ready = false;
		var loop = new ReceiverLoop (error => throw error);
		var queue = new FetchCommands (loop, () => ready, _ => { });
		static Task Fail () => Task.FromException (new IOException ("private"));
		await loop.ReadAsync (() => queue.Enqueue (Fail, history.Receive ("Back"))).Unwrap ();
		ready = true;
		await loop.ReadAsync (() => queue.Enqueue (Fail, history.Receive ("Menu"))).Unwrap ();
		string text = history.ToString ();
		Assert.That (text, Does.Contain ("Back not-ready").And.Contain ("failed-IOException").And.Not.Contain ("private"));
		}

	[Test]
	public async Task BurstDuringBlockedCommandRecordsFullAndCloseWithoutReplay ()
		{
		var history = new CommandHistory (() => { });
		var loop = new ReceiverLoop (error => throw error);
		var queue = new FetchCommands (loop, () => true, _ => { });
		var gate = new TaskCompletionSource<bool> (TaskCreationOptions.RunContinuationsAsynchronously);
		Task[] tasks = await loop.ReadAsync (() =>
			{
				Task[] burst = [.. Enumerable.Range (0, 17).Select (_ => queue.Enqueue (() => gate.Task, history.Receive ("Play")))];
				queue.Close ();
				return burst;
			});
		gate.SetResult (true);
		await Task.WhenAll (tasks);
		string[] lines = history.ToString ().Split ('\n');
		Assert.That (lines[0], Does.Contain ("returned-closed"));
		Assert.That (lines.Count (line => line.Contains ("Play closed")), Is.EqualTo (15));
		Assert.That (lines[16], Does.Contain ("Play full"));
		}

	[Test]
	public async Task ExpiredCommandIsNotReplayed ()
		{
		var history = new CommandHistory (() => { });
		var loop = new ReceiverLoop (error => throw error);
		var queue = new FetchCommands (loop, () => true, _ => { });
		bool sent = false;
		Task[] tasks = await loop.ReadAsync (() =>
			{
				Task first = queue.Enqueue (() => Task.Delay (3100), history.Receive ("Pause"));
				Task second = queue.Enqueue (() => Task.FromResult (sent = true), history.Receive ("Play"));
				return new[] { first, second };
			});
		await Task.WhenAll (tasks);
		Assert.That (sent, Is.False);
		Assert.That (history.ToString (), Does.Contain ("Play expired"));
		}
	}