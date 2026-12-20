# Matrix Token Meter

A Windows tray app that shows remaining Codex usage limits and token counts from local session logs. This is an independent project, unaffiliated with OpenAI.

[Download MatrixTokenMeter.exe](https://github.com/Secowl/MatrixTokenMeter/releases/latest/download/MatrixTokenMeter.exe) · [Release notes and checksums](https://github.com/Secowl/MatrixTokenMeter/releases/latest)

## Get started

1. Save the EXE in a permanent folder on Windows 10 or 11 with .NET Framework 4.8.
2. Run it as a regular user. Click the tray icon to open the meter.
3. If no data appears, use Codex to start a session or select a local sessions folder in the profile panel.

The interface is in Ukrainian. Right-click the tray icon for the menu. Optional startup uses the current user's registry and launches the app with `--silent`.

## Profiles and privacy

By default the meter reads `rollout-*.jsonl` in `CODEX_HOME\sessions` or `%USERPROFILE%\.codex\sessions`. For another account, use a separate Codex home and sign in through Codex. Click **Основний**, choose the other sessions folder, then apply the change. **Використовувати основний** returns to the default source.

The meter processes local log lines to extract usage events. It does not need an API key or a copy of your credentials. Never share your session logs or authentication files. Preferences, including the selected folder and release repository, are stored under `HKCU\Software\MatrixTokenMeter`.

Values reflect the most recent events available locally. Missing or stale logs can make the display differ from Codex status. This is not a live account balance or an API billing report.

## Updates

Click **Оновити застосунок** on the main screen to check for a newer stable release and install it. The meter restarts automatically and keeps your profile and startup preferences. Click **Скасувати** to cancel during download. **Дані** only refreshes usage.

Version 1.0.0 users need to download the latest EXE once. Keep the EXE in a writable folder and run it without elevation. No scheduled requests are made. The updater contacts GitHub on demand and only installs releases from Secowl/MatrixTokenMeter. The editable link in the profile panel is for browsing only.

The updater verifies the GitHub asset digest, SHA256SUMS.txt, assembly name and version. This protects against corruption but assumes you trust the repository and GitHub. The EXE is unsigned. The previous EXE stays beside the app with a unique .bak suffix. If startup fails, the app attempts to restore it. For manual rollback, exit the app and rename the desired backup to the original filename after moving the newer file aside.

## Build and release

Run `.\build.cmd` in Windows PowerShell. This runs tests and writes `out\MatrixTokenMeter.exe` and `out\SHA256SUMS.txt`. To publish, increase AssemblyVersion in Updater.cs (use a zero fourth component) and commit the changes to main. The release workflow skips existing versions.