# Acknowledgements

KeyTrace for Windows is a Windows port of [qhqj/KeyTrace](https://github.com/qhqj/KeyTrace/tree/bedb46d6cd06ab8e25a30cf757ef08033e9e13ae), distributed under the same [MIT license](LICENSE).

* The twelve JSON presets in `KeyTrace.Core/Layouts` come from the original project's `Resources/Layouts`.
* The Windows ICO and PNG in `KeyTrace.Win/Assets` use the original PNG frames from `Resources/KeyTrace.icns`.
* The counters, local-hour format, archive validation, layout projection and heat scale adapt the original Swift implementation. The Windows input adapter and WPF interface are implemented in C#.

Product names identify keyboard layouts. No vendor photographs or fonts are bundled.

## Runtime components

The Windows x64 distribution includes the .NET and Windows Desktop runtimes, Microsoft.Data.Sqlite (© Microsoft Corporation, MIT), SQLitePCLRaw (Copyright 2014–2024 SourceGear, LLC, Apache-2.0) and the SQLite engine (public domain). See the accompanying .NET licenses, third-party notices and Apache-2.0 text in the release ZIP. The source tree also provides [the Apache license](licenses/Apache-2.0.txt).
