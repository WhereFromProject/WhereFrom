# WhereFrom documentation

Start with the [English README](../README.md) or [中文说明](../README.zh-CN.md) for installation and commands.

| Document | Purpose |
| --- | --- |
| [Engineering design](../ENGINEERING.md) | Current architecture, evidence rules, and the local source saving |
| [Release validation](release-validation.md) | Repeatable checks for the ZIP, installer, and clean Windows environment |

The desktop app and CLI work without installing a browser extension. Searchable history remains available for records saved by older WhereFrom versions. Manual source saving and content matching use a separate local store and do not read browser profiles. Stage journals, personal test files, and browser profiles are kept outside the delivery tree. The [Windows workflow](../.github/workflows/windows.yml) defines automated checks for pull requests and pushes.
