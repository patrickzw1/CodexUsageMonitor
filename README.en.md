[简体中文](README.md) | [English](README.en.md)

# Codex Usage Monitor

A native Windows system-tray app that summarizes usage from local Codex records and the official `codex app-server`.

This project is released under the [MIT License](LICENSE). You may use, modify, and redistribute it for free as long as you retain the copyright and license notices.

## Features

Three pages share a sidebar. New installations start in the dark theme. Settings supports light appearance, English and Chinese.

- **Overview** shows the weekly balance in green at 50% or more, red below 20%, and amber in between. The purple bar shows usage and the vertical line marks elapsed time. Hover or focus it for the difference in percentage points. The comparison requires a current, valid quota window. The timeline runs from cycle start to reset. Gray marks elapsed time, green shows estimated usable time and red dashes mark the wait after exhaustion. It also shows average use and the remaining daily budget. Plus shows a five-hour quota when the server supplies a valid window.
- **Official usage** updates each day independently. An invalid entry leaves that day's previous reading intact. A dashed outline marks missing data and a baseline marks a reported zero. Hover or use the arrow keys for exact values. Click or press Space to pin a date. Choose Details for this month's list or the card title for Usage analysis.
- **Requests** opens the most recently active session this month. Expand a turn to see the individual calls, models, input, cache, output, reasoning and estimates. Records without a reliable turn link appear separately. Switch to the flat Requests view for chronological rows. Both views support date, session, model and sort controls.
- **Session sorting** supports newest or oldest first, most tokens, and highest known estimate. Changing the sort metric brings the top session into view and keeps open turns expanded. Each share uses all matching tokens, including unlinked records. An asterisk marks partial estimates. Unpriced sessions follow known zeros. Turns and individual requests stay in time order. In small windows, scroll filters and results separately. With the same filters, automatic refresh restores the pages you loaded in both views, keeps your reading position and expanded turns, and clears titles.
- **This month** starts on the first day of the local calendar month and rolls over on the first refresh of the next month. Choose Last month or All dates to see earlier records. No history is deleted. Totals cover all matching records. The fraction beside cost shows priced rows over all rows. An asterisk marks a partial estimate.
- **Turn output speed** divides all output tokens for one question by the time from submission to completion, including reasoning and tool waits. A 12-second turn that outputs 600 tokens shows `50.0 tok/s`. The session view shows one speed per complete turn. Filtering out some calls hides the speed in the turn summary. In the flat list, timing appears on the final linked row. Missing timing or counts appear as a dash.
- **Usage analysis** shows official daily usage, average and peak above model shares, cache hits and API estimates for the same local dates. Select a day or model to inspect its requests. Model details separate tokens with an unknown breakdown.
- **Official account stats** show lifetime tokens, peak daily tokens, and current and longest streaks across all dates. These figures have their own update time and cache status. A dash means the service did not supply a value. Hover or use keyboard focus for full figures and detailed local estimates.
- Official totals for a selected period sum the daily values returned by `account/usage/read`. Cache hit is the share of input tokens that were cached. Reasoning counts toward output.
- The app checks [OpenAI Standard pricing](https://developers.openai.com/api/docs/pricing) on launch. Built-in rates were verified on December 16, 2026 and include [GPT-6.3 Astra](https://developers.openai.com/api/docs/models/gpt-6.3-astra). Past usage is repriced at current rates. For tiered models, more than 272,000 input tokens including cache triggers long-context pricing for the entire request. Records with an uncertain tier have no estimate. Fast, cache-write and regional surcharges are excluded.
- The complete price cache updates after all supported models return prices. Coverage is the share of local tokens from records with a known model price and enough input, cache and output data to estimate cost. Other records still count toward usage and show a dash for cost.
- Reset history is collapsed by default. Filter the latest 30 observations by month to see granted/used/expired counts, with inferred events and limited coverage labeled.
- Reset-card details including available count, grant time, validity period, nearest expiration time, and locally observed grant/use/expiration events.
- Windows tray notifications 7, 3, and 1 day before expiration. Each expiration threshold is notified at most once per app run.
- Sidebar settings control appearance, language, notifications, update checks and optional startup with Windows. Preferences are stored locally. Startup with Windows is off by default.
- By default, the app anonymously checks this repository's latest stable GitHub Release. After a successful check it does not automatically access the network again for 24 hours; a failed check may retry on a later launch, and a manual check bypasses this interval. It reads only the version and official release-page URL; it never downloads update files or replaces, moves, or deletes the installation directory. When a newer version exists, the title bar can open the official Release page or snooze the reminder, and automatic checks can be disabled in Settings.
- Automatic refresh every 15 minutes. Global backoff of 15 / 30 / 60 / 120 minutes applies only when the app-server process fails or all three account methods fail; a single-method failure falls back to historical data only for the affected partition. Manual refresh has a two-minute cooldown. During cooldown the app shows when you can retry and keeps the latest warning or cache status visible.
- If the server reports available reset cards but omits individual card details, one refresh may retry the detail query up to two times. These remain read-only queries and do not invoke a model or consume Tokens.

> “API-equivalent cost” converts local Tokens using published API prices. It is a reference estimate, not the actual ChatGPT/Codex subscription bill. Reset-card use or expiration events may be inferred from consecutive snapshots; the UI labels inferred events accordingly.

## Data sources and privacy

- Quota, plan, official daily totals, and reset cards: starts a trusted local OpenAI Codex executable and communicates with `codex app-server --stdio` through standard input/output. It does not directly read or copy `auth.json`.
- Model usage, token counts and turn timing come from rollout JSONL under `%USERPROFILE%\.codex\sessions` and `archived_sessions`. Requests use anonymous local session codes by default. Choose **Show chat names** and confirm **Show this time** to see titles beside the codes. Codes distinguish duplicate titles and stay visible when a title is missing.
- Title lookup prefers the trusted Codex desktop installation. Older builds can ignore account filtering. If the server reports a version below `0.167.0-alpha.4.1` or no recognizable version, the monitor stops before listing sessions and prompts you to update Codex. This compatibility threshold was checked with synthetic data in isolation. Signed-in accounts have not been tested.
- The monitor asks the local `thread/list` service for indexed sessions visible to the current account. It checks active and archived sessions separately, starting with recent updates. Only the title field is used. Previews and messages are never used as substitutes. Older history or API-key sessions may still expose titles from other accounts. Match counts and status appear next to the filters. If no sessions are visible, check your Codex sign-in. Titles stay in memory, are never logged or uploaded, and clear when you refresh, hide the window, leave Requests or turn names off.
- Local database and pricing snapshot: `%LOCALAPPDATA%\CodexUsageMonitor`.
- SQLite stores hashed rollout source identifiers and parsing checkpoints (which may include a local session ID), plus quota, reset-card, and daily-usage metadata. It does not store prompts or conversation bodies. This version retains those statistics indefinitely by default and has no automatic retention policy or in-app delete button. To clear them, exit the app first, then delete `usage.db`, `usage.db-wal`, and `usage.db-shm` from that directory.
- Apart from retrieving OpenAI's official pricing pages at startup, the app does not upload local conversation content.
- Update checks access only `https://api.github.com/repos/patrickzw1/CodexUsageMonitor/releases/latest`. Requests contain no GitHub Token and send no Codex usage, account data, prompts, conversation bodies, local paths, or device identifiers. The app caches only the latest stable version and a constrained official Release-page URL for this repository; it never downloads a ZIP, creates update staging directories, or modifies installation files.
- Refresh performs only local file scanning and account/quota reads. It does not create model inference requests or consume model Tokens, although it does generate a small number of authenticated metadata reads through Codex.
- Reset-card reminders use only the `expiresAt` value returned by the server. If the server returns only a count or grant time, the app does not infer an expiration date and temporarily disables the reminder switch.

> `account/read`, `account/rateLimits/read`, and `account/usage/read` are mutable protocol dependencies of the local Codex app-server, not stable public APIs guaranteed by this project. General five-hour/weekly quota, reset cards, summary, and daily usage are evaluated from the fields returned by the server. If a method is unavailable, an array is empty, fields change, or the process cannot start, only the affected partition is marked unavailable or falls back to the last successful value with its timestamp. Local rollout Token and cost refresh continues.

The monitor never runs an arbitrary same-named program from `PATH`. `CODEX_USAGE_MONITOR_CODEX_PATH` accepts only an absolute local path. An invalid override blocks fallback. All candidates must pass OpenAI publisher-signature validation. Default locations are limited to Codex installations and local copies. A single app-server stdout JSON frame is limited to 1 MiB of characters, stderr retains at most 64 KiB, each official model pricing response is limited to 2 MiB, and each rollout line is limited to 1 MiB and persisted in batches.

## Downloads and verification

Regular users can download the versioned Windows portable ZIP and `SHA256SUMS.txt` from the [latest GitHub Release](https://github.com/patrickzw1/CodexUsageMonitor/releases/latest).

The app only shows an update reminder and opens the official Release page. To update manually: close the old app; download the portable ZIP from the official Release page; extract it into a new empty directory; then run `CodexUsageMonitor.exe` from that new directory. Do not extract over the old installation directory.

User data and settings live under `%LOCALAPPDATA%\CodexUsageMonitor`, so nothing needs to be copied from the installation directory. The old program directory and any sibling `.update-backup-*` / `.update-failed-*` directories left by earlier versions are entirely for the user to review and handle. The app never moves or deletes them automatically.

After downloading, compare the SHA-256 values in the download directory (using `0.3.0` as an example):

```powershell
Get-FileHash .\CodexUsageMonitor-0.3.0-win-x64.zip -Algorithm SHA256
Get-Content .\SHA256SUMS.txt
```

The two hashes must match. GitHub's automatically generated **Source code (zip/tar.gz)** archives are source snapshots, not directly runnable software. Regular users should download the portable ZIP generated by this project under Release assets.

## Versioning policy

The project uses semantic versioning. Git tags use `vX.Y.Z`; the version passed to the build script omits the `v` prefix:

- `0.Y.0`: feature releases before 1.0. Increment `Y` for user-visible features, pages, or substantial data capabilities.
- `0.Y.Z`: patch releases within a feature line. Increment `Z` for bug, security, performance, documentation, or packaging fixes only.
- `1.0.0`: the product, data format, and release process are stable for long-term use.
- `X.0.0` (`X >= 2`): incompatible changes to settings, data formats, or core behavior.
- Prereleases use tags such as `v0.3.0-beta.1` and do not replace the stable Release for that version.

## Development and running from source

Requires Windows 10/11 and the .NET SDK 8.0.424 pinned by the repository's `global.json`. Self-contained releases pin the .NET 8.0.30 runtime:

```powershell
dotnet restore src\CodexUsageMonitor\CodexUsageMonitor.csproj -r win-x64 --locked-mode
dotnet build src\CodexUsageMonitor\CodexUsageMonitor.csproj
dotnet run --project src\CodexUsageMonitor\CodexUsageMonitor.csproj -- --show
```

Double-click to open the window. Starting another instance activates the existing window. Click outside it or minimize to hide it in the tray. Left-click the tray icon to reopen it. Right-click for the weekly balance and local reset time, or to refresh, open the data folder or quit. The menu labels cached values. If the reset time has passed when you open it, the balance shows a dash and an expiry notice. Use `--hidden` for background startup, `--page=requests` or `--page=analysis` to open a page directly. The existing `models`, `reset` and `history` page arguments are supported.

Startup with Windows is off by default. When enabled from the sidebar Settings popover, the app writes only its own value named `CodexUsageMonitor` under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`. The value contains the quoted absolute path of the current EXE followed by `--hidden`. It does not use `cmd.exe`, PowerShell, Task Scheduler, or administrator privileges, and it does not read, overwrite, or delete other applications' startup values. Disabling the switch removes only this value. If the app is moved while the switch remains enabled, the next run updates its own value to the current location. If the UI cannot disable it, exit the app and run:

```powershell
reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Run" /v CodexUsageMonitor /f
```

Windows 11 uses system Desktop Acrylic and native rounded corners. Unsupported systems automatically use a matching translucent light or dark fallback.

## Portable release

```powershell
powershell -ExecutionPolicy Bypass -File scripts\build-release.ps1 -Version 0.3.0
```

Formal packaging rejects a dirty working tree. For local validation during development, pass `-Preview` explicitly and use a temporary output directory so an existing `dist` is not overwritten:

```powershell
powershell -ExecutionPolicy Bypass -File scripts\build-release.ps1 `
  -Version 0.3.0 -Preview -OutputRoot "$env:TEMP\CodexUsageMonitor-preview"
```

The target computer does not need Python or a separately installed .NET Runtime. Extract the versioned ZIP and run `CodexUsageMonitor.exe`. Codex must already be installed and signed in on that computer; the app reads that computer's own local history.

The release script strictly performs locked restore → self-contained multi-file publish → optional Authenticode signing → signature verification → documentation/licenses/runtime SBOM → ZIP → SHA-256. The ZIP contains the complete EXE, DLLs, `.deps.json`, `.runtimeconfig.json`, and native runtime files. The script compares every file across publish output, staging, and ZIP and verifies that README, the project's MIT LICENSE, third-party notices, `licenses/`, release metadata, and CycloneDX SBOM all describe the same version. The SBOM covers only the shipped application, runtime dependencies, and embedded font; it excludes test-only dependencies that are not distributed.

If you have a signing certificate, pass absolute `-SignToolPath` and `-CertificateThumbprint` values. Signing happens before compression and final hashing. Without a certificate, the script explicitly reports `NotSigned` and never fabricates a signature.

The current portable build is not commercially code-signed. Windows SmartScreen may show “Unknown publisher” on first launch after copying it to another computer. After verifying the source, select “More info → Run anyway” if appropriate.

## Open source and trusted distribution

You can provide both source code and ready-to-run Releases. A recommended public release sequence is:

1. The repository uses the MIT License, so the source can be used, modified, and redistributed.
2. Build from a version tag with GitHub Actions, then publish the source, portable ZIP, SHA-256 checksum, and release notes together under GitHub Releases.
3. For regular users, prefer a Microsoft Store MSIX. The Store re-signs it and generally reduces SmartScreen friction.
4. For direct GitHub downloads, sign the EXE and installer with a trusted Authenticode/Artifact Signing identity and timestamp them. Keep using the same publisher identity.
5. Avoid UPX compression, obfuscation, or silent self-update, and keep the build scripts public and reproducible.

Code signing proves publisher identity and file integrity, but it cannot guarantee that a new release will never trigger SmartScreen on its first downloads. Unsigned builds are more likely to be blocked.

## Accounting rules

- Official month, 7-day, 30-day and custom totals use the same daily buckets. A new value for a date replaces its cached value. Offline and partial results identify the cached coverage and last successful read.
- Usage analysis reads local events for the same date range separately. The no-cache estimate reprices cached input at the standard input rate with the same total input, output and model mix. Both values are API-equivalent estimates.
- Custom ranges include both endpoints and end no later than the latest snapshot’s local date. Daily averages use returned days. An explicit zero counts as a day, and missing dates stay empty.
- The official daily card offers List / Trend chart icons, opens with the seven-day trend from the sidebar and remembers the selection for this run. The straight line and faint area use real date spacing and break across missing days. Hover, or focus the chart and use Left/Right and Home/End, for exact dates and Tokens. Changed dates require Apply; refreshing or changing language does not apply pending inputs. Switching views does not query data again.
- A local row may represent one reported call, the delta between two cumulative readings or the first available cumulative reading. The latter two carry a source label. Missing cache or output fields appear as a dash.
- Codex sometimes writes the current context size to `last_token_usage`. If the total is positive, input, cached input, output and reasoning are all explicitly zero, and cache writes are absent or zero, only the cumulative baseline advances. This adds no calls, tokens or cost. Older total-only records still count. After upgrading, the app rebuilds readable log indexes and keeps the previous index if rebuilding fails.
- For Today, a separate temporary local sample can appear while today’s official bucket is missing. An official zero or cached value takes precedence. The official value replaces the provisional display when it arrives.
- Local model rankings, Token composition, cache hit rates, and API-equivalent costs are separate log-sample analysis, not a breakdown of the official total. Model shares and price coverage also use local samples as their denominator.
- Cached input is a subset of input Tokens; non-cached input is `input - cached_input`.
- Reasoning Tokens are a subset of output Tokens; visible output is `output - reasoning_output`.
- Local sample Tokens use the rollout's original value. If absent, only `input + output` is used; cache and reasoning are not added again. The temporary Today headline is not persisted or counted as an official total.
- Duplicate cumulative snapshots are removed by session and cumulative counters. A SHA-256 fingerprint is stored for every processed prefix; incremental parsing from a checkpoint is allowed only when the old prefix fingerprint still matches.
- A first run may scan a large history. Later scans use length, last-write time, and file identity to skip unchanged sources quickly rather than rereading the entire history every 15 minutes. Truncation, file replacement, ordinary in-place rewrites, or appends with a mismatched prefix safely rebuild that source's index. A deliberate in-place modification that preserves both length and last-write time is not reread during steady-state polling; it is revalidated after a later metadata change.
- Full rebuilds write to a staging table in batches. Formal events and checkpoints are replaced atomically in a single SQLite transaction only after parsing succeeds completely. Cancellation, I/O failure, or a process crash preserves the previous complete index.
- After an upgrade the app reindexes available files for turn links. Previously indexed usage stays available if a log was moved. Turns are never inferred from time proximity. Turn timing requires correlated counts from the same session and turn. First token is the first model token and can be reasoning. The range speed divides total measured output by the combined duration of measured turns.
