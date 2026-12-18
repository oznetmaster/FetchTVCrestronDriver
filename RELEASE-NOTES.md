# Fetch TV Driver V2 0.1.0-beta.3

Driver build 0.1.001.0035 targets Crestron Home Early Access 4.013.0179 or later and embeds the public FetchTVClient 1.0.2 package.

- Retry missing playback-state feedback and preserve live broadcasts during automatic source changes.
- Wake a selected receiver from standby while respecting Home's Always keep device on option.
- Retain LAN presence during Fetch Mobi cloud outages and rediscover a receiver whose IP address changes using its learned MAC identity.
- Continue to expose the compliant NuGet wrapper and loader manifest.

Development testing of the preceding builds confirmed standby wake, continued LAN availability during a cloud outage exceeding 35 seconds, and local address migration with cloud connectivity available. Simulated tests cover a simultaneous cloud outage and DHCP address change, including rejection of the other receiver's identity. Build 0.1.001.0035 is validated offline against the public client. Live testing of that exact package remains pending.

See [HELP.md](HELP.md) for installation and setup. Fetch Mobi is a cloud service and may change independently of this driver.
