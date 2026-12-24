# Changelog

## 0.2.0-beta.1

- Adds optional resume on source selection and an availability hold to keep Home routing steady during brief connection interruptions.
- Tracks command readiness, debounces feedback and retries transient connection failures.
- Uses FetchTVClient 1.1.0 and pins the common Home media source.

## 0.1.0-beta.4

- Include reviewed dependency notices in the standalone .pkg and verify both driver and wrapper notice content.
- Declare assembly and NuGet copyright metadata.
- Package driver build 0.1.001.0036.

## 0.1.0-beta.3

- Embed public FetchTVClient 1.0.2.
- Rediscover changed receiver addresses by learned MAC identity during cloud outages.
- Improve standby wake and live TV pause handling.
- Package driver build 0.1.001.0035.

## 0.1.0-beta.2

- Add the required `driver` and `pkg` NuGet tags for discovery with Driver Feed Installer's compliance filter enabled.
- Preserve driver build `0.1.001.0030`.

## 0.1.0-beta.1

- First public Early Access beta for Fetch Mighty and Mini.
- Keep a receiver online during a Fetch Mobi outage while fresh LAN service or ping feedback is available.
- Retry a missing playback-state reply once before deciding whether to send Pause.
