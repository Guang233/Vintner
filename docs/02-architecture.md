# 02 总体架构设计

## 1. 设计目标

| 目标 | 说明 |
|---|---|
| 平台隔离 | Linux/Windows 差异（进程追踪、路径、Steam 定位、密钥存储）收敛在平台层，核心逻辑与平台无关 |
| 可扩展 | 运行器下载源、元数据源、包装器、游戏识别规则均为“提供者”，新增来源不改动核心 |
| 透明 | 所有后台操作经由统一的任务系统，具备进度、日志与可取消性 |
| 可靠 | 数据库事务化；长任务可中断恢复；会话可在崩溃后恢复 |

## 2. 技术选型

| 领域 | 选型 | 理由 |
|---|---|---|
| 运行时 | .NET（当前工程为 `net11.0`） | 既定 |
| UI | Avalonia 12 | 既定；跨平台、支持 Wayland/X11/Windows |
| UI 主题/控件库 | 自有主题（`src/Vintner/Themes`），不依赖控件库 | 起初使用 SukiUI，控件逐个重画后于 2026-12 移除。没有基础主题兜底：新用到的控件类型必须在 `Themes` 里有控件主题，否则不显示任何内容；界面测试在每次截图时检查 |
| MVVM | CommunityToolkit.Mvvm | 已引入；源生成器减少样板代码 |
| 依赖注入/配置/日志 | Microsoft.Extensions.Hosting（DI、Options、Logging） | 标准化，便于测试 |
| 日志落地 | Serilog（文件滚动 sink） | 结构化日志、按游戏分文件的启动日志 |
| 数据库 | SQLite + EF Core（Microsoft.EntityFrameworkCore.Sqlite） | 单文件、事务、迁移支持 |
| HTTP | `IHttpClientFactory` + Microsoft.Extensions.Http.Resilience | 重试、限流、超时策略统一 |
| VDF 解析 | ValveKeyValue（SteamDatabase） | 支持文本与二进制 KeyValues（`shortcuts.vdf` 等） |
| 压缩包 | SharpCompress（zip/7z/rar/tar/xz/zstd）+ `System.Formats.Tar` | 运行器包与游戏压缩包 |
| 光盘镜像 | LTRData.DiscUtils（ISO 9660、UDF） | 读取 iso、mdf 等镜像，不需要挂载 |
| PE 解析 | PeNet | 跨平台读取 exe 版本信息、图标、子系统、位数 |
| 模糊匹配 | FuzzySharp（或自实现） | 元数据候选打分 |
| 编码 | System.Text.Encoding.CodePages | Shift-JIS/GBK 文件名与文本 |
| 图像 | Avalonia 内置（Skia） | 缩略图生成与缓存 |
| 图表 | LiveCharts2（Avalonia） | 数据看板 |
| 本地化 | `.resx` + SmartFormat.NET（复数） | 见 M09 |
| 测试 | xUnit v3（Microsoft.Testing.Platform）+ NSubstitute；界面测试用 Avalonia.Headless + Skia 离屏渲染 | Verify 快照测试按需引入 |

> 具体包版本以实现时最新稳定版为准，在 `Directory.Packages.props` 中集中管理。

## 3. 分层架构

```
┌──────────────────────────────────────────────────────────┐
│ 表现层  Vintner (Avalonia App)                            │
│   Views / ViewModels / 本地化资源 / 导航 / 托盘           │
├──────────────────────────────────────────────────────────┤
│ 应用层  Vintner.Core.Application                          │
│   用例服务：LibraryService, LaunchService, InstallService │
│   RunnerService, PrefixService, MetadataService,          │
│   SteamService, PlaytimeService, TaskQueue                │
├──────────────────────────────────────────────────────────┤
│ 领域层  Vintner.Core.Domain                               │
│   实体、值对象、配置解析（继承合并）、匹配打分、规则      │
├───────────────────────────────┬──────────────────────────┤
│ 基础设施层 Vintner.Infrastructure │ 平台层 Vintner.Platform.*  │
│   EF Core 持久化、HTTP 提供者、  │   Linux：/proc、cgroup、  │
│   下载器、解压、VDF、PE、缓存    │   XDG、Secret Service     │
│                                 │   Windows：Job Object、   │
│                                 │   注册表、DPAPI、LE        │
└───────────────────────────────┴──────────────────────────┘
```

依赖方向：表现层 → 应用层 → 领域层；基础设施层与平台层实现应用层定义的接口（依赖倒置）。领域层不引用任何外部包。

## 4. 工程结构

```
Vintner.slnx
├─ src/
│  ├─ Vintner/                      # Avalonia 应用（现有工程迁入）
│  ├─ Vintner.Core/                 # Domain + Application（接口与用例）
│  ├─ Vintner.Infrastructure/       # 持久化、网络、提供者实现
│  ├─ Vintner.Platform.Linux/       # Linux 平台实现
│  └─ Vintner.Platform.Windows/     # Windows 平台实现
├─ tests/
│  ├─ Vintner.Core.Tests/
│  ├─ Vintner.Infrastructure.Tests/
│  ├─ Vintner.Platform.Tests/       # 平台层（路径解析等；后续含需要真实平台的集成测试）
│  └─ Vintner.UI.Tests/             # Avalonia Headless 离屏界面测试，输出截图供评审
├─ data/                            # 随程序发布的数据文件（运行器源清单、Steam 工具黑名单等）
├─ docs/
├─ Directory.Build.props          # 公共编译属性（net11.0、Nullable、警告视为错误）
├─ Directory.Packages.props       # 集中包版本管理
├─ global.json                    # SDK 版本 + 测试运行器（Microsoft.Testing.Platform）
└─ dotnet-tools.json              # 本地工具（dotnet-ef）
```

- 两个平台工程都以 `net11.0` 编译（不使用 OS 特定 TFM），平台 API 用 `[SupportedOSPlatform]` 标注；启动时按 `OperatingSystem.IsLinux()/IsWindows()` 注册对应实现。这样单一构建产物在 CI 中可同时编译验证。
- 发布时按 RID（`linux-x64`、`win-x64`）自包含发布。

## 5. 核心服务与接口

### 5.1 应用服务

| 服务 | 职责 | 详见 |
|---|---|---|
| `LibraryService` | 游戏增删改查、筛选、收藏夹、导入导出 | M01 |
| `GameDetector` | 识别文件/目录的游戏类型、主程序候选、线索提取 | M01、M04 |
| `RunnerService` | 运行器发现、下载、安装、删除、解析“最新版”引用 | M02 |
| `ComponentService` | DXVK/VKD3D 等组件的下载与安装到 Prefix | M02 |
| `PrefixService` | Prefix 创建、模板应用、依赖、字体、注册表、工具 | M03 |
| `InstallService` | 安装程序/压缩包/镜像安装流程 | M04 |
| `LaunchService` | 构建启动计划、执行、生命周期管理 | M05 |
| `MetadataService` | 线索 → 查询 → 打分 → 合并 → 存储 | M06 |
| `SteamService` | Steam 定位、库扫描、导入、时长读取 | M07 |
| `PlaytimeService` | 会话记录、恢复、统计聚合 | M08 |
| `TaskQueue` | 后台任务调度、进度、取消、日志 | 本文 §6.1 |

### 5.2 平台抽象接口（由平台层实现）

| 接口 | Linux 实现 | Windows 实现 |
|---|---|---|
| `IPlatformPaths` | XDG 目录 | `%LOCALAPPDATA%` / 便携模式 |
| `IProcessLauncher` | `systemd-run --user --scope` 包裹 / 直接 fork | `CreateProcess` + Job Object |
| `IProcessTracker` | cgroup + `/proc` 环境标记扫描 | Job Object + 进程快照 |
| `ISteamLocator` | 原生/Flatpak/Snap 路径探测 | 注册表 `SteamPath` |
| `ISteamProcessProbe` | `/proc` 中 `reaper SteamLaunch AppId=` | 注册表 `Apps\<id>\Running` |
| `ISecretStore` | Secret Service（D-Bus） | DPAPI |
| `IShortcutService` | `.desktop` 文件 | `.lnk` 文件 |
| `ILocaleSupport` | `locale -a` 检测与 `LANG` 注入 | Locale Emulator/Locale Remulator 包装器 |
| `IFileOpener` | `xdg-open` / D-Bus FileManager1 | `explorer.exe` |

### 5.3 提供者扩展点

| 扩展点 | 接口 | 内置实现 |
|---|---|---|
| 运行器来源 | `IRunnerSource` | 基于数据文件的 GitHub Release 通用实现（见 M02） |
| 元数据源 | `IMetadataProvider` | VNDB、Bangumi、Steam、IGDB、SteamGridDB |
| 包装器 | `IWrapperDefinition` | gamemoderun、mangohud、gamescope、obs-gamecapture、Locale Emulator、自定义 |
| 游戏识别 | `IGameClueExtractor` | steam_appid.txt、goggame-*.info、PE 版本信息、目录名、DLsite 编号 |

## 6. 横切关注点

### 6.1 任务系统

所有耗时操作（下载、解压、创建 Prefix、winetricks、元数据批量刷新、安装）以 `BackgroundTask` 形式提交到 `TaskQueue`：

- 任务具有：标题（可本地化）、进度（确定/不确定）、状态、可取消标记、日志流；
- 任务可声明资源锁（如 `prefix:<id>`、`runner:<id>`），同一资源的任务串行执行，避免“安装依赖时启动游戏”等冲突；
- 任务间可声明依赖（启动游戏 → 依赖“确保运行器已安装”“确保 Prefix 已初始化”）；
- 界面提供全局任务面板。

### 6.2 日志

| 日志 | 位置 | 内容 |
|---|---|---|
| 应用日志 | `<state>/logs/vintner-YYYYMMDD.log` | 应用运行日志，保留 14 天 |
| 崩溃报告 | `<state>/logs/crashes/crash-YYYYMMDD-HHmmss.txt` | 未处理异常的完整调用堆栈与崩溃前的日志，保留最近 20 份 |
| 启动日志 | `<state>/logs/games/<gameId>/<timestamp>.log` | 每次启动的环境、命令、stdout/stderr、游戏自己的日志和诊断，每游戏保留最近 10 次（modules/05 §7） |
| 任务日志 | 随任务存储，可在任务面板查看；同时以 Debug 级别写入应用日志 | winetricks/安装程序输出等 |

日志中出现的凭据必须脱敏。日志是用来排查问题的：平时只写有用的信息，出问题时要能看到经过和调用堆栈。

**实现（M6，参考安卓 logcat）**

- **格式**：一行一条，`12-14 15:33:01.105 I Steam    : Steam sync: imported 0, new 37`。
  - 依次是时间、级别字母（V 详细、D 调试、I 信息、W 警告、E 错误、F 致命）、标签和消息；
  - 异常的类型、消息、内部异常和调用堆栈跟在下面；
  - 发布版本把 PDB 嵌入程序集，堆栈带文件名和行号。
  - 查看器也能读取旧格式（Serilog 的 `[INF] Vintner.Core.…`）。
- **标签**：取自模块名。
  - `Vintner.Core.Steam.*` → `Steam`，`Vintner.Platform.Linux.Processes.*` → `Processes`；
  - 界面代码 → `UI`，启动与崩溃 → `App`；
  - EF Core → `Database`，HttpClient → `Http`，Hosting → `Host`。
- **级别**：
  - 默认 I；
  - 设置“详细日志”改为 `*:D`；
  - “按标签设置级别”用 logcat 的写法，如 `Launching:V Steam:D`（S 为关闭）；
  - 环境变量 `VINTNER_LOG`（同样的写法）优先，旧的 `VINTNER_LOG_LEVEL=debug` 等于 `*:D`；
  - 框架日志（`Microsoft.*`、HttpClient）只到 Warning。
- **出错时补写经过**：
  - 所有 Debug 及以上的条目都先进内存（最近 1000 条）；
  - 低于文件级别的条目另存最近 200 条；
  - 一旦写入 Error 或 Fatal，先把这些条目连同上下两行标记写进文件，再写错误本身。
  - 这样平时日志很干净，出错时又能看到之前发生了什么；后台任务的输出（下载、winetricks）也因此会跟着任务失败一起写入。
- **崩溃报告**（类似安卓的 tombstone）：`AppDomain` 未处理异常或启动/退出失败时写出，包含：
  - 时间、来源、系统概要、线程；
  - 完整的异常（含内部异常和堆栈）；
  - 内存中最近 300 条日志（含 Debug）。
  
  下次启动时提示“上次没有正常退出”。有崩溃报告时按钮为“查看崩溃报告”，直接打开它；没有报告（被杀死、断电）时为“查看日志”。
- **启动信息**：
  - 一行概要（版本与提交、发行版、架构、.NET、界面语言、时区、会话类型/桌面、x86-64-v3、Flatpak）；
  - 各目录路径记为 Debug；
  - 不再输出 Hosting 的 “Press Ctrl+C” 等无用信息。
- **消息内容**：涉及游戏的日志写游戏名（`「サクラノ詩」 ended (Exited), played 01:02:03`）和启动日志路径，不再只写 Id；后台任务写标题和参数（`Task.InstallRunner(name=…)`）以及耗时。
- **脱敏**：应用日志、崩溃报告、错误详情和诊断包都经过 `SecretRedactor`：
  - 用户保存的令牌和密钥，在加载和修改时登记，出现在任何位置都会被替换为 `********`；
  - 名称含 token / secret / password / api_key 等的字段值、`Bearer` 令牌、URL 中的同类查询参数也会被遮盖；
  - 启动日志沿用原有的环境变量遮盖。
- **错误不再丢失**：
  - 所有通过界面提示的错误都会写入日志（含异常堆栈）；
  - 错误提示有“详细信息”按钮，显示异常类型、消息和完整调用堆栈，可复制；
  - UI 线程上未处理的异常会被记录并提示，应用不会退出；
  - 不等待结果的后台调用统一使用 `Forget()`，失败时记录并提示。
- **查看日志**：
  - 来源：今天（实时）、往日日志、崩溃报告；
  - 筛选：按最低级别、标签或文字；
  - 显示：级别带颜色，堆栈缩进显示在条目下方；
  - “今天”会实时追加新条目并滚动到底部；
  - 可复制筛选结果、打开所在目录。
- **导出诊断信息**：生成 zip，包含系统信息、`settings.json`、最近 7 天的应用日志和崩溃报告，以及最近 10 款游戏各自的最新启动日志，全部经过脱敏。凭据本身保存在系统密钥环中，不会被导出。

### 6.3 配置与凭据

- 应用设置：`<config>/settings.json`（Options 模式绑定，可热重载）；
- 业务数据（游戏、会话等）：SQLite；
- 凭据：`ISecretStore`，设置文件中只存“是否已配置”。

### 6.4 单实例与 IPC

- 应用以单实例运行：Linux 使用 `$XDG_RUNTIME_DIR/vintner.sock`（Unix Domain Socket），Windows 使用命名管道；
- 第二个实例（如来自桌面快捷方式的 `vintner launch <id>`）将命令转发给已运行实例后退出；无运行实例时以“最小化/托盘”方式启动并执行命令。

### 6.4.1 退出与后台

- 关闭窗口时是隐藏到托盘还是退出，由 `BackgroundMode` 决定（docs/06-ui-design.md §4.11）；托盘是否可用由 `Core/Platform/ITrayHost` 提供（Linux：StatusNotifierWatcher，Windows：始终可用）。
- 退出顺序：
  1. 先调用 `GameSessionService.StopTrackingAsync()`，在服务容器释放前保存仍在运行的会话，下次启动时接上；
  2. 然后停止并释放宿主。
- 若等到容器释放时才保存，数据库已不可用，进度会丢失，还会被误记为一次崩溃。

### 6.5 网络

- 统一 User-Agent：`Vintner/<version> (+<项目主页>)`（Bangumi 等服务要求可识别的 UA）；
- 每个提供者有独立的限流策略（令牌桶）与重试策略；
- 支持系统代理与手动代理（`NetworkProxy`、`VintnerHttp`）：每次请求时读取设置，修改后立即生效；手动代理支持 HTTP 与 SOCKS，地址不含用户名和密码（设置文件是明文）；同一代理通过环境变量传给 winetricks 与 umu，不传给游戏；Linux 上“跟随系统”读取 `https_proxy` 等环境变量；当前使用的代理写入日志；
- GitHub API 支持可选的用户 Token，并使用 ETag 条件请求减少限额消耗。

### 6.6 错误处理

- 面向用户的错误必须可本地化，并附带“查看日志”入口；
- 外部依赖缺失（umu、winetricks、gamescope、locale 未生成）以“可修复问题”形式提示，提供一键修复或说明。

## 7. 目录约定

| 用途 | Linux | Windows |
|---|---|---|
| 配置 `<config>` | `$XDG_CONFIG_HOME/vintner`（默认 `~/.config/vintner`） | `%LOCALAPPDATA%\Vintner\config` |
| 数据 `<data>` | `$XDG_DATA_HOME/vintner`（默认 `~/.local/share/vintner`） | `%LOCALAPPDATA%\Vintner\data` |
| 缓存 `<cache>` | `$XDG_CACHE_HOME/vintner` | `%LOCALAPPDATA%\Vintner\cache` |
| 状态/日志 `<state>` | `$XDG_STATE_HOME/vintner`（日志在 `<state>/logs`） | `%LOCALAPPDATA%\Vintner\state`（日志在 `<state>\logs`） |

`<data>` 内部布局：

```
<data>/
├─ vintner.db               # SQLite 主库（WAL）
├─ media/<gameId>/          # 封面、背景、Logo、图标（持久，非缓存）
├─ runners/proton/<name>/   # Vintner 管理的 Proton
├─ runners/wine/<name>/     # Vintner 管理的 Wine
├─ components/<type>/<ver>/ # DXVK、VKD3D-Proton 等
├─ prefixes/<prefixId>/     # Prefix（根目录可配置）
├─ saves/<gameId>/          # 存档备份（modules/10）
├─ fonts/                   # 用户字体库
└─ tools/                   # umu-launcher（zipapp）、winetricks 脚本等
```

Windows 便携模式：程序目录存在 `portable.txt` 时，上述所有目录改为程序目录下的 `UserData/`。

## 8. 关键流程总览

```
添加游戏 ──► GameDetector ──► 类型/主程序/线索
                │
                ├─► MetadataService（异步）──► 字段合并 ──► 媒体下载
                │
启动 ──► LaunchService.BuildPlan
           ├─ 解析有效配置（全局→运行器→Prefix→游戏→启动项）
           ├─ 前置任务：确保 umu/运行器/组件/Prefix 就绪（TaskQueue）
           ├─ 组装命令：包装器链 + 运行器命令 + 可执行文件 + 参数
           └─► IProcessLauncher ──► IProcessTracker ──► PlaytimeService（会话）
```

## 9. 安全考虑

- 启动命令以参数数组形式传给进程 API，不经过 shell；`%command%` 模板以类 shell 词法解析（支持引号、转义），解析后仍以数组执行；
- 下载的压缩包解压时防止路径穿越（拒绝 `..` 与绝对路径条目），符号链接仅允许指向解压根目录内部；
- 删除操作（游戏文件、Prefix）前校验目标路径位于预期根目录内或经用户显式确认，禁止删除 `$HOME`、`/` 等危险路径。
