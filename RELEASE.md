# Release a Fetch TV Driver V2 beta

The beta uses the Apple TV V2 frozen-package procedure. Stage only the exact reviewed package from the delivery manifest and record the validation performed on that build. Keep the SDK 30 driver build number separate from the public SemVer version.

Keep the following sentence in every GitHub release body and NuGet package description. Verify it in the staged RELEASE-NOTES.md and the generated nuspec before publishing.

> An active internet connection is required for playback control, navigation and feedback through the Fetch Mobi cloud service.

Local reachability helps keep the source available in Home during an outage. Local playback may continue.

```powershell
./build/Stage-Beta.ps1 -FrozenPackagePath <path-to-reviewed-pkg>
```

Commit the reviewed source, docs and delivery manifest. Create the `native-v2-v<version>` tag at that commit using the version in `build/ReleaseVersion.props`, then publish a GitHub **pre-release** with the staged assets and the release notes. Include prominent direct tagged README, changelog and help links in the release description, as specified by the [shared packaging guide](https://github.com/oznetmaster/BuildAutomation/blob/main/PublicDriverPackaging/README.md#online-documentation-for-driver-betas). Run the `FetchTVCrestronDriverV2` workflow from the default branch using the beta version and reviewed source commit. The workflow verifies the public assets and uses NuGet Trusted Publishing for `CrestronHomeDriver.Fetch.MightyMini` when **publish** is enabled. It publishes the wrapper downloaded from GitHub.

The driver project pins the public FetchTVClient `1.1.0` package from commit `55a393ee7ab34e249d15077c05d92cf1c835b7c8`. See [client build provenance](eng/README.md) to recreate it locally. Public installation requires only the driver package or NuGet wrapper.

The Build-Package.ps1 command requires the complete DevTools 1.37.0 console. It stages notices to IncludeInPkg and verifies the raw package against the exact original merge list. Preserve notices-stage.json and packaged-notices.json privately with the build. Copy the verified generated notice to THIRD-PARTY-NOTICES.txt for staging the same text in the wrapper. The delivery manifest records noticesSha256, which the wrapper and release checks enforce.
