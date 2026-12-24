// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// The Commons Clause and system integration exception in LICENSE apply.

namespace FetchTVCrestronDriver;

// The receiver loop owns each socket's FIFO. I/O runs off-loop. Completion
// returns to the loop before another key can be admitted to the transport.
internal sealed class FetchCommands (ReceiverLoop loop, Func<bool> usable, Action<Exception> failed)
	{
	internal enum Phase
		{
		Idle, Sending, Closed
		}

	internal Phase State
		{
		get;
		private set;
		}

	private readonly Queue<Work> _queued = new ();

	private sealed class Work (Func<Task> send)
		{
		internal readonly Func<Task> _send = send;
		internal readonly System.Diagnostics.Stopwatch _age = System.Diagnostics.Stopwatch.StartNew ();
		internal readonly TaskCompletionSource<bool> _done = new (TaskCreationOptions.RunContinuationsAsynchronously);
		}

	internal Task Enqueue (Func<Task> send)
		{
		if (State == Phase.Closed || !usable () || _queued.Count >= 16)
			{
			return Task.CompletedTask;
			}

		var item = new Work (send);
		_queued.Enqueue (item);
		if (State == Phase.Idle)
			{
			DispatchNext ();
			}

		return item._done.Task;
		}

	internal void Close ()
		{
		State = Phase.Closed;
		// Complete queued work immediately, keeping the in-flight route reader
		// alive until its send has actually returned.
		foreach (Work item in _queued.Skip (1))
			{
			_ = item._done.TrySetResult (false);
			}
		}

	private void DispatchNext ()
		{
		while (_queued.Count != 0)
			{
			Work item = _queued.Peek ();
			if (State != Phase.Closed && usable () && item._age.Elapsed <= TimeSpan.FromSeconds (3))
				{
				State = Phase.Sending;
				_ = Task.Run (() => SendAsync (item));
				return;
				}

			_ = _queued.Dequeue ();
			_ = item._done.TrySetResult (false);
			}

		if (State != Phase.Closed)
			{
			State = Phase.Idle;
			}
		}

	private async Task SendAsync (Work item)
		{
		Exception? failure = null;
		try
			{
			await item._send ().ConfigureAwait (false);
			}
		catch (Exception error)
			{
			failure = error;
			}

		loop.Post (() =>
			{
				try
					{
					if (failure != null && State != Phase.Closed)
						{
						failed (failure);
						}
					}
				finally
					{
					_ = _queued.Dequeue ();
					_ = item._done.TrySetResult (failure == null);
					DispatchNext ();
					}
			});
		}
	}