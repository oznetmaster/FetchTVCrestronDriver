# Fetch TV Driver V2 setup

1. Use a Crestron Home processor running Early Access 4.013.0179 or newer. Load the release `FetchTVCrestronDriver.pkg` through the normal third-party driver workflow, or use Driver Feed Installer with **Include prerelease** enabled.
2. In Configure Pro, add **Cable Box → Fetch → Fetch TV Mighty and Mini**. Add one instance for each box.
3. Enter the Fetch ID or activation code, Fetch PIN, and the selected receiver's terminal ID or unique Fetch name. Match the receiver name in Fetch Mobi. These settings belong to the Home driver instance.
4. Connect the driver's single HDMI output to the physical input in Home's Routing view. Confirm that each instance controls its own receiver.
5. For a box that should stay on, set Home's **Always keep device on** option.

## Availability and playback

Control uses Fetch Mobi over the internet. An interruption can disable cloud commands while the box continues local playback. The driver uses fresh LAN service feedback or ping to keep Home from dropping the source during that interruption. After learning a receiver's identity on the LAN, the driver can rediscover a changed address by its MAC address. Each instance maintains its own identity.

The optional **Enable Live TV Pause Workaround** checks the active Fetch source through the processor's SSH media query. Configure the Home device and source IDs, processor SSH details, and verified SSH host key fingerprint only if the workaround is needed. Recorded and time-shifted playback use the regular Pause path. If the route query fails, the workaround leaves a live broadcast running.

