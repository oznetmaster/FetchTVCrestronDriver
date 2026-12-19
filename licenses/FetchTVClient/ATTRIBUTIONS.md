# Attributions

Copyright © 2026 Neil Colvin. FetchTVClient is licensed under the [MIT License](LICENSE).

## Protocol and compatibility references

FetchTVClient is an independent C# implementation. The following public material informed the protocol and compatibility research. The release includes only this project's C# implementation and its declared .NET dependencies.

| Reference | Use |
| --- | --- |
| [jinxo13/pyfetchtv](https://github.com/jinxo13/pyfetchtv) | Fetch Mobi protocol behavior and remote control messages. |
| [dgaust/uc-fetchtv development notes](https://github.com/dgaust/uc-fetchtv/blob/main/docs/development.md) | Mobi endpoints, session behavior, messages, and feedback cross-checks. |
| [jinxo13/FetchTV-Helpers](https://github.com/jinxo13/FetchTV-Helpers) | Local UPnP/DLNA service and recording directory behavior. |
| [furey/fetchtv](https://github.com/furey/fetchtv) | Local media directory and Fetch receiver interoperability reference. |
| [Fetch TV App Guide](https://www.fetchtv.com.au/pdf/Fetch-TV-App-Guide.pdf#page=9) | Official app pairing and control workflow. |

## Dependencies

- [System.Text.Json 10.0.16](https://www.nuget.org/packages/System.Text.Json/10.0.16) and its framework support packages, copyright .NET Foundation and Contributors, MIT. See the [Microsoft license](licenses/Microsoft-Runtime-LICENSE.txt) and [package notices](licenses/Microsoft-System.Text.Json-10.0.16-NOTICES.txt).
- [System.Security.Cryptography.ProtectedData 10.0.9](https://www.nuget.org/packages/System.Security.Cryptography.ProtectedData/10.0.9), copyright .NET Foundation and Contributors, MIT. The Windows console uses this package for DPAPI. See the [Microsoft license](licenses/Microsoft-Runtime-LICENSE.txt) and [package notices](licenses/Microsoft-ProtectedData-10.0.9-NOTICES.txt).

Fetch, Fetch TV, Mighty, and Mini identify the equipment and services this client supports. This project is unofficial and is independently maintained.
