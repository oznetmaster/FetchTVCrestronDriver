# Fetch TV Driver V2

An independent native Entity V2 Cable Box driver for Fetch Mighty and Mini on Crestron Home Early Access. Each driver instance controls one box. The same Home system can run multiple instances.

The beta uses **Fetch Mobi cloud control** for playback, navigation and feedback. Local reachability checks help Home preserve the selected source during a cloud interruption. Remote commands resume after the cloud session reconnects.

- [Setup and operation](HELP.md)
- [Release notes](RELEASE-NOTES.md)
- [Build provenance and release procedure](RELEASE.md)
- [License](LICENSE) and [third-party notices](THIRD-PARTY-NOTICES.txt)

The driver is distributed as a Crestron `.pkg` and as a prerelease NuGet wrapper for Driver Feed Installer. Select **Include prerelease** and use package ID `CrestronHomeDriver.Fetch.MightyMini`. The tested beta targets Crestron Home Early Access 4.013.0179 or later.

## Development

Use PowerShell 7, .NET 10 and the .NET Framework 4.7.2 targeting pack. Restore from NuGet.org using the pinned [FetchTVClient 1.0.2 dependency](eng/README.md). Run:

```powershell
dotnet test FetchTVCrestronDriver.Tests/FetchTVCrestronDriver.Tests.csproj -c Release -f net472
```

For a development package, use `Build-Package.ps1` with Crestron SDK 30 ManifestUtil, ILRepack 2.0.45, the shared BuildAutomation driver packaging scripts, and the full DevTools console 1.33.0. The build stages and verifies the exact dependency notices against the DLLs actually merged, using dependency-notices.json.

