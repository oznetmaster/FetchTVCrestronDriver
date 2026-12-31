# Fetch TV Driver V2

## Current beta

Fetch TV V2 0.2.1-beta.1 contains Crestron driver build `0.1.001.0089`. Requires Crestron Home 4.013.0179 Early Access or later with Crestron Drivers SDK 30 support.

An active internet connection is required for playback control, navigation and feedback through the Fetch Mobi cloud service.

Clone with `git clone --recurse-submodules`. In an existing checkout, run `git submodule update --init --recursive`. The checkout pins CrestronHomeMediaCommon at `shared/CrestronHomeMediaCommon`.

An independent native Entity V2 Cable Box driver for Fetch Mighty and Mini on Crestron Home Early Access. Each driver instance controls one box. The same Home system can run multiple instances.

The beta uses **Fetch Mobi cloud control** for playback, navigation and feedback. Local reachability checks help Home preserve the selected source during a cloud interruption. Remote commands resume after fresh receiver feedback returns. A stalled connection can resume without a new login.

- [Setup and operation](https://github.com/oznetmaster/FetchTVCrestronDriver/blob/native-v2-v0.2.1-beta.1/HELP.md)
- [Changelog](https://github.com/oznetmaster/FetchTVCrestronDriver/blob/native-v2-v0.2.1-beta.1/CHANGELOG.md)
- [Release notes](https://github.com/oznetmaster/FetchTVCrestronDriver/blob/native-v2-v0.2.1-beta.1/RELEASE-NOTES.md)
- [Build provenance and release procedure](https://github.com/oznetmaster/FetchTVCrestronDriver/blob/native-v2-v0.2.1-beta.1/RELEASE.md)
- [License](https://github.com/oznetmaster/FetchTVCrestronDriver/blob/native-v2-v0.2.1-beta.1/LICENSE) and [third-party notices](https://github.com/oznetmaster/FetchTVCrestronDriver/blob/native-v2-v0.2.1-beta.1/THIRD-PARTY-NOTICES.txt)

The driver is distributed as a Crestron `.pkg` and as a prerelease NuGet wrapper for Driver Feed Installer. Select **Include prerelease** and use package ID `CrestronHomeDriver.Fetch.MightyMini`. The tested beta targets Crestron Home Early Access 4.013.0179 or later.

Download from [GitHub](https://github.com/oznetmaster/FetchTVCrestronDriver/releases/tag/native-v2-v0.2.1-beta.1) or [NuGet](https://www.nuget.org/packages/CrestronHomeDriver.Fetch.MightyMini/0.2.1-beta.1).

## Development

Use PowerShell 7, .NET 10 and the .NET Framework 4.7.2 targeting pack. Restore from NuGet.org using the pinned [FetchTVClient 1.1.0 dependency](https://github.com/oznetmaster/FetchTVCrestronDriver/blob/native-v2-v0.2.1-beta.1/eng/README.md). Run:

```powershell
dotnet test FetchTVCrestronDriver.Tests/FetchTVCrestronDriver.Tests.csproj -c Release -f net472
```

The package script selects the SDK from the repository root even when launched from another directory. The release was verified with .NET SDK 10.0.405. Use the same SDK for testing and packaging; verify source-built dependency hashes against the exact compiled merge inputs.

For a development package, use `Build-Package.ps1` with Crestron SDK 30 ManifestUtil, ILRepack 2.0.45, the shared BuildAutomation driver packaging scripts, and the full DevTools console 1.37.0. The build stages and verifies the exact dependency notices against the DLLs actually merged, using dependency-notices.json.

## Shared Home console

Fetch references the HomeQueueDetection project in the pinned shared source submodule. Its DLL is merged into the standalone driver package and covered by the dependency inventory. See [Fetch routing and live Pause](https://github.com/oznetmaster/FetchTVCrestronDriver/blob/native-v2-v0.2.1-beta.1/HELP.md) for configuration. Receiver cloud recovery, live Pause and selection-based standby recovery are separate decisions.

## Shared media availability

The driver links HomeMediaAvailability/MediaAvailability.cs from the pinned shared source submodule. The compiler includes it in the driver assembly. The installer only needs the packaged driver. The optional per-receiver settings are documented in [Availability and playback](https://github.com/oznetmaster/FetchTVCrestronDriver/blob/native-v2-v0.2.1-beta.1/HELP.md#availability-and-playback). Existing settings remain compatible.
