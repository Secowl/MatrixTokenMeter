# Matrix Token Meter

A Windows tray app that shows remaining Codex usage limits and token counts from local session logs. This is an independent project, unaffiliated with OpenAI.

[Download MatrixTokenMeter.exe](https://github.com/Secowl/MatrixTokenMeter/releases/latest/download/MatrixTokenMeter.exe) · [Release notes and checksums](https://github.com/Secowl/MatrixTokenMeter/releases/latest)

## Get started

1. Save the EXE in a permanent folder on Windows 10 or 11 with .NET Framework 4.8.
2. Run it as a regular user. Click the tray icon to open the meter.
3. If no data appears, use Codex to start a session or select a local sessions folder in the profile panel.

The interface is in Russian. Right-click the tray icon for the menu. Optional startup uses the current user's registry and launches the app with `--silent`.

## Profiles and privacy

By default the meter reads `rollout-*.jsonl` in `CODEX_HOME\sessions` or `%USERPROFILE%\.codex\sessions`. For another account, use a separate Codex home and sign in through Codex. Click **Основной**, choose the other sessions folder, then apply the change. **Использовать основной** returns to the default source.

The meter processes local log lines to extract usage events. It does not need an API key or a copy of your credentials. Never share your session logs or authentication files. Preferences, including the selected folder and release repository, are stored under `HKCU\Software\MatrixTokenMeter`.

Values reflect the most recent events available locally. Missing or stale logs can make the display differ from Codex status. This is not a live account balance or an API billing report.

## Updates

Open the profile panel and click **Релизы ↗**. The official release page for this project is already configured. The button opens your browser. Downloads and installation are manual.

Compare `Get-FileHash .\MatrixTokenMeter.exe -Algorithm SHA256` with the release's `SHA256SUMS.txt`. A checksum verifies the file contents and does not authenticate the publisher. Exit the app, keep a backup and replace the EXE in its original location. Restore the backup to roll back.

## Build and release

Run `.\build.cmd` in Windows PowerShell from the project root. It runs the checks and writes `out\MatrixTokenMeter.exe` and `out\SHA256SUMS.txt`.

For future releases, push a version tag such as `v1.0.1` from a reviewed commit with the release workflow present. GitHub Actions needs permission to write release assets. Fork maintainers should change `RepoDefault` in `Meter.cs` before distributing their own builds.
