// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// The Commons Clause and system integration exception in LICENSE apply.

namespace FetchTVCrestronDriver;

// The receiver loop owns each socket's FIFO. I/O runs off-loop. Completion
// returns to the loop before another key can be admitted to the transport.
internal sealed class FetchCommands (ReceiverLoop loop, Func<bool> usable, Action<Exception> failed, Func<string>? playback = null)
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

	private CommandHistory.Entry? _observed;

	internal void Observe (string state) => _observed?.Observe (state);

	private sealed class Work (Func<Task> send, CommandHistory.Entry? entry)
		{
		internal readonly CommandHistory.Entry? _entry = entry;
		internal readonly Func<Task> _send = send;
		internal readonly System.Diagnostics.Stopwatch _age = System.Diagnostics.Stopwatch.StartNew ();
		internal readonly TaskCompletionSource<bool> _done = new (TaskCreationOptions.RunContinuationsAsynchronously);
		}

	internal Task Enqueue (Func<Task> send, CommandHistory.Entry? entry = null)
		{
		string? reason = State == Phase.Closed ? "closed" : !usable () ? "not-ready" : _queued.Count >= 16 ? "full" : null;
		if (reason != null)
			{
			entry?.Finish (reason);
			return Task.CompletedTask;
			}

		var item = new Work (send, entry);
		_queued.Enqueue (item);
		if (State == Phase.Idle)
			{
			DispatchNext ();
			}

		return item._done.Task;
		}

	internal void Close ()
		{
		if (State == Phase.Closed)
			{
			return;
			}

		State = Phase.Closed;
		DiscardPending ();
		}

	// Keep only the in-flight send until its completion returns to the loop.
	// Even an immediate recovery must never replay keys from before the gap.
	internal void DiscardPending ()
		{
		_observed = null;
		if (_queued.Count < 2)
			return;

		Work current = _queued.Dequeue ();
		while (_queued.Count > 0)
			{
			Work item = _queued.Dequeue ();
			item._entry?.Finish (State == Phase.Closed ? "closed" : "not-ready");
			_ = item._done.TrySetResult (false);
			}

		_queued.Enqueue (current);
		}

	private void DispatchNext ()
		{
		while (_queued.Count != 0)
			{
			Work item = _queued.Peek ();
			string? reason = State == Phase.Closed ? "closed" : !usable () ? "not-ready" :
				item._age.Elapsed > TimeSpan.FromSeconds (3) ? "expired" : null;
			if (reason == null)
				{
				State = Phase.Sending;
				_observed = item._entry;
				_observed?.Dispatch (playback?.Invoke () ?? "");
				_ = Task.Run (() => SendAsync (item));
				return;
				}

			_ = _queued.Dequeue ();
			if (!item._done.Task.IsCompleted)
				{
				item._entry?.Finish (reason);
				}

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
					item._entry?.Finish (failure switch
						{
							OperationCanceledException => "cancelled",
							null => State == Phase.Closed ? "returned-closed" : "returned",
							_ => "failed-" + failure.GetType ().Name
							});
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