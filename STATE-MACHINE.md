# Fetch receiver state machines

An active internet connection is required for playback control, navigation and feedback through the Fetch Mobi cloud service. Local playback may continue during an outage. LAN presence can keep a source available in Home while `fetchControlReady` is false.

## Ownership and ordering

Each receiver owns one [event loop](FetchTVCrestronDriver/ReceiverLoop.cs). SDK callbacks, socket events and worker completions enqueue short transitions. An interlocked flag schedules one drain of the concurrent queue. The drain releases ownership and checks for a racing enqueue before it exits. No thread waits for new work while the queue is empty.

Network calls run outside the drain. A worker can await a transition via `ReadAsync`. Its continuation runs asynchronously. Never block the drain on another event or a network task. Check the session, socket or route revision before applying a late result.

The SDK requires synchronous configuration errors. [Receiver](FetchTVCrestronDriver/Receiver.cs) serialises the merge of partial settings and the enqueue of an accepted configuration under one short lock. Disposal uses an interlocked flag. Cancellation, notifications and transport calls run outside the configuration lock.

## Transitions

| Owner | Trigger | Result |
| --- | --- | --- |
| [Cloud session](FetchTVCrestronDriver/Receiver.Cloud.cs) | New configuration | Connect and resolve one terminal. Rejection or an unknown terminal ends this attempt. |
| Cloud session | Recoverable connection failure | Stop accepting commands and retry after 1, 2, 4, 8, 15 then 30 seconds, plus jitter. Stable reports for 45 seconds reset the failure count on disconnect. |
| [Retry policy](FetchTVCrestronDriver/ReceiverRetry.cs) | First verified LAN return after a missing observation during an outage | Interrupt the retry wait once. Cap further delays at four seconds plus jitter for up to one minute. End recovery on fresh cloud feedback. LAN return alone cannot restore control. |
| Retry policy | Explicit reconnect while controllable | Skip the next retry wait once. Keep the failure counter. |
| Control link | New socket during recovery with receiver presence not known missing, still waiting for a report at four seconds | Request one media refresh on this socket. A verified LAN return can trigger an earlier probe. Keep the initial report timeout. |
| [Control link](FetchTVCrestronDriver/ControlLink.cs) | First report missing for 12 seconds | Reconnect or, after prior failure when eligible, spend the existing retry wait listening for a late first report. Opening a socket alone never sets control ready. A verified LAN return can interrupt that wait. |
| Control link | Fresh report | Enter Reporting and move the next deadline. Ignore old, future or out-of-order reports. |
| Control link | No new report for 18 seconds | Probe once with a refresh. At 28 seconds without fresh feedback, suspend control and discard pending commands. Listen on that socket until 65 seconds from the last report. Fresh feedback restores control; continued silence triggers reconnect. |
| [Commands](FetchTVCrestronDriver/FetchCommands.cs) | Idle and ready | Dispatch the head command. While Sending, queue subsequent work in order. Limit the queue to 16 including the command in flight. |
| Commands | Send completes | Recheck readiness and discard pending commands older than three seconds. Dispatch one valid command at a time. |
| Commands | Socket closes | Complete pending requests without sending. Keep the in-flight request alive through completion. Never replay a key on a replacement connection. |
| [LAN presence](FetchTVCrestronDriver/Receiver.Presence.cs) | Address learned or cloud lost | Learn identity, check presence during an outage, then park when no check is due. A semaphore interrupts the wait when state changes. |
| [Room observer](FetchTVCrestronDriver/Receiver.Wake.cs) | Playback or standby changes | Park, connect, read the route, wait or back off according to the current need. The first route is a baseline. Only a subsequent selection can request a wake. Loss of control can defer that wake until readiness returns. |
| Room observer | Unselected playback | Suppress unsolicited playback start feedback and recheck before pausing. Live broadcasts remain live. Time-shifted playback can be paused. Automatic resume is opt-in. |
| [Live Pause route snapshot](FetchTVCrestronDriver/FetchPauseRouteGuard.cs) | Discrete Pause received | Start a bounded route read on the existing observer connection at receipt. A replaced, absent or unconfirmed connection withholds live Pause. While LIVE, the observer maintains the connection without periodic route reads. |

## Verification

From the repository root after restore, run `./eng/Verify-Style.ps1` and `dotnet test FetchTVCrestronDriver.Tests -c Release --no-restore`. The style check covers local driver and test sources. The project excludes the legacy IsExternalInit shim. Linked libraries retain their own source and release checks.

[StateMachineTests](FetchTVCrestronDriver.Tests/StateMachineTests.cs) covers deadlines, reentrancy, concurrent producers, failed callbacks, queue capacity, ordering and closure. Before a lab update, also compare the packaged manifest, verify the notices receipt and replay the merged driver. Check both an idle reconnect and a selected reconnect. Record control readiness separately from Home availability and confirm the room returns to Off.
