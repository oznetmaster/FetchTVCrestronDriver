# Release a Fetch TV Driver V2 beta

The beta uses the Apple TV V2 frozen-package procedure. Stage only the exact lab-reviewed package from the delivery manifest. Keep the SDK 30 driver build number separate from the public SemVer version.

```powershell
./build/Stage-Beta.ps1 -FrozenPackagePath <path-to-reviewed-pkg>
```

Commit the reviewed source, docs and delivery manifest. Create the `native-v2-v<version>` tag at that commit using the version in `build/ReleaseVersion.props`, then publish a GitHub **pre-release** with the staged assets and the release notes. Run the `FetchTVCrestronDriverV2` workflow from the default branch using the beta version and reviewed source commit. The workflow verifies the public assets and uses NuGet Trusted Publishing for `CrestronHomeDriver.Fetch.MightyMini` when **publish** is enabled. It publishes the wrapper downloaded from GitHub.

The embedded client is built from FetchTVClient commit `47532d15b270e50981bae0969f06a6250b308faf` with the patch under `eng`. The driver project pins that private build as `1.0.2-beta.3`. See [client build provenance](eng/README.md) to recreate it locally. Public installation requires only the driver package or NuGet wrapper.
