# Fetch TV Driver V2

## Current beta

Fetch TV V2 0.2.0-beta.1 contains Crestron driver build `0.1.001.0055`. Requires Crestron Home 4.013.0179 Early Access or later with Crestron Drivers SDK 30 support.

An active internet connection is required for playback control, navigation and feedback through the Fetch Mobi cloud service.

Clone with `git clone --recurse-submodules`. In an existing checkout, run `git submodule update --init --recursive`. The checkout pins CrestronHomeMediaCommon at `shared/CrestronHomeMediaCommon`.

An independent native Entity V2 Cable Box driver for Fetch Mighty and Mini on Crestron Home Early Access. Each driver instance controls one box. The same Home system can run multiple instances.

The beta uses **Fetch Mobi cloud control** for playback, navigation and feedback. Local reachability checks help Home preserve the selected source during a cloud interruption. Remote commands resume after the cloud session reconnects.

- [Setup and operation](HELP.md)
- [Release notes](RELEASE-NOTES.md)
- [Build provenance and release procedure](RELEASE.md)
- [License](LICENSE) and [third-party notices](THIRD-PARTY-NOTICES.txt)

The driver is distributed as a Crestron `.pkg` and as a prerelease NuGet wrapper for Driver Feed Installer. Select **Include prerelease** and use package ID `CrestronHomeDriver.Fetch.MightyMini`. The tested beta targets Crestron Home Early Access 4.013.0179 or later.

## Development

Use PowerShell 7, .NET 10 and the .NET Framework 4.7.2 targeting pack. Restore from NuGet.org using the pinned [FetchTVClient 1.1.0 dependency](eng/README.md). Run:

```powershell
dotnet test FetchTVCrestronDriver.Tests/FetchTVCrestronDriver.Tests.csproj -c Release -f net472
```

The package script selects the SDK from the repository root even when launched from another directory. The shared dependency hashes were verified with .NET SDK 10.0.116. Use the same SDK for testing and packaging.

For a development package, use `Build-Package.ps1` with Crestron SDK 30 ManifestUtil, ILRepack 2.0.45, the shared BuildAutomation driver packaging scripts, and the full DevTools console 1.33.0. The build stages and verifies the exact dependency notices against the DLLs actually merged, using dependency-notices.json.

## Shared Home console

Keep HomeQueueDetection beside this checkout for source builds. Fetch references that project directly. Its DLL is merged into the standalone driver package and covered by the dependency inventory. See [Fetch routing and live Pause](HELP.md) for configuration. Receiver cloud recovery, live Pause and selection-based standby recovery are separate decisions.

## Shared media availability

Build 44 links ../HomeMediaAvailability/MediaAvailability.cs from the sibling source directory. The compiler includes it in the driver assembly. The installer only needs the packaged driver. The optional per-receiver setting is documented in [Availability and playback](HELP.md#availability-and-playback). After updating an existing instance, open its configuration wizard and save the setting to persist it.
