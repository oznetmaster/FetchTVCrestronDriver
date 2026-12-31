// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// The Commons Clause and system integration exception in LICENSE apply.

using HomePlaybackProtection;

using NUnit.Framework;

namespace FetchTVCrestronDriver.Tests;

[TestFixture]
public class PauseSnapshotTests
	{
	private sealed class Reader (Func<Task<RouteUse>> read) : IRouteReader
		{
		public Task<RouteUse> ReadAsync (CancellationToken token) => read ();
		public void Dispose ()
			{
			}
		}

	private static FetchPauseRouteGuard Guard () =>
		new (new (1, 2, "", "", "", ""), _ => { }, _ => { });

	[Test]
	public async Task ReturningBeforeMediaFeedbackDoesNotAuthoriseDeparturePause ()
		{
		FetchPauseRouteGuard guard = Guard ();
		RouteUse route = RouteUse.Unused;
		var read = new TaskCompletionSource<bool> (TaskCreationOptions.RunContinuationsAsynchronously);
		using var reader = new Reader (() =>
			{
				Task<RouteUse> response = Task.FromResult (route);
				_ = read.TrySetResult (true);
				return response;
			});
		guard.Attach (reader, CancellationToken.None, () => { });
		Func<CancellationToken, Task<bool>> departure = guard.CapturePause ();
		Assert.That (await Task.WhenAny (read.Task, Task.Delay (3000)), Is.SameAs (read.Task));
		route = RouteUse.Selected;
		Assert.That (await departure (CancellationToken.None), Is.False);
		Assert.That (await guard.CapturePause () (CancellationToken.None), Is.True);
		}

	[Test]
	public async Task LateConnectionAndReplacedSessionCannotAuthorisePause ()
		{
		FetchPauseRouteGuard guard = Guard ();
		Func<CancellationToken, Task<bool>> missing = guard.CapturePause ();
		using var reader = new Reader (() => Task.FromResult (RouteUse.Selected));
		guard.Attach (reader, CancellationToken.None, () => { });
		Assert.That (await missing (CancellationToken.None), Is.False);
		Func<CancellationToken, Task<bool>> previous = guard.CapturePause ();
		using var current = new Reader (() => Task.FromResult (RouteUse.Selected));
		guard.Attach (current, CancellationToken.None, () => { });
		guard.Detach (reader);
		Assert.That (await previous (CancellationToken.None), Is.False);
		Assert.That (await guard.CapturePause () (CancellationToken.None), Is.True);
		}

	[Test]
	public async Task BrokenReaderFailsClosedAndRequestsRecoveryOnce ()
		{
		FetchPauseRouteGuard guard = Guard ();
		int attempts = 0;
		using var reader = new Reader (() => throw new IOException ());
		guard.Attach (reader, CancellationToken.None, () => attempts++);
		Assert.That (await guard.CapturePause () (CancellationToken.None), Is.False);
		Assert.That (await guard.CapturePause () (CancellationToken.None), Is.False);
		Assert.That (attempts, Is.EqualTo (1));
		}
	}