# Windows x64 release validation

This is a repeatable release checklist for v0.5.0. It is not a record of a completed release. Keep test transcripts, personal paths, download URLs, and browser profiles outside Git.

## Build and inspect

Run on Windows x64 with .NET 10 SDK, Node.js, and Inno Setup 6 available:

```powershell
dotnet restore WhereFrom.sln
dotnet test WhereFrom.sln -c Release -p:Platform=x64
node --test extension/test/*.test.js
./scripts/publish.ps1
./scripts/build-installer.ps1
```

The outputs are `artifacts/WhereFrom-0.5.0-win-x64.zip`, `artifacts/WhereFrom-0.5.0-win-x64-Setup.exe`, and `artifacts/SHA256SUMS.txt`. Compare both SHA-256 values with `Get-FileHash`. Inspect the ZIP before release: it should contain the CLI, GUI, Native Host, browser extension, license and notices, two READMEs, browser setup guide, and portable Host registration scripts. It must not contain build directories, test results, local SQLite databases, internal milestone journals, credentials, or personal files.

Run the packaged CLI smoke test and the isolated installer tests:

```powershell
Expand-Archive -LiteralPath artifacts/WhereFrom-0.5.0-win-x64.zip -DestinationPath artifacts/verify
./scripts/smoke-test.ps1 -Executable ./artifacts/verify/WhereFrom-win-x64/CLI/wherefrom.exe
./scripts/smoke-test-gui.ps1 -Executable './artifacts/verify/WhereFrom-win-x64/WhereFrom Desktop.exe'
./scripts/test-installer.ps1 -Compiler "C:\Program Files (x86)\Inno Setup 6\ISCC.exe"
./scripts/test-upgrade-installer.ps1 -Compiler "C:\Program Files (x86)\Inno Setup 6\ISCC.exe"
```

The installer tests use their own registry namespace and shortcut locations. They do not replace the normal installation or delete the user's provenance database.

## Optional local branding

To build with the approved Windows icon, place a local copy at `artifacts/branding/WhereFrom.ico` before running both packaging commands above. This ignored input is embedded in the desktop app and in Setup; it is not copied as a standalone file into the ZIP. A checkout without the local file builds with the default icons. Do not add the ICO or source artwork to Git.

## Clean-machine acceptance

On a fresh profile, verify the installer selects English in the language chooser and runs through the translated wizard in Simplified Chinese when selected. The desktop app should still open in English after a Chinese install. Switch to Simplified Chinese in Settings, verify the lookup result and download-history labels, close and reopen the app to confirm the preference persists, then switch back to English. Command-line output is unchanged.

For batch acceptance, test without the browser extension on NTFS with 20 mixed files (four each with an HTTP source URL, a referrer and no source URL, a ZoneId only, no source data, and an unreadable Zone.Identifier). Select multiple files and try dragging a mixed selection. Confirm one row per file, all five distinct results, referrer domains only on referrer rows, and detail/back navigation. Dropping a folder must not scan its contents. The routed-drop smoke program in `tests/WhereFrom.App.Smoke` can be built and run from a clean Windows profile; it checks the same five states and the detail/back flow without automating the OS file picker.

Before loading any browser extension, verify the installed desktop app separately:
- In the interactive installer, leave the desktop shortcut unchecked and verify none is created. On a fresh install with the option checked, verify the desktop shortcut, the Start menu entry and the top-level `WhereFrom Desktop.exe` open the GUI. Verify the final page can launch WhereFrom and a silent install does not launch it. Check that uninstall removes the shortcuts created by setup.
- Open WhereFrom on a fresh account. It opens on 查文件, with no 下载记录 tab and no setup prompt. Browser setup instructions are available under 设置.
- Use Explorer's context menu and drag-and-drop on a local file with a source URL, a file with only a ZoneId, and an ordinary file with no metadata. Verify that the results distinguish the three cases. Open a missing or inaccessible test file to verify the separate error state.
- After capturing the first new download in the browser checks below, return to the desktop window or check for records in Settings. Verify that the history tab appears and remains available after reopening the app without the extension.

Use a clean Windows x64 account or Windows Sandbox without a .NET SDK. Verify the portable ZIP and installer separately. For the portable ZIP, follow `BROWSER-SETUP.txt` to register the Native Host. For the installer, confirm the CLI is available from a new terminal, the GUI launches, and the Explorer menu opens the selected file. Confirm the extension can connect to the Host in Edge and Chrome after loading it in Developer mode.

For each browser, download a new small file, query it through CLI and GUI, and check that Windows and browser evidence remain separate. Copy the file to another path and check that the browser record is labeled a possible association. Check an unknown local file, a Zone-only file, a failed or canceled download, and an incognito download. Restart the browser and repeat one completed download. `open` must navigate only after the user explicitly requests it.

Uninstall the app. Confirm its PATH and Native Host registrations and Explorer menu are removed while `%LOCALAPPDATA%\WhereFrom\wherefrom.db` remains. Browser extensions loaded in Developer mode must be removed manually from each browser. Validate in-place upgrades from the published v0.1.1 CLI installer and from a prior GUI build that placed the CLI in the installation root. The directory and download data must not change. An installer-owned root PATH entry moves to CLI; unrelated or user-owned entries and PATH type remain intact. Start and Explorer actions open the top-level GUI, and existing shortcuts to the nested GUI executable still work.

Record pass/fail results outside the source tree and redact private URLs, tokens, filenames, and Windows account paths before sharing them. Do not mark a platform or browser as validated without a real run. The v0.5.0 package is unsigned; record any SmartScreen or application-control block rather than changing system policy during verification.
