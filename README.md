# Matrix Token Meter

A Windows tray app with optional ChatGPT sign-in for Codex usage limits and a local view for session token counts. This is an independent project, unaffiliated with OpenAI.

[Download MatrixTokenMeter.exe](https://github.com/Secowl/MatrixTokenMeter/releases/latest/download/MatrixTokenMeter.exe) · [Release notes and checksums](https://github.com/Secowl/MatrixTokenMeter/releases/latest)

## New Year edition (2.1.0)

The popup has pale pink snowdrifts and gently falling violet flakes. Snow pauses when the popup hides. Windows animation preferences and high contrast are respected when the popup opens.

## Get started

1. Save the EXE in a permanent folder on Windows 10 or 11 with .NET Framework 4.8.
2. Run it as a regular user. Click the tray icon to open the meter.
3. Click **Увійти через ChatGPT** for live limits or select a Codex sessions folder for local statistics.

The interface is in Ukrainian. Right-click the tray icon for the menu. Optional startup uses the current user's registry and launches the app with `--silent`.

## Sign in with ChatGPT

Click **Увійти через ChatGPT** at the top of the main window. Complete the official Codex login in your browser and return to the meter. The browser still uses a temporary loopback callback. The meter requests the hosted ChatGPT success page to avoid showing an ID token in the final URL. Codex may use a local success page when organization setup is required. Never share sign-in URLs. You do not need to start a coding session. The button changes to **Від’єднатися** once connected. Click **Ліміти** for a manual refresh. The meter refreshes every five minutes while connected.

The online view shows the limits returned by Codex, including the reset times when available. Only plans with shared usage reflect a shared ChatGPT allowance. This does not expose individual ChatGPT conversations or an exact count of messages remaining. Click **Статистика Codex** to view token counts, cache, context and limits for the selected local profile without disconnecting. Its logs may belong to another account. **Ліміти ChatGPT** returns to the connected account. The tray reflects the active view. Online limits continue refreshing in the background.

Sign-in requires Windows x64 and an internet connection. The meter reuses a matching OpenAI Codex binary if available. Otherwise it downloads the [official Windows x64 archive](https://github.com/openai/codex/releases/tag/rust-v0.173.0) on first sign-in (195 MiB download, allow 600 MiB of free space). It checks pinned SHA-256 hashes before use. The helper runs with a separate profile in `%LOCALAPPDATA%\MatrixTokenMeter\account`. Login credentials stay in the helper process for this session. Disconnect or exit to end it. Minimizing to the tray keeps it running. Sign in again after restart.

## Local profiles and privacy

By default the meter reads `rollout-*.jsonl` in `CODEX_HOME\sessions` or `%USERPROFILE%\.codex\sessions`. For another account, use a separate Codex home and sign in through Codex. Click **Основний**, choose the other sessions folder, then apply the change. **Використовувати основний** returns to the default source.

The meter processes local log lines to extract usage events. It does not need an API key or a copy of your credentials. Never share your session logs or authentication files. Preferences, including the selected folder and release repository, are stored under `HKCU\Software\MatrixTokenMeter`.

Local values reflect the most recent events available on this PC. Missing or stale logs can make the display differ from Codex status. This is not a live account balance or an API billing report.

## Updates

Click **Оновити застосунок** on the main screen to check for a newer stable release and install it. The meter restarts automatically and keeps your profile and startup preferences. Click **Скасувати** to cancel during download. **Дані** only refreshes usage.

Version 1.0.0 users need to download the latest EXE once. Keep the EXE in a writable folder and run it without elevation. Update checks are manual. The updater contacts GitHub on demand and only installs releases from Secowl/MatrixTokenMeter. The editable link in the profile panel is for browsing only.

The updater verifies the GitHub asset digest, SHA256SUMS.txt, assembly name and version. This protects against corruption but assumes you trust the repository and GitHub. The EXE is unsigned. The previous EXE stays beside the app with a unique .bak suffix. If startup fails, the app attempts to restore it. For manual rollback, exit the app and rename the desired backup to the original filename after moving the newer file aside.

## Build and release

Run `.\build.cmd` in Windows PowerShell. This runs tests and writes `out\MatrixTokenMeter.exe` and `out\SHA256SUMS.txt`. To publish, increase AssemblyVersion in Updater.cs (use a zero fourth component) and commit the changes to main. The release workflow skips existing versions.

Tray artwork uses the OpenAI mark from Simple Icons v13.0.0. OpenAI and ChatGPT are trademarks of OpenAI. This app is independent.
