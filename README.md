# KeyTrace for Windows · 键迹

[简体中文](README.zh-CN.md) · [Download Windows x64](https://github.com/qhqj/KeyTraceWin/releases/latest) · [**macOS version**](https://github.com/qhqj/KeyTrace) · [Privacy](PRIVACY.md) · [Testing](docs/TESTING.md)

KeyTrace is an offline Windows tray app for exploring keyboard and mouse usage. See the keys you use most, follow activity by hour, or compare two periods. The Windows port uses C#, WPF, Windows Raw Input and local SQLite. It shares keyboard layouts and the hourly statistics format with [the original macOS app](https://github.com/qhqj/KeyTrace).

![KeyTrace in English, dark theme, AKKO Air 01 layout and generated totals](docs/images/overview-en.png)

## Try it

1. Get `KeyTrace-1.0.0-win-x64.zip` and `SHA256SUMS` from [Releases](https://github.com/qhqj/KeyTraceWin/releases). Extract the ZIP to a local folder and open **KeyTrace.exe**. The x64 build includes .NET. No installer or administrator access is required. This build is unsigned. Keep Windows security protections enabled.
2. Counting is **off** on first launch. Select **查看示例** to explore synthetic statistics. Choose **设置 → 语言 → English** to change the language. Demo statistics never enter your database.
3. To start personal statistics, leave the demo, choose **Enable**, read the privacy explanation and confirm. After consent, closing the window leaves the tray available. Left-click the tray icon for today's summary. Right-click to pause, resume, open settings or quit.
4. **Pause before typing sensitive information.** Windows password fields can contribute to counts. The database and exports are unencrypted.

To check the download in PowerShell, compare the returned SHA-256 with the entry in `SHA256SUMS`.

```powershell
Get-FileHash .\KeyTrace-1.0.0-win-x64.zip -Algorithm SHA256
```

## Match your own keyboard

In **Devices**, select the closest of 12 layouts. The default is ANSI 104. Available presets include AKKO Air 01, TKL, 60%, 65%, 75%, 96%, ANSI 108, Apple Magic Keyboard, MacBook, ISO and JIS.

* Open **Check physical keys**. Press a key to see the position recognized by Windows. To correct it, click the intended cap, then press the physical key. Existing assignments swap. Save a new copy when finished. This focused check suspends ordinary counting.
* Click a cap in **Devices** to change its name, code, size, position and estimated finger. JSON import and export support custom layouts. These settings only change the visualization.
* Enable optional model grouping to bind layouts to identifiable devices. Vendor and product IDs may be shared across devices. A receiver cannot reliably identify the board's physical geometry. Firmware-only keys may send no signal.

![Keyboard layouts and the physical key check entry point](docs/images/devices.png)

## Explore

| Page | Features |
| --- | --- |
| Overview | Live session, date ranges, keyboard heatmap, count and percentage labels, key history and 3× PNG export. |
| Keyboard | Frequent, infrequent and unused keys, hold times, typing runs, finger estimates, active and peak KPM. |
| Mouse | Five buttons, estimated double clicks and drags, wheel totals and optional DPI calibration. |
| Shortcuts | Opt in to exact listed combinations with Ctrl, Alt or Win. |
| Trends | Previous interval, daily keys and clicks, weekdays, hours and a clickable annual calendar. |
| Devices | Optional grouping, custom layouts and a focused keyboard check. |
| Year in review | Annual highlights, streaks, top keys, hands, heatmap, PNG and single-page PDF. |
| Settings | Theme, language, palettes, repeat handling, idle threshold, optional sign-in launch, saving, retention, backup and deletion. |

![A 30-day comparison and the annual calendar](docs/images/trends.png)

## Data

The app keeps civil-hour totals under `%LOCALAPPDATA%\KeyTrace`. No account, telemetry, network calls, typed text, clipboard, application titles or input stream. Sparse counts can reveal habits. See [privacy and removal](PRIVACY.md).

JSON backup covers every device and date. Restore validates first, pauses counting and replaces statistics transactionally. Export layouts separately. CSV has one metric per row. The `all` group already includes device totals. Windows relative motion uses `rawDistance`, separate from the macOS `distance` in points. The Windows build can read the macOS v1 schema. An older Mac build may drop the extra Windows distance field. Cross-platform tests used generated fixtures.

## Build

Use Windows x64, .NET 10 SDK and PowerShell 7.2 or later. NuGet supplies the SQLite dependencies and runtime packs at build time.

```powershell
dotnet build KeyTraceWin.slnx -c Release
dotnet run --project KeyTrace.Win -c Release
dotnet run --project KeyTrace.Tests -c Release
pwsh -File scripts/package.ps1
```

The packaging script runs the checks, publishes a self-contained x64 executable, verifies the ZIP entries and writes `dist/SHA256SUMS`. See [testing and limitations](docs/TESTING.md).

## License

[MIT](LICENSE). Original presets and icon by KeyTrace contributors. See [acknowledgements](NOTICE.md).
