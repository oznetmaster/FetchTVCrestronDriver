# Fetch TV Driver V2 setup

1. Use a Crestron Home processor running Early Access 4.013.0179 or newer. Load the release `FetchTVCrestronDriver.pkg` through the normal third-party driver workflow, or use Driver Feed Installer with **Include prerelease** enabled.
2. In Configure Pro, add **Cable Box → Fetch → Fetch TV Mighty and Mini**. Add one instance for each box.
3. Enter the Fetch ID or activation code, Fetch PIN, and the selected receiver's terminal ID or unique Fetch name. Match the receiver name in Fetch Mobi. These settings belong to the Home driver instance.
4. Connect the driver's single HDMI output to the physical input in Home's Routing view. Confirm that each instance controls its own receiver.
5. For a box that should stay on, set Home's **Always keep device on** option.

## Availability and playback

From build 49, **Resume playback on source selection** is optional and defaults to off. It requires the Fetch routing workaround and the correct Home source ID. When enabled, returning to a programme the driver paused as the last room switched away can resume it once. A manual pause or a pause protecting against an unexpected start stays paused. A lost connection, changed programme or uncertain route cancels a pending resume. Allow several seconds for confirmation. An awake Mini on live TV, idle or manually paused makes no recurring room queries for this feature. A Mini in standby still checks for selection so it can wake.

From build 46, the routing monitor also checks for an unexpected transition to playback. After two fresh unselected readings, it checks all rooms again before requesting a discrete Pause. A time-shifted aerial broadcast counts as playback. The client checks the current media and excludes live broadcasts, including unrecorded live TV streams that report PLAYING. If the room list is incomplete, monitoring is disabled or a receiver is just reconnecting, the driver withholds Play feedback and sends no automatic key. Select the source in Home before starting playback with another remote.

Home first shows Ready after the chosen receiver reports. If the control connection drops, **fetchControlReady** goes false, **fetchStatus** explains the interruption and the driver reconnects automatically. Commands sent during the outage are discarded. Wait for control to return before retrying a key. By default Home Ready drops after 10 seconds unless a fresh control report arrives.

**Protect availability during cloud interruption** is an optional setting for each receiver. Enable it when a brief Fetch outage disrupts another room. While control is unavailable, each fresh LAN observation of the same receiver can keep Home Ready for 25 seconds from that observation. The driver checks the Fetch service identity or verifies the known MAC address with a response. A ping to an address alone is insufficient. If those observations stop, the hold expires. A genuine loss can still interrupt other rooms. The option requires no SSH credentials.

Fetch Mobi supplies control over the internet. The Online indicator tracks network reachability separately. A reachable receiver can continue playing while control is unavailable. The driver can follow a changed IP address using a previously learned MAC address.

The optional **Enable Fetch Routing Workaround** uses the existing Home device ID, source ID, processor SSH credentials and verified host key. Live Pause independently checks the active source on each request, even when Home's queue is healthy or the diagnostic log is unavailable. A failed route lookup withholds live Pause. Recorded and time-shifted playback use the regular Pause path.

From build 45, Home receives **Play** only after a fresh room lookup confirms that a room uses this receiver for video or audio. Enable the routing workaround and enter its Home media source ID for this feedback. Until confirmed, including when monitoring is disabled or unavailable, Home sees **Other** for playing content. This prevents an unsolicited resume from announcing a playback start. The raw **fetchPlayback** property, playback commands, power and readiness remain independent. A new Play indication can wait for the next room read (normally about two seconds).

When configured, the wake watcher monitors Home from startup. It ignores a selection retained across launch, rechecks Fetch standby and verifies that the new selection is still current before waking. It never replays keys. No queue trace or diagnostic log access is required. roomQueueStatus indicates whether the watcher is armed and roomQueueChecks remains zero.
