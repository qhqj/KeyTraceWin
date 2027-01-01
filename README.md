# KeyTrace for Windows · 键迹

[简体中文](README.zh-CN.md) · [Download Windows x64](https://github.com/qhqj/KeyTraceWin/releases/latest) · [**macOS version**](https://github.com/qhqj/KeyTrace) · [Privacy](PRIVACY.md) · [Testing](docs/TESTING.md)

KeyTrace counts keyboard and mouse activity locally from the Windows tray. See the keys you use most, follow activity by hour, or compare two periods. The Windows port uses C#, WPF, Windows Raw Input and local SQLite. It shares keyboard layouts and the hourly statistics format with [the original macOS app](https://github.com/qhqj/KeyTrace).

![KeyTrace in English, dark theme, AKKO Air 01 layout and generated totals](docs/images/overview-en.png)

## Quick start

1. [Download the Windows x64 ZIP](https://github.com/qhqj/KeyTraceWin/releases/download/v1.2.1/KeyTrace-1.2.1-win-x64.zip), extract it to a permanent folder and open **KeyTrace.exe**. The package includes .NET. No installer or administrator access is required. This build is unsigned. Keep Windows security protections enabled.
2. Counting is **off** on first launch. Choose **设置 → 语言 → English** to change the language. Read the overview notice and choose **Agree and start** to enable keyboard and mouse counts, match the keyboard and launch in the tray at sign-in. You can turn off the preselected sign-in option first. **Try demo** uses synthetic data isolated from personal history.
3. **Upgrading from v1.0 or v1.1?** Quit the old tray icon first. Open the new executable. Your statistics, layouts, preferences and pause state carry over. If sign-in launch points to the old folder, accept the prompt to switch the existing shortcut. No uninstall or repeat setup is needed.
4. Closing an authorized window leaves the tray available. Left-click for today's summary, positioned using the taskbar edge and the clicked display's scale. Right-click to pause, resume or quit. A paused session stays paused at sign-in. Use **Settings → General → Open at sign-in** to disable the shortcut or recreate it after moving the app.

**Pause before typing sensitive information.** Windows password fields can contribute to counts. The database and exports are unencrypted.

[First launch](docs/images/quick-start.png) · [Upgrade](docs/images/upgrade.png) · [Tray panel](docs/images/tray.png)

To check the download in PowerShell, compare the returned SHA-256 with the entry in `SHA256SUMS` on the [release page](https://github.com/qhqj/KeyTraceWin/releases/tag/v1.2.1).

```powershell
Get-FileHash .\KeyTrace-1.2.1-win-x64.zip -Algorithm SHA256
```

## Background memory

Since v1.2.1, the tray process counts activity and saves the totals. Opening the dashboard or the tray panel starts a second KeyTrace.exe for the interface. It begins shutting down about 350 ms after the last window closes. Reopening the dashboard restores the selected page and date range for the current run.

For hours first created in this session, the resident keeps just the identifiers after saving. For hours with earlier history, it also keeps the current session's contribution. See the [memory measurements and limitations](docs/TESTING.md).

## Future updates

Starting with v1.2.0, choose **Settings → Software update → Check for updates**. When a newer stable version is available, review its version and size, then choose **Update and restart**. You can cancel during download. KeyTrace verifies the package, saves pending counts, exits, replaces the program in its existing folder and restarts. If the new program fails its self-check, the updater attempts to restore the previous copy.

Keep the published x64 single-file build named `KeyTrace.exe` in a writable local folder. Checks are manual. The updater contacts this project's GitHub Releases and asset hosting only on request. The ZIP and SHA-256 are distributed through the same release. The executable is unsigned.

## Match your own keyboard

Check **Devices → Match keyboard layout automatically**. KeyTrace uses the reported keyboard product name and key count at startup and on device changes while counting. Ambiguous or missing information falls back to your selected layout. Selecting a default layout manually switches off matching. You can turn it on again and choose **Rescan**. Twelve presets include ANSI 104, AKKO Air 01, TKL, 60%, 65%, 75%, 96%, ANSI 108, Apple Magic Keyboard, MacBook, ISO and JIS.

* Open **Check physical keys**. Press a key to see the position recognized by Windows. To correct it, click the intended cap, then press the physical key. Existing assignments swap. Save a new copy when finished. This focused check suspends ordinary counting.
* Click a cap in **Devices** to change its name, code, size, position and estimated finger. JSON import and export support custom layouts. These settings only change the visualization.
* Enable optional model grouping to bind layouts to identifiable devices. Vendor and product IDs may be shared across devices. A receiver cannot reliably identify the board's physical geometry. Firmware-only keys may send no signal.

![Keyboard layouts and the physical key check entry point](docs/images/devices.png)

## Optional mouse calibration

**Cursor travel in pixels works immediately.** The Mouse page estimates distance between consecutive samples of the physical screen pointer. Only hourly totals are retained. Old hours have no pixel data. Ranges spanning the upgrade show only observed pixel totals.

* **Pixels (px)** count on-screen travel. Fast turns between samples may be missed. Cursor warps may add jumps.
* **Raw motion (ct)** measures relative input from the device. Screen edges, pointer acceleration and games that lock the cursor can separate these totals.
* **On-desk distance (m)** is optional. In **Mouse → Set DPI**, enter the current DPI from your mouse software or measure a straight 10 cm stroke with a ruler. All mice share this setting. Adjust it after switching DPI or enter zero to turn off conversion.

![Automatic cursor travel with synthetic statistics](docs/images/mouse.png)

## Explore

| Page | Features |
| --- | --- |
| Overview | Live session, date ranges, keyboard heatmap, count and percentage labels, key history and 3× PNG export. |
| Keyboard | Frequent, infrequent and unused keys, hold times, typing runs, finger estimates, active and peak KPM. |
| Mouse | Five buttons, estimated double clicks and drags, wheel totals, cursor travel, raw motion and optional DPI calibration. |
| Shortcuts | Opt in to exact listed combinations with Ctrl, Alt or Win. |
| Trends | Previous interval, daily keys and clicks, weekdays, hours and a clickable annual calendar. |
| Devices | Optional grouping, custom layouts and a focused keyboard check. |
| Year in review | Annual highlights, streaks, top keys, hands, heatmap, PNG and single-page PDF. |
| Settings | Theme, language, palettes, repeat handling, idle threshold, optional sign-in launch, saving, retention, backup and deletion. |

![A 30-day comparison and the annual calendar](docs/images/trends.png)

## Data

The app keeps civil-hour totals under `%LOCALAPPDATA%\KeyTrace`. Counting works offline. No account, telemetry, typed text, clipboard, application titles or input stream. Only a manual update contacts GitHub. Sparse counts can reveal habits. See [privacy and removal](PRIVACY.md).

JSON backup covers every device and date. Restore validates first, pauses counting and replaces statistics transactionally. Export layouts separately. CSV has one metric per row. The `all` group already includes device totals. Windows relative motion uses `rawDistance` and cursor travel uses the optional `screenPixels` field (`distance_px` in CSV). The macOS `distance` field holds points. The Windows build can read the macOS v1 schema. An older Mac build may drop the extra Windows distance field. Cross-platform tests used generated fixtures.

## Build

Use Windows x64, .NET 10 SDK and PowerShell 7.2 or later. NuGet supplies the SQLite dependencies and runtime packs at build time.

```powershell
dotnet build KeyTraceWin.slnx -c Release
dotnet run --project KeyTrace.Win -c Release
dotnet run --project KeyTrace.Tests -c Release
pwsh -File scripts/test-memory.ps1
pwsh -File scripts/package.ps1
```

The packaging script runs the checks, publishes a self-contained x64 executable, verifies the ZIP entries and writes `dist/SHA256SUMS`. See [testing and limitations](docs/TESTING.md).

## License

[MIT](LICENSE). Original presets and icon by KeyTrace contributors. See [acknowledgements](NOTICE.md).
