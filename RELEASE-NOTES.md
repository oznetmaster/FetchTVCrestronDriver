# Fetch TV V2 0.2.1-beta.1

Fetch TV V2 0.2.1-beta.1 contains Crestron driver build `0.1.001.0089`. Requires Crestron Home 4.013.0179 Early Access or later with Crestron Drivers SDK 30 support.

**Read online:** [README](https://github.com/oznetmaster/FetchTVCrestronDriver/blob/native-v2-v0.2.1-beta.1/README.md) · [Changelog](https://github.com/oznetmaster/FetchTVCrestronDriver/blob/native-v2-v0.2.1-beta.1/CHANGELOG.md) · [Installation and configuration](https://github.com/oznetmaster/FetchTVCrestronDriver/blob/native-v2-v0.2.1-beta.1/HELP.md)

An active internet connection is required for playback control, navigation and feedback through the Fetch Mobi cloud service. Local reachability helps Home preserve the source during an outage. Local playback may continue.

- Improves recovery from delayed first reports and gaps in cloud feedback. Control readiness, LAN availability and connection recovery have separate deadlines. Fresh receiver reports can restore control on the existing socket.
- Keeps manual commands gated on fresh receiver feedback; drops expired queued commands and prevents replay on a replacement socket.
- Samples Home's current route at receipt of a discrete live Pause using the existing room observer. An unconfirmed or no-longer-selected source withholds live Pause. The observer stays connected in LIVE mode without recurring route reads. Recorded and time-shifted playback retain the regular Pause path.
- Adds bounded command and recovery diagnostics and a persistent, sanitized cloud incident history. Command return and observed feedback are distinct.
- Keeps the existing public FetchTVClient 1.1.0 dependency, existing configuration fields and shared Home media source pin.

The earlier lab build 0.1.001.0087 was verified with Mighty/Mini receivers, including deliberate Pause/Play, short and long source switches and Room Off. The public build uses the reviewed driver recovery and Pause logic with the publicly released client. Existing settings remain compatible and require no migration.

Release validation: 162 net472 regression tests passed, the retained build compiled with zero warnings/errors, and the repository whitespace and style checks passed. The frozen package contains verified dependency notices.

Live qualification on 31 December 2026 used this exact frozen build on both designated Crestron Home processors, across three Fetch receivers. Existing settings and routing were verified. Live playback continued through source switching, and a single Menu press opened the menu immediately in both test environments. Both rooms were returned to Off. These observations establish the tested outcome for build 0089.
