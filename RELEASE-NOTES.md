# Fetch TV V2 0.2.0-beta.1

Fetch TV V2 0.2.0-beta.1 contains Crestron driver build `0.1.001.0055`. Requires Crestron Home 4.013.0179 Early Access or later with Crestron Drivers SDK 30 support.

An active internet connection is required for playback control, navigation and feedback through the Fetch Mobi cloud service.

- Adds optional resume on source selection and an availability hold to keep Home routing steady during brief connection interruptions.
- Tracks command readiness, debounces feedback and retries transient connection failures.
- Uses FetchTVClient 1.1.0 and pins the common Home media source.

Earlier lab build .0054 was used for Mini playback and outage recovery. This package was rebuilt and checked offline.
