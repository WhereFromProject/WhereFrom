# Windows x64 release validation

This is a repeatable release checklist for v0.6.0. It is not a record of a completed release. Keep test transcripts, personal paths, download URLs, and browser profiles outside Git.

## Build and inspect

Run on Windows x64 with .NET 10 SDK and Inno Setup 6 available:

```powershell
dotnet restore WhereFrom.sln
dotnet test WhereFrom.sln -c Release -p:Platform=x64
./scripts/publish.ps1
./scripts/build-installer.ps1
```

The outputs are `artifacts/WhereFrom-0.6.0-win-x64.zip`, `artifacts/WhereFrom-0.6.0-win-x64-Setup.exe`, and `artifacts/SHA256SUMS.txt`. Compare both SHA-256 values with `Get-FileHash`. Inspect the ZIP before release: it should contain the CLI, GUI, license and notices, and both READMEs. It must not contain an extension, Native Host, registration scripts, build directories, test results, local SQLite databases, internal milestone journals, credentials, or personal files.

Run the packaged CLI smoke test and the isolated installer tests:

```powershell
Expand-Archive -LiteralPath artifacts/WhereFrom-0.6.0-win-x64.zip -DestinationPath artifacts/verify
./scripts/smoke-test.ps1 -Executable ./artifacts/verify/WhereFrom-win-x64/CLI/wherefrom.exe
./scripts/smoke-test-gui.ps1 -Executable './artifacts/verify/WhereFrom-win-x64/WhereFrom Desktop.exe'
./scripts/test-installer.ps1 -Compiler "C:\Program Files (x86)\Inno Setup 6\ISCC.exe"
./scripts/test-upgrade-installer.ps1 -Compiler "C:\Program Files (x86)\Inno Setup 6\ISCC.exe"
```

The installer tests use their own registry namespace and shortcut locations. They do not replace the normal installation or delete the user's provenance database.

## Optional local branding

To build with the approved Windows icon, place a local copy at `artifacts/branding/WhereFrom.ico` before running both packaging commands above. This ignored input is embedded in the desktop app and in Setup; it is not copied as a standalone file into the ZIP. A checkout without the local file builds with the default icons. Do not add the ICO or source artwork to Git.

## Clean-machine acceptance without the extension

Use a clean Windows x64 account or Windows Sandbox without a .NET SDK. Verify the portable ZIP and the installer separately, without any browser extension. For the installer, confirm the CLI is available from a new terminal, the GUI launches, and the Explorer menu opens the selected file.

On a fresh profile, verify the installer selects English in the language chooser and runs through the translated wizard in Simplified Chinese when selected. The desktop app should still open in English after a Chinese install. Switch to Simplified Chinese in Settings, verify the lookup result and saved-source labels, close and reopen the app to confirm the preference persists, then switch back to English. Command-line output is unchanged.

For batch acceptance, test without the browser extension on NTFS with 20 mixed files (four each with an HTTP source URL, a referrer and no source URL, a ZoneId only, no source data, and an unreadable Zone.Identifier). Select multiple files and try dragging a mixed selection. Confirm one row per file, all five distinct results, referrer domains only on referrer rows, and detail/back navigation. Dropping a folder must not scan its contents. The routed-drop smoke program in `tests/WhereFrom.App.Smoke` can be built and run from a clean Windows profile; it checks the same five states and the detail/back flow without automating the OS file picker.

Verify the installed desktop app:
- In the interactive installer, leave the desktop shortcut unchecked and verify none is created. On a fresh install with the option checked, verify the desktop shortcut, the Start menu entry and the top-level `WhereFrom Desktop.exe` open the GUI. Verify the final page can launch WhereFrom and a silent install does not launch it. Check that uninstall removes the shortcuts created by setup.
- Open WhereFrom on a fresh account. It opens on 查文件, with no 下载记录 tab and no setup prompt. Settings contains no extension setup entry.
- Use Explorer's context menu and drag-and-drop on a local file with a source URL, a file with only a ZoneId, and an ordinary file with no metadata. Verify that the results distinguish the three cases. Open a missing or inaccessible test file to verify the separate error state.

## Interface motion

Check tab switches, batch results, single-file detail, drag feedback, and primary buttons. Effects should settle quickly without delaying interaction, moving layout or changing keyboard focus. In an isolated account or sandbox, repeat with Windows animation effects disabled and confirm that results and feedback are immediate. The routed smoke test can check tab and result motion with `WF_SMOKE_MOTION=on` or `off`; set the Windows preference to match before launching it.
## Save source and recover it later

- Open a synthetic file with test Windows source and referrer URLs. Verify no data is stored before choosing **Save source**. Restart WhereFrom, move or copy the fixture to a different folder under a new name, and remove only the fixture’s Windows provenance stream. Verify both links appear separately under **Saved sources**, without query strings, fragments, or credentials, and not as fresh Windows evidence.
- Open a file with the same name and size but different content; it must not match. Save distinct URL pairs from two fixtures with identical content and verify both are kept. A file without usable URLs must not create a record.
- Verify batch queries retain their five states, start with no boxes selected, only allow rows with URL evidence, and report new, duplicate, changed and failed saves separately. In Saved sources, check search by file name/domain and record-only removal after confirmation. Verify there is no browser lookup. No extension, browser profile, or network is needed to save or find a source.

## In-app Updates

Check only on user request, against the official GitHub repository. Verify older, same, and prerelease versions cannot install over the current build, and missing files or hash mismatches cannot launch Setup. Test the portable fallback separately. Launch a valid installer only after the application asks for confirmation; cancellation must not close WhereFrom. Use a controlled fixture for the newer-version path if no newer stable build has been published.

## Uninstall and upgrade

Uninstall the app. Confirm its PATH registration and Explorer menu are removed while both the legacy `%LOCALAPPDATA%\WhereFrom\wherefrom.db` and any `saved-sources.db` remain. v0.6 must not register a new Native Host or touch browser profiles. A browser extension manually loaded in an older release must be removed in the browser. Validate in-place upgrades from the published v0.1.1 CLI installer and from a prior GUI build that placed the CLI in the installation root. The directory and download data must not change. An installer-owned root PATH entry moves to CLI; unrelated or user-owned entries and PATH type remain intact. Start and Explorer actions open the top-level GUI, and existing shortcuts to the nested GUI executable still work.

Record pass/fail results outside the source tree and redact private URLs, tokens, filenames, and Windows account paths before sharing them. Do not mark a platform as validated without a real run. The v0.6.0 package is unsigned; record any SmartScreen or application-control block rather than changing system policy during verification.
