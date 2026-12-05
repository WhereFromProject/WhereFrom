# WhereFrom

**Find a file’s source and keep it for later.**

[简体中文](README.zh-CN.md) · [Engineering notes](ENGINEERING.md) · [Documentation](docs/README.md)

WhereFrom shows the available download URL, referring page, and Windows zone. It reads the file’s `Zone.Identifier` stream and can show source evidence saved locally by WhereFrom. It does not reconstruct missing history or decide whether a file is safe. Queries do not alter the inspected file or remove Mark of the Web.

**v0.6.0** adds **Save source** in the desktop app. Save a file’s available download URL or referring page, then find it after renaming or moving the file if its content stays the same. WhereFrom does not read browser profiles or require an extension.

```powershell
wherefrom "C:\Users\YourName\Downloads\example.zip"
```

```text
example.zip

Source
  https://example.com/download/example.zip

Referrer
  https://example.com/download

Windows Zone
  Internet (3)
```

## Current capabilities

| Capability | WhereFrom v0.6.0 |
| --- | --- |
| Inspect a file | Desktop file picker, drag and drop, Explorer file menu, or CLI with schema v1 JSON |
| Search download history | Filter locally captured records by filename, domain, browser, and download time |
| Save and find sources | Save links for one file or selected batch rows, then find them again by file content |
| Review file copies and moves | Historical records for matching content are shown as possible associations |
| Scan a directory | First-level CLI `scan` and bounded `audit` |

See the [release checklist](docs/release-validation.md) for the Windows acceptance scenarios.

The batch table distinguishes a source URL, a referring page only, Windows zone only, no evidence, and a read failure. If browser records only possibly match, the table neither treats them as a confirmed source nor promotes their domain. Double-click a row, press Enter, or choose **View details**. A folder is not scanned.

## Install or build

For public installers and ZIPs, see [GitHub Releases](https://github.com/WhereFromProject/WhereFrom/releases). To build this checkout on Windows x64, run from the repository root:

```powershell
./scripts/publish.ps1
./scripts/build-installer.ps1
```

The second command requires [Inno Setup 6](https://jrsoftware.org/isinfo.php). Outputs are `artifacts/WhereFrom-0.6.0-win-x64.zip`, `artifacts/WhereFrom-0.6.0-win-x64-Setup.exe`, and `artifacts/SHA256SUMS.txt`. These packages are unsigned.

The installer runs for the current user without elevation, adds the CLI to the user PATH and installs the GUI and the single-file Explorer menu. Open a new terminal after installation. Reinstalling keeps the existing installation directory; to change it, uninstall first. Uninstall removes installer-owned PATH and menu registrations while leaving old download data and manually saved sources in place. The ZIP changes no system registrations by itself. Both formats bundle .NET and need a writable user temporary directory.

Open **WhereFrom Desktop.exe** in the top level of the installation folder or portable ZIP. The installed app is also available from the Start menu and, if selected during Setup, a desktop shortcut. The command-line executable is `CLI/wherefrom.exe`. Setup adds `CLI` to the current user’s PATH; open a new terminal after installing or upgrading. Existing shortcuts directly to `GUI/WhereFrom.App.exe` remain valid.

Setup opens with an English / Simplified Chinese language chooser and selects English by default. The desktop app also starts in English on a fresh profile. Change its display language at **Settings → Display language**; WhereFrom applies and remembers the selection independently of Setup.

In single-file details, choose **Save source** to keep the Windows download URL and referring page in a separate local database (`%LOCALAPPDATA%\WhereFrom\saved-sources.db`). Saved URLs omit query strings, fragments, and credentials. Open the details of an identical file later to see **Saved sources**, even if its Windows metadata is gone. Multiple saved sources for the same content are listed separately. Use the batch results checkboxes to save selected files in one pass. The **Saved sources** tab lets you search by file name or domain, open a stored link, or remove a record without changing the file. The **Download history** view still shows any records saved by older versions of WhereFrom.

Under **Settings**, choose **Check for updates** to contact the official GitHub Releases feed. Installed x64 copies can download a newer stable installer and verify its SHA-256 before you choose to launch it. Portable copies open the official releases page. Nothing is checked or installed in the background.

## Use WhereFrom

```powershell
wherefrom "C:\path\to\file.zip"
wherefrom "C:\path\to\file.zip" --json
wherefrom scan "$HOME\Downloads"
wherefrom audit "$HOME\Downloads" --limit 100
```

Use **查文件** (Inspect file) to pick or drop a file. A single startup argument or the installed Explorer menu also opens the selected file. The details show the file name, source domain, and recorded download time first, followed by separate Windows and browser evidence. Expand the details to see paths and full URLs. Open buttons show the destination domain. Raw Windows metadata can contain sensitive parameters.

Use **下载记录** (Download history) to browse locally captured downloads, newest first. Search by a filename fragment or source domain, and narrow results by browser and download time. Click a row or press Enter to open it. The record remains available after the original file moves, is deleted, or is replaced, with the current status of its original path shown separately.

| Command | Result |
| --- | --- |
| `wherefrom <file>` | Show available Windows and direct browser evidence |
| `wherefrom <file> --json` | Emit one schema v1 JSON object |
| `wherefrom scan <directory>` | Read first-level Windows metadata only |
| `wherefrom audit <directory> [--limit 1..1000]` | Classify first-level files as Known, Possible, Unknown, or Error |
| `wherefrom open <file>` | Explicitly open a validated Referrer or Source URL |
| `wherefrom debug-zone <file>` | Display raw `Zone.Identifier` metadata |
| `wherefrom data path` / `data clear --yes` | Show the local database path / explicitly clear browser records |
| `wherefrom --help` / `--version` | Show help / version |

Quote paths containing spaces. For a filename beginning with `-` or named `debug-zone`, use a full path or a `.\` prefix. `scan` and `audit` do not recurse and skip reparse points. `audit` checks at most 100 files by default, or 1–1000 with `--limit`; the table shows a source host rather than the full URL.

### Evidence and JSON

`Source` is the recorded download address, sometimes a CDN or API endpoint. `Referrer` may be the page you visited. Windows metadata URLs are shown as recorded and may contain private query parameters. Browser URLs are stored without query strings or fragments, and no request headers or cookies are saved.

Earlier versions of WhereFrom attempted to save SHA-256 for captured downloads up to 64 MiB. A record at the same path is direct browser evidence only when path, size, modification time, and hash agree. Older records without a hash, larger files, and matching content found at a different path are labeled **possible associations**. Equal content does not prove that two paths identify the same file. Possible URLs stay in the evidence list; they are not promoted to the top-level source URL or opened by `open` or the GUI button. Conflicting Windows and browser evidence is displayed side by side.

JSON keeps `schemaVersion: 1` and the existing `path`, `hasProvenance`, `zone`, `sourceUrl`, and `referrerUrl` fields. Additive fields describe completeness, conflict, historical and possible browser records, and structured evidence. Missing URLs and unknown zone names are `null`. A completed no-evidence query still returns JSON with exit code 1; argument and read errors return no JSON. Keep standard error separate from a JSON pipeline.

`open` uses the parsed Referrer first, then Source when no parsed Referrer exists. Only valid HTTP/HTTPS URLs are accepted. A rejected Referrer is not silently replaced by Source. Exit 0 means Windows accepted the launch request, not that the page loaded. Full Windows metadata URLs, including query parameters, are passed through only after the explicit action.

| Exit code | Meaning for a file query |
| --- | --- |
| 0 | Usable evidence found |
| 1 | Query completed without usable evidence |
| 2 | Invalid argument or path; directory given as file |
| 3 | File not found or access denied |
| 4 | Read or storage failure |
| 5 | Unexpected internal error |

Other commands document their specific edge cases in `wherefrom --help` and the [release checklist](docs/release-validation.md). `debug-zone` returns 0 for a readable stream, even if empty, and 1 when the stream is absent.

## Privacy and limitations

- Inspection is local and does not change file contents or Mark of the Web. Only explicit page opening makes a browser request.
- There are no accounts, telemetry, cloud sync, background service, browser profile reads, or old-download import. Building from source may download development dependencies.
- A URL is provenance evidence, not a safety rating. Unknown provenance does not mean a file is dangerous.
- Share command output only after redacting private filenames, URLs, query parameters, and tokens.
- Windows 11 x64 on NTFS has been tested. Other file systems and network shares may behave differently. `Zone.Identifier` reads are capped at 64 KiB; damaged fields are reported without inventing missing data.
- Query results are not atomic snapshots if another process changes a file during inspection.

## Build and contribute

Install the [.NET 10 SDK](https://learn.microsoft.com/dotnet/core/install/windows) on Windows and run:

```powershell
dotnet restore WhereFrom.sln
dotnet test WhereFrom.sln -c Release -p:Platform=x64
./scripts/publish.ps1
./scripts/check-repository-hygiene.ps1 -Package artifacts/WhereFrom-0.6.0-win-x64.zip
```

The [Windows workflow](.github/workflows/windows.yml) also builds and tests the installer. See [ENGINEERING.md](ENGINEERING.md) for architecture and maintenance rules, and [docs/README.md](docs/README.md) for user and release documentation. Open an [issue](https://github.com/WhereFromProject/WhereFrom/issues) with a reproducible example and redacted output.

Licensed under [MIT](LICENSE).
