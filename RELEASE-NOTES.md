# Fetch TV Driver V2 0.1.0-beta.2

This beta adds the required `driver` and `pkg` NuGet tags so Driver Feed Installer can find the package with **Include prerelease** and **Only compliant driver packages** enabled. It packages the same native Entity V2 Cable Box driver for Fetch Mighty and Mini as beta.1. This release uses driver build `0.1.001.0030`, which was tested on the development lab. The supported firmware floor for this beta is Crestron Home Early Access 4.013.0179.

- Uses the Fetch Mobi cloud service for commands and playback feedback. One driver instance connects to one Fetch box.
- Keeps the receiver available to Home during a cloud interruption while recent LAN evidence is available. Cloud commands resume after reconnection.
- Retries a missing playback-state reply once on Pause. A PAUSED or missing reply does not result in a toggle.

The released build passed six Pause and Play cycles on a Mighty recording and kept the recording paused on a repeated Pause. Earlier development builds verified Mighty and Mini configuration, source transitions, and a Mini cloud interruption beyond the 35-second grace period. A temporary instrumented build verified the retry with a forced missing reply while the Mighty was both playing and paused.

See [HELP.md](HELP.md) for installation and setup. This is an independent beta integration. Fetch service changes may affect availability.
