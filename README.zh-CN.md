# WhereFrom

**查看 Windows 和浏览器为文件留下的来源线索。**

[English](README.md) · [工程设计](ENGINEERING.md) · [项目文档](docs/README.md)

WhereFrom 显示可用的下载地址、引用页面和 Windows 区域信息。它读取文件的 `Zone.Identifier` 数据流，也能查询本机记录的 Chrome／Edge 新下载。它不会补造缺失的历史，也不判断文件是否安全。查询不修改被检查文件或解除 Mark of the Web。

**v0.5.0** 为桌面版加入批量查来源。可一次选中或拖入多个文件，在一张表里查看文件名、可用的域名和查询状态，打开任一结果可查看原来的单文件详情。浏览器扩展仍然可选。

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

## 当前能力

| 功能 | WhereFrom v0.5.0 |
| --- | --- |
| 单文件查询 | 桌面选取、拖放、资源管理器右键或 CLI，支持版本 1 JSON |
| 搜索下载记录 | 按文件名、来源域名、浏览器和下载时间查找已捕获的本地记录 |
| 捕获新下载 | Chrome／Edge 扩展通过 Native Host 将已完成的下载保存到本地 SQLite |
| 文件移动与复制 | 内容相同的历史记录标为「可能关联」 |
| 扫描目录 | CLI 支持单层 `scan` 和有数量上限的 `audit` |

当前开发机器没有完成 Chrome 实机验证。其余干净系统验收项见[发布检查清单](docs/release-validation.md)。

批量表区分有来源链接、只有引荐页、只有 Windows 区域、无线索和读取失败。浏览器记录仅可能关联时，不会把其域名当作已确认的来源。双击某一行、按回车，或选中后点「查看详情」即可打开单文件页。不会扫描文件夹。

## 安装或构建

公开的安装器和 ZIP 在 [GitHub Releases](https://github.com/WhereFromProject/WhereFrom/releases)。要构建当前代码，请在 Windows x64 的仓库根目录运行：

```powershell
./scripts/publish.ps1
./scripts/build-installer.ps1
```

第二条命令需要 [Inno Setup 6](https://jrsoftware.org/isinfo.php)。生成物为 `artifacts/WhereFrom-0.4.0-win-x64.zip`、`artifacts/WhereFrom-0.4.0-win-x64-Setup.exe` 和 `artifacts/SHA256SUMS.txt`。这些安装包尚未签名。

安装器无需提权，为当前用户安装 CLI、GUI 和单文件资源管理器右键入口，将 CLI 目录加入用户 PATH，并注册 Native Host。安装后请重新打开终端。重复安装沿用原目录；更换目录需先卸载。卸载时清理安装器拥有的 PATH、Host 和右键注册项，但保留 `%LOCALAPPDATA%\WhereFrom\wherefrom.db`。便携 ZIP 本身不修改系统注册项，包内提供 Host 注册与卸载脚本。两种形式都自带 .NET，并需要可写的用户临时目录。

安装目录和便携 ZIP 的顶层都可以双击 **WhereFrom Desktop.exe**。安装后也可以从开始菜单或安装时勾选的桌面快捷方式打开。命令行工具位于 `CLI/wherefrom.exe`，安装器会把 `CLI` 加到当前用户的 PATH；安装或升级后请打开新终端。原来直接指向 `GUI/WhereFrom.App.exe` 的快捷方式仍可用。

安装开始前可选择 English 或简体中文，默认选中英文。桌面版首次启动也默认为英文，可在 **Settings → Display language**（切换后为 **设置 → 显示语言**）随时切换。软件会记住选择，安装器语言不会覆盖软件的语言设置。

按照[浏览器安装说明](docs/browser-setup.txt)在 Chrome 或 Edge 的开发者模式下手动加载扩展；发布包内同样提供 `BROWSER-SETUP.txt`。扩展只记录此后完成的新下载，不导入旧历史；失败、取消和无痕下载不入库。扩展本身需在浏览器中手动移除。

不装浏览器扩展，桌面端和 CLI 仍能读取 Windows 文件元数据。如需记录浏览器之后的下载，在「设置」查看连接说明。本机已有记录时才会显示「下载记录」。首次捕获后，切回窗口或在「设置」中检查下载记录。

## 使用 WhereFrom

```powershell
wherefrom "C:\path\to\file.zip"
wherefrom "C:\path\to\file.zip" --json
wherefrom scan "$HOME\Downloads"
wherefrom audit "$HOME\Downloads" --limit 100
```

桌面端的「查文件」支持选择、拖入或通过启动参数打开单个文件。已安装的资源管理器右键入口也会打开选中的文件。详情先显示文件名、来源域名和已记录的下载时间，再分别展示 Windows 元数据与浏览器证据。展开详情后可以查看完整路径和网址，打开按钮会显示目标域名。Windows 原始元数据可能包含敏感参数。

「下载记录」按下载时间倒序显示 WhereFrom 已捕获的本地记录。可以按文件名片段或来源域名搜索，再按浏览器和下载时间筛选。点击一行，或在列表中按回车，即可查看详情。即使原文件已移动、删除或被替换，仍可查看历史记录和原路径当前的状态。

| 命令 | 用途 |
| --- | --- |
| `wherefrom <file>` | 显示可用的 Windows 与浏览器证据 |
| `wherefrom <file> --json` | 输出一个版本 1 JSON 对象 |
| `wherefrom scan <directory>` | 仅查询第一层的 Windows 元数据 |
| `wherefrom audit <directory> [--limit 1..1000]` | 将第一层文件分为已知、可能关联、未知或错误 |
| `wherefrom open <file>` | 主动打开通过验证的引用或来源网址 |
| `wherefrom debug-zone <file>` | 显示原始 `Zone.Identifier` 内容 |
| `wherefrom data path` / `data clear --yes` | 查看本地数据库位置／主动清除浏览器记录 |
| `wherefrom --help` / `--version` | 显示帮助／版本 |

路径含空格时请加引号。文件名以 `-` 开头或名为 `debug-zone` 时，使用完整路径或 `.\` 前缀。`scan` 和 `audit` 都不递归，并跳过重解析点。`audit` 默认最多检查 100 个文件，可用 `--limit` 设置 1–1000；表格只显示来源域名，不显示完整网址。

### 证据与 JSON

`Source` 是记录的下载地址，可能指向 CDN 或 API；`Referrer` 可能是浏览时打开的页面。Windows 元数据中的网址保持原样，可能带有敏感查询参数。浏览器网址入库前会去掉查询参数和片段；不会保存请求头或 Cookie。

对不超过 64 MiB 的新浏览器下载，WhereFrom 保存 SHA-256。只有路径、大小、修改时间和哈希均一致，同路径记录才作为直接浏览器证据。没有哈希的旧记录、较大文件，以及在其他路径找到的同内容记录均标为**可能关联**。相同内容不能证明两个路径指向同一个文件实例。可能网址只出现在证据列表，不会作为顶层来源网址，也不会被 `open` 或 GUI 按钮自动打开。Windows 和浏览器证据冲突时并列展示。

JSON 保持 `schemaVersion: 1` 及既有的 `path`、`hasProvenance`、`zone`、`sourceUrl` 和 `referrerUrl` 字段；新增字段描述来源完整度、冲突、历史与可能关联记录，以及结构化证据。缺失的网址和未知区域名称为 `null`。查询正常完成但没有证据时仍返回 JSON，退出码为 1；参数或读取错误不返回 JSON。不要把标准错误并入 JSON 管道。

`open` 优先使用解析出的 Referrer，没有可用 Referrer 时使用 Source。只接受合法的 HTTP/HTTPS URL；被拒绝的 Referrer 不会悄悄换成 Source。退出码 0 只表示 Windows 接受了打开请求，不保证网页加载成功。只有用户主动操作时，Windows 元数据中的完整网址才会传给浏览器。

| 退出码 | 单文件查询含义 |
| --- | --- |
| 0 | 找到可用证据 |
| 1 | 查询完成，但没有可用证据 |
| 2 | 参数或路径无效；输入的是目录 |
| 3 | 文件不存在或权限不足 |
| 4 | 读取或存储失败 |
| 5 | 未预期的内部错误 |

其他命令的特殊情况见 `wherefrom --help` 和[发布检查清单](docs/release-validation.md)。`debug-zone` 成功读取数据流时返回 0（即使流为空），未找到数据流时返回 1。

## 隐私与限制

- 查询在本机进行，不修改文件内容或 Mark of the Web。只有主动打开页面时才会发起浏览器请求。
- 没有账号、遥测、云同步、常驻后台服务或旧下载导入。从源码构建可能下载开发依赖。
- 来源网址是证据，不是安全评级。来源未知不代表文件危险。
- 分享命令输出前，请对私人文件名、网址、查询参数和 token 脱敏。
- 已在 Windows 11 x64 / NTFS 上测试；其他文件系统和网络共享可能有差异。`Zone.Identifier` 单次最多读取 64 KiB；损坏字段会报告问题，不补造缺失数据。
- 查询期间若其他进程修改文件，结果不保证是原子快照。

## 构建与贡献

在 Windows 上安装 [.NET 10 SDK](https://learn.microsoft.com/dotnet/core/install/windows)，然后执行：

```powershell
dotnet restore WhereFrom.sln
dotnet test WhereFrom.sln -c Release -p:Platform=x64
node --test extension/test/worker.test.js
./scripts/publish.ps1
./scripts/check-repository-hygiene.ps1 -Package artifacts/WhereFrom-0.4.0-win-x64.zip
```

[Windows 工作流](.github/workflows/windows.yml)还会构建并测试安装器。架构和维护原则见 [ENGINEERING.md](ENGINEERING.md)，用户及发布文档见 [docs/README.md](docs/README.md)。如需报告问题，请在 [GitHub Issues](https://github.com/WhereFromProject/WhereFrom/issues) 提供可复现步骤和脱敏后的输出。

采用 [MIT 许可证](LICENSE)。
