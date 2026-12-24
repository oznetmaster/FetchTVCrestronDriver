// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// The Commons Clause and system integration exception in LICENSE apply.

using System.Collections.Concurrent;

namespace FetchTVCrestronDriver;

// Only short synchronous transitions run here. Network work runs independently
// and posts its result. An idle receiver holds no thread or timer for the queue.
internal sealed class ReceiverLoop (Action<Exception> failed)
	{
	private readonly ConcurrentQueue<Action> _events = new ();
	private int _running;

	internal void Post (Action transition)
		{
		_events.Enqueue (transition);
		if (Interlocked.CompareExchange (ref _running, 1, 0) == 0)
			{
			_ = Task.Run (Drain);
			}
		}

	internal Task<T> ReadAsync<T> (Func<T> transition)
		{
		var done = new TaskCompletionSource<T> (TaskCreationOptions.RunContinuationsAsynchronously);
		Post (() =>
			{
				try
					{
					done.SetResult (transition ());
					}
				catch (Exception error)
					{
					done.SetException (error);
					}
			});
		return done.Task;
		}

	private void Drain ()
		{
		while (true)
			{
			while (_events.TryDequeue (out Action? transition))
				{
				try
					{
					transition ();
					}
				catch (Exception error)
					{
					try
						{
						failed (error);
						}
					catch (Exception)
						{
						/* Logging cannot stop the receiver. */
						}
					}
				}

			// A producer may have enqueued between the last read and release.
			_ = Interlocked.Exchange (ref _running, 0);
			if (_events.IsEmpty || Interlocked.CompareExchange (ref _running, 1, 0) != 0)
				{
				return;
				}
			}
		}
	}