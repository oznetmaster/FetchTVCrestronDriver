# Embedded client build

FetchTVClient is an independent MIT-licensed project. The released driver embeds its .NET Framework 4.7.2 assembly.

For development builds, use a clean checkout of [FetchTVClient at 47532d1](https://github.com/oznetmaster/FetchTVClient/tree/47532d15b270e50981bae0969f06a6250b308faf), apply `FetchTVClient-PauseRetry.patch`, and build the internal package into a local feed.

```powershell
git apply /path/to/FetchTVClient-PauseRetry.patch
dotnet pack src/FetchTVClient/FetchTVClient.csproj -c Release -p:Version=1.0.2-beta.3 -o /path/to/local-feed
```

Restore the Fetch driver solution with that local feed and NuGet.org. The prerelease workflow verifies and publishes the frozen driver payload. The client build itself is a development input and is independent of the driver release.
