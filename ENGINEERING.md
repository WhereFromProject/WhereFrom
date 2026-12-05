# WhereFrom 工程设计

> 面向贡献者的已实现架构、证据规则与开发路线。第 7 节定义 v0.6 的本地来源留底和验收边界。

[中文使用说明](README.zh-CN.md) · [English README](README.md) · [文档索引](docs/README.md)

## 1. 产品边界

WhereFrom 回答“这个文件有哪些可查的来源线索？”主程序独立读取 Windows 的 `Zone.Identifier`；用户可主动保存可用网址。旧版 WF 已保存的下载记录仍可查。新版不提供扩展，也不读取浏览器配置或实时下载数据库。来源网址不是安全评级；没有来源不意味着文件危险，两个证据不一致时也不擅自选择可信方。

产品优先支持 Windows x64、本地运行、无需账号、无遥测或云同步。查询不修改被检查文件，不解除 Mark of the Web。没有常驻后台服务，也不监听浏览器下载。未来功能以真实案例、明确验收和维护成本决定，不因本文件提及而自动进入当前范围。

本文件描述设计意图。**实际命令、JSON 字段、数据库 schema 和打包内容以代码为准。** 使用方式见 README，正式发布检查见[发布验证清单](docs/release-validation.md)。

## 2. 已实现的系统

```text
WhereFrom.Cli ──┐
WhereFrom.App ──┴──► UnifiedProvenanceQuery
                       ├── WhereFrom.Platform.Windows (Zone.Identifier)
                       └── WhereFrom.Storage (previously saved records)
WhereFrom.App (file details, explicit batch save and saved-source management) ──► WhereFrom.Storage (saved sources)
```

| 项目 | 职责与边界 |
| --- | --- |
| `WhereFrom.Core` | 平台无关的来源结果、浏览器证据和 Provider 接口；不引用 Windows API、注册表或 UI 类型 |
| `WhereFrom.Platform.Windows` | 只读读取与解析 Windows ADS、文件系统能力检查、统一查询和浏览器启动策略 |
| `WhereFrom.Storage` | 旧版下载记录和手动留底分别使用本地 SQLite 存储 |
| `WhereFrom.Cli` | 稳定的文本、JSON、退出码与诊断命令；不复制证据合并逻辑 |
| `WhereFrom.App` | WPF 单文件详情、批量查询、手动来源留底与已有下载记录搜索 |

`WhereFrom.Core` 必须能在不加载 Windows UI 的测试环境中运行。Windows 平台类型不得泄漏进它的公共模型。GUI 和 CLI 都调用统一查询，不各自发明来源归属规则。

## 3. 证据与数据流

### Windows 证据

Windows 层只读打开 `Zone.Identifier`，最多读取 64 KiB。解析 `HostUrl`、`ReferrerUrl`、`ZoneId` 等已知字段；损坏、重复或不完整字段产生问题记录，同时保留其他可用字段。若数据流不存在，还要检查文件系统对命名数据流的支持；能力查询失败不能被写成“文件没有来源”。原始 Windows URL 保持原样，可能含敏感参数。

### 旧版 WF 已保存的下载记录

新版不再自动采集。旧版已保存的数据库默认位于 `%LOCALAPPDATA%\WhereFrom\wherefrom.db`；`wherefrom data path` 可查看位置，`wherefrom data clear --yes` 可显式清除浏览器记录。卸载程序不删除用户数据库。

当前数据库 schema 为 v2。v1 记录仍可查询；普通查询不触发迁移。既有行不会凭空获得 SHA-256。损坏或不可用的数据库要明确报错，不能把读取失败误判为“没有来源”。

### 文件身份与可能关联

旧版在捕获不超过 64 MiB 的下载时尝试保存 SHA-256。旧版记录和新版手动留底相互独立。查询同一路径时，路径、大小、修改时间和 SHA-256 均匹配的记录可作为直接浏览器证据，但相同内容仍可能是复制件。旧版无哈希记录，以及在不同路径找到的同内容记录，均只标为**可能关联**。可能网址可在结构化证据中查看，不提升为顶层确定来源，也不供 `open` 或 GUI 自动选择。

同一路径被不同内容替换时，旧浏览器记录列为历史记录，不归给当前文件。Windows 和浏览器网址冲突时并列展示。SHA-256 相同不能证明文件实例相同；当前实现没有文件系统监听、通用 lineage 图或确定性的移动追踪。

## 4. CLI 与 GUI 契约

```text
wherefrom <file> [--json]
wherefrom scan <directory>
wherefrom audit <directory> [--limit 1..1000]
wherefrom open <file>
wherefrom debug-zone <file>
wherefrom data path
wherefrom data clear --yes
```

单文件 JSON 保持 `schemaVersion: 1`、`path`、`hasProvenance`、`zone`、`sourceUrl`、`referrerUrl` 的既有语义；新增的完整度、冲突和证据字段为兼容性扩展。缺失网址为 `null`。正常查询即使未知也返回 JSON，参数与读取错误不输出 JSON。标准错误不混入 JSON。退出码的详细边界由命令测试固定，概览见 README。

`scan` 保留原有的 Windows 元数据行为；`audit` 用统一查询，但只看目录第一层，默认最多检查 100 个文件，最大 1000，并跳过重解析点。GUI 的「查文件」分组显示单文件证据，完整路径、网址和原始元数据按需展开。打开按钮显示目标域名，并在用户点击后打开通过 HTTP/HTTPS 校验的网址。

「下载记录」在后台以只读连接按下载时间和记录 ID 分页，兼容 v1 与 v2。搜索范围包括文件名和初始或最终网址的域名，支持浏览器与本地下载日期筛选。记录详情来自保存的历史数据，原路径状态由统一查询检查；移动、删除或替换文件后仍可查看当时的记录。

## 5. 隐私与可靠性

- 文件查询只读，不删除、覆盖或解除 Mark of the Web；本机查询无需网络。
- URL、文件路径与 ADS 文本均视为不可信输入。终端输出转义控制字符；分享报告前须脱敏。
- Windows 原始 URL 可能带 token，旧版浏览器记录和新版手动留底的网址均不保留查询参数与片段；不保存无痕下载、请求头或 Cookie。
- 本地数据库可由用户明确清除；卸载保留用户数据。无账号、遥测、云同步或常驻服务。
- 证据不等于安全判断；Unknown 与读取失败须区别呈现，不能猜测缺失字段。
- 旧版下载证据的哈希读取有 64 MiB 上限；手动留底使用独立的文件指纹。内容一致仍只能支持有限的归属推断。

## 6. 构建、打包与验证

仓库使用 .NET 10；GUI 为 WPF，存储使用 `Microsoft.Data.Sqlite`。Windows x64 发布物包含自带运行时的 CLI、GUI 和用户说明；安装器由 Inno Setup 6 构建。

```powershell
dotnet restore WhereFrom.sln
dotnet test WhereFrom.sln -c Release -p:Platform=x64
./scripts/publish.ps1
./scripts/check-repository-hygiene.ps1 -Package artifacts/WhereFrom-0.6.0-win-x64.zip
./scripts/build-installer.ps1
```

[Windows 工作流](.github/workflows/windows.yml)执行构建、测试、打包、发布包启动检查及隔离安装/升级测试；它上传工件，但不创建 GitHub Release。`scripts/check-repository-hygiene.ps1` 拒绝把本机数据库、构建产物、阶段日志和一次性调试脚本纳入 Git 或发布 ZIP。发布前按[清单](docs/release-validation.md)在干净 Windows 环境验证主程序及旧版升级。

## 7. v0.6：手动保存来源

- **保存：**用户在单文件详情主动点「保存来源」，或在批量结果中明确勾选后保存，仅留底当前文件 Windows 元数据中的 HTTP/HTTPS 网址，分别保存下载地址和引荐页，不持久化查询参数、片段或凭据。对文件内容计算 SHA-256；不修改原文件。
- **查找：**留底记录使用独立的 `%LOCALAPPDATA%\WhereFrom\saved-sources.db`，不修改旧版下载数据库。仅在打开单文件详情时查找；有同大小的记录才计算 SHA-256。不为批量查询表自动计算哈希，只为用户选择保存的文件计算；不扫描目录或浏览器资料。文件名仅用于本地搜索，不参与内容匹配。
- **证据：**显示为「已保存的来源」，与当前 Windows 证据分开。相同内容对应多个不同来源时并列呈现；内容一致不证明发生过移动、复制或下载。没有留底的历史网址无法凭空补回。
- **验收：**保存后重启，改名或换目录并去除 Windows 来源数据后仍可找回；同名同大小但内容不同不得命中；相同内容的多个来源不得相互覆盖。新版不提供扩展或 Native Host，旧版 WF 的下载记录和查询保留。

## 8. 维护规则

- 优先修复可复现的缺陷，不为可能出现的渠道预设插件框架、事件总线或通用依赖注入层。
- 保持 Core 平台无关；Windows API 放在 Windows 项目。新增证据源复用统一查询，并明确何时采集、保存哪些字段及其隐私影响。
- 新命令或 JSON 字段要同步更新中英文 README、自动化测试和发布检查。改变现有字段含义或退出码须单独评估兼容性。
- 用临时 fixture 验证读取与冲突边界，再做必要的真实 Windows 场景验收；不要把用户私人路径、URL、浏览器配置或阶段过程日志提交到交付分支。
- 批量保存、浏览器补查、全量历史导入、后台同步、云同步和 AI 分类不属于本轮范围。

## 参考入口

- [中文使用说明](README.zh-CN.md) / [English README](README.md)
- [文档索引](docs/README.md)
- [发布验证清单](docs/release-validation.md)
- [MIT 许可证](LICENSE)
