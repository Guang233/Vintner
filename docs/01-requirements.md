# 01 软件需求规格说明书（SRS）

| 项 | 内容 |
|---|---|
| 产品名称 | Vintner |
| 文档版本 | 0.1（草案） |
| 状态 | 评审中 |
| 参考 | `REQUEST.md`（原始需求简述） |

## 1. 引言

### 1.1 目的

本文档定义 Vintner 的功能需求与非功能需求，作为架构设计、模块设计、开发与验收的依据。

### 1.2 范围

Vintner 是一个**以 Linux 为主、同时支持 Windows** 的桌面游戏管理器（游戏库 + 启动器 + 运行环境管理器），使用 C# + Avalonia 开发，开源发布。

- **做**：游戏库展示与管理；游戏安装与启动；Linux 上 Windows 游戏的转译运行（Proton / Wine）及其版本、Prefix、依赖、字体、区域设置管理；元数据自动获取与自定义；Steam 游戏导入；游玩时长统计与看板。
- **不做**：macOS 支持；游戏商店/购买；游戏下载分发（Steam 下载仍交给 Steam）；云存档服务端。
- **暂缓（TODO）**：Steam 以外的游戏平台（Heroic/Legendary、Lutris、GOG Galaxy、itch.io 等）的导入与启动。

### 1.3 定义与缩写

见文档索引的[术语表](README.md#术语表)。需求编号规则：`FR-<模块>-<序号>` 为功能需求，`NFR-<类别>-<序号>` 为非功能需求。

优先级：

- **P0**：首个可用版本（MVP）必须具备；
- **P1**：1.0 正式版应具备；
- **P2**：1.0 之后的增强。

## 2. 总体描述

### 2.1 产品背景

Linux 用户可以把非 Steam 游戏添加到 Steam 中启动，但存在：

- Steam 对非 Steam 游戏的展示简陋（无封面/简介等元数据），与 Steam 游戏观感割裂；
- 可配置项有限，Prefix、依赖、字体、转区等需借助 protontricks 等外部工具；
- 游玩时长等数据无法统一管理。

现有工具各有侧重：Cartridges 只是“启动壳”，Bottles 偏重环境管理，ProtonPlus 只管版本，galgame 管理器（多为 Windows 平台）擅长元数据与时长统计。Vintner 将这些能力统一到一个美观、开箱即用、同时**不黑箱**的工具中。

### 2.2 产品定位

> 添加游戏 → 点击启动。复杂的事情在后台自动完成，但每一步都对用户可见、可修改。

### 2.3 用户画像

| 用户 | 特征 | 核心诉求 |
|---|---|---|
| Linux 普通玩家 | 有 Windows 独占游戏，不熟悉 Wine | 开箱即用，添加即可玩 |
| Linux 进阶玩家 | 熟悉 Proton/Wine，习惯折腾 | 完全控制运行器版本、环境变量、Prefix |
| galgame 玩家（Linux/Windows） | 游戏多为日文、非 Steam、常需转区与 CJK 字体 | VNDB/Bangumi 元数据、转区、字体、游玩时长 |
| Windows 玩家 | 游戏散落各处 | 统一美观的游戏库与时长统计 |

### 2.4 运行环境

| 平台 | 要求 |
|---|---|
| Linux | x86_64，glibc 发行版，X11 或 Wayland；转译运行需要 Vulkan 驱动 |
| Windows | Windows 10 22H2 及以上 / Windows 11，x64 |

### 2.5 游戏类型与支持矩阵

| 游戏类型 | Linux | Windows | 启动方 | 说明 |
|---|---|---|---|---|
| 需转译游戏（Translated） | ✅ 核心 | — | Vintner（经由运行器） | 主要管理对象，目标开箱即用 |
| 原生游戏（Native） | ✅ | ✅ | Vintner | Linux：ELF/脚本/AppImage；Windows：exe |
| Steam 游戏（Steam） | ✅ | ✅ | Steam | 用户可选一键导入；启动交给 Steam，其余行为照常 |
| 其他平台游戏 | TODO | TODO | — | 暂不支持 |

### 2.6 约束

- C-1：技术栈固定为 C#（.NET）+ Avalonia。
- C-2：开源项目，**不得内置任何第三方 API 凭据**；需要凭据的服务由用户自行填写。
- C-3：不以 Flatpak 发布；但不得假设 Steam 一定是原生安装（需兼容 Flatpak/Snap 版 Steam 的目录）。
- C-4：不支持 macOS。
- C-5：界面多语言，所有用户可见文本必须可翻译。
- C-6：**不修改游戏目录里的文件**（不改 exe、不另存副本、不删游戏自带的文件），启动方式向 Steam 看齐。Proton 自身的问题（某个版本崩溃、读不到文件等）由用户换 Proton 版本解决，Vintner 不去绕过；Vintner 负责的是除此之外不再出现别的问题，例如选错运行器、工作目录或环境变量不对。见 [M05](modules/05-launch-and-tracking.md) §2.5。

### 2.7 假设与依赖

- 转译运行优先依赖 umu-launcher；未安装时由 Vintner 引导下载（见 M02）。
- Winetricks 由系统提供或由 Vintner 下载脚本。
- 元数据依赖外部服务的可用性与其使用条款。

## 3. 功能需求

### 3.1 游戏库（FR-LIB）— 详见 [M01](modules/01-library.md)

| 编号 | 需求 | 优先级 |
|---|---|---|
| FR-LIB-01 | 以网格（封面墙）/ 列表两种视图展示游戏，支持虚拟化滚动 | P0 |
| FR-LIB-02 | 游戏详情页：封面、背景图、Logo、标题、简介、开发商/发行商、发售日期、标签、游玩时长、最后游玩时间、启动按钮 | P0 |
| FR-LIB-03 | 搜索（标题、别名、拼音/罗马字可选）、排序（名称、最后游玩、总时长、添加时间、发售日期）、筛选（类型、状态、标签、是否已安装） | P0 |
| FR-LIB-04 | 手动添加游戏：选择可执行文件或游戏目录，自动判断游戏类型与运行方式 | P0 |
| FR-LIB-05 | 批量添加：扫描目录，识别其中的游戏 | P1 |
| FR-LIB-06 | 收藏、隐藏、评分、游玩状态（未开始/游玩中/已通关/已弃坑/搁置） | P0 |
| FR-LIB-07 | 标签与收藏夹（手动收藏夹 + 条件筛选的智能收藏夹） | P1 |
| FR-LIB-08 | 删除游戏：仅从库移除 / 同时删除 Prefix / 同时删除游戏文件（需二次确认） | P0 |
| FR-LIB-09 | 为游戏创建桌面快捷方式（Linux `.desktop`，Windows `.lnk`），通过 Vintner 启动以保证计时 | P1 |
| FR-LIB-10 | 命令行接口：`vintner launch <id>` 等，单实例转发 | P1 |
| FR-LIB-11 | 库数据导出/导入（备份与迁移） | P1 |
| FR-LIB-12 | 从 Steam 中已添加的“非 Steam 游戏”迁移到 Vintner（复用其 Prefix） | P1 |

### 3.2 游戏启动（FR-RUN）— 详见 [M05](modules/05-launch-and-tracking.md)

| 编号 | 需求 | 优先级 |
|---|---|---|
| FR-RUN-01 | 一键启动；启动过程中显示状态（准备环境/启动中/运行中） | P0 |
| FR-RUN-02 | 可靠识别游戏是否仍在运行（包括启动器拉起子进程后退出的情况） | P0 |
| FR-RUN-03 | 强制停止游戏（结束其全部进程） | P0 |
| FR-RUN-04 | 每个游戏可有多个启动项（如主程序、设置程序），一个为默认 | P1 |
| FR-RUN-05 | 启动日志：记录每次启动的最终命令行、环境变量与输出，可在界面查看 | P0 |
| FR-RUN-06 | 启动前/退出后脚本 | P2 |
| FR-RUN-07 | 防止同一游戏重复启动 | P0 |

### 3.3 自定义启动参数（FR-CFG）— 详见 [M05](modules/05-launch-and-tracking.md)

| 编号 | 需求 | 优先级 |
|---|---|---|
| FR-CFG-01 | 自定义命令行参数、工作目录 | P0 |
| FR-CFG-02 | 自定义环境变量 | P0 |
| FR-CFG-03 | 包装器：gamemode、MangoHud、gamescope（含参数）等，预置 + 自定义 | P1 |
| FR-CFG-04 | 兼容 Steam 的 `%command%` 启动选项写法 | P1 |
| FR-CFG-05 | 配置分层继承：全局默认 → 运行器 → Prefix → 游戏 → 启动项，任一层可覆盖 | P0 |
| FR-CFG-06 | 启动预览：在不启动的情况下显示最终将执行的命令和环境 | P1 |

### 3.4 运行器管理（FR-RNR）— 详见 [M02](modules/02-runners.md)

| 编号 | 需求 | 优先级 |
|---|---|---|
| FR-RNR-01 | 自动发现已安装的 Proton（Steam 官方 Proton、`compatibilitytools.d` 中的第三方 Proton） | P0 |
| FR-RNR-02 | 自动发现系统 Wine | P0 |
| FR-RNR-03 | 在线浏览、下载、安装、删除 Proton 版本（GE-Proton、Proton-CachyOS 等） | P0 |
| FR-RNR-04 | 在线下载 Wine 构建（Kron4ek 等） | P1 |
| FR-RNR-05 | 下载支持进度、断点续传、校验和验证 | P0 |
| FR-RNR-06 | 全局默认运行器；游戏可单独指定，或跟随“某系列最新版” | P0 |
| FR-RNR-07 | 删除前检查引用（哪些游戏/Prefix 在使用） | P0 |
| FR-RNR-08 | Wine 运行器的组件管理：DXVK、VKD3D-Proton、DXVK-NVAPI 的下载与安装到 Prefix | P1 |
| FR-RNR-09 | umu-launcher 检测、下载与更新 | P0 |
| FR-RNR-10 | 可选：将 Vintner 下载的 Proton 同步链接到 Steam 的 `compatibilitytools.d` | P2 |

### 3.5 Prefix 与运行环境（FR-PFX）— 详见 [M03](modules/03-prefix.md)

| 编号 | 需求 | 优先级 |
|---|---|---|
| FR-PFX-01 | 默认每个游戏一个独立 Prefix，首次启动时自动创建 | P0 |
| FR-PFX-02 | 可创建共享 Prefix，多个游戏共用 | P1 |
| FR-PFX-03 | Prefix 工具：winecfg、注册表编辑器、任务管理器、命令行、打开 `drive_c`、结束所有进程 | P0 |
| FR-PFX-04 | 依赖安装：通过 winetricks 安装运行库（vcrun、dotnet、d3dx9 等），记录已安装项 | P0 |
| FR-PFX-05 | 字体管理：Vintner 字体库，向 Prefix 安装/移除字体，配置字体替换 | P1 |
| FR-PFX-06 | 区域设置/转区：Linux 以指定 locale 运行；Windows 通过 Locale Emulator 等包装器 | P0 |
| FR-PFX-07 | DLL 覆盖、注册表项设置 | P1 |
| FR-PFX-08 | Prefix 根目录可自定义（如放到另一块硬盘） | P0 |
| FR-PFX-09 | 预设模板（如 “galgame”：日语区域 + CJK 字体 + 常用依赖），新游戏可应用模板 | P1 |
| FR-PFX-10 | Prefix 备份与恢复（快照） | P2 |

### 3.6 游戏安装（FR-INS）— 详见 [M04](modules/04-installation.md)

| 编号 | 需求 | 优先级 |
|---|---|---|
| FR-INS-01 | 在 Prefix 中运行安装程序（exe/msi），安装完成后识别游戏主程序 | P0 |
| FR-INS-02 | 解压压缩包安装（zip/7z/rar），正确处理日文等非 UTF-8 文件名编码 | P1 |
| FR-INS-03 | 光盘镜像（iso 等）挂载或解压后安装 | P2 |
| FR-INS-04 | 主程序识别：启发式排序 + 用户确认 | P0 |
| FR-INS-05 | Windows 平台上同样支持安装程序与压缩包流程 | P1 |

### 3.7 元数据（FR-META）— 详见 [M06](modules/06-metadata.md)

| 编号 | 需求 | 优先级 |
|---|---|---|
| FR-META-01 | 添加游戏后自动匹配并获取名称、封面、简介、开发商、发售日期、标签等 | P0 |
| FR-META-02 | 数据源：VNDB、Bangumi、Steam 商店、IGDB、SteamGridDB；插件化，可扩展 | P0（VNDB、Steam、SteamGridDB）/ P1（Bangumi、IGDB） |
| FR-META-03 | 匹配置信度不足时展示候选列表供用户选择；支持手动搜索与手动输入外部 ID | P0 |
| FR-META-04 | 需要凭据的数据源由用户在设置中填写，凭据安全存储 | P0 |
| FR-META-05 | 用户可编辑任何展示字段，编辑过的字段不会被自动刷新覆盖 | P0 |
| FR-META-06 | 自定义封面/背景/Logo/图标：本地文件或从 SteamGridDB 选择 | P0 |
| FR-META-07 | 元数据语言偏好（可独立于界面语言） | P1 |
| FR-META-08 | 成人内容（NSFW）图片的隐藏/模糊策略 | P1 |
| FR-META-09 | 批量刷新元数据 | P1 |

### 3.8 Steam 集成（FR-STM）— 详见 [M07](modules/07-steam.md)

| 编号 | 需求 | 优先级 |
|---|---|---|
| FR-STM-01 | 自动定位 Steam 安装（原生/Flatpak/Snap/Windows），支持多库目录 | P0 |
| FR-STM-02 | 一键列出已安装 Steam 游戏，勾选导入；可一键移除全部已导入 Steam 游戏 | P0 |
| FR-STM-03 | 过滤非游戏条目（Proton、Steam Linux Runtime、运行库等） | P0 |
| FR-STM-04 | 通过 Steam 启动，Vintner 仍追踪运行状态与时长 | P0 |
| FR-STM-05 | 读取 Steam 记录的游玩时长；游玩时长口径可选（Vintner / Steam / 两者） | P1 |
| FR-STM-06 | 同步：Steam 中卸载的游戏在库中标记为未安装 | P1 |

### 3.9 游玩时长统计（FR-PT）— 详见 [M08](modules/08-playtime.md)

| 编号 | 需求 | 优先级 |
|---|---|---|
| FR-PT-01 | 以会话为单位记录每次游玩的开始、结束、时长 | P0 |
| FR-PT-02 | Vintner 异常退出或重启后可恢复/重新接管进行中的会话 | P0 |
| FR-PT-03 | 手动添加、编辑、删除会话 | P1 |
| FR-PT-04 | 数据看板：总时长、日/周/月趋势、日历热力图、排行、时段分布、单游戏时间线 | P1 |
| FR-PT-05 | Steam 游戏时长口径用户可选（全局与单游戏） | P1 |
| FR-PT-06 | 导出统计数据（CSV/JSON） | P2 |

### 3.10 存档备份（FR-SAVE）— 详见 [M10](modules/10-saves.md)

| 编号 | 需求 | 优先级 |
|---|---|---|
| FR-SAVE-01 | 根据游戏运行期间变化的文件找出可能的存档位置，由用户确认；也可手动添加 | P1 |
| FR-SAVE-02 | 玩完后自动备份已确认的位置，自动备份只保留最近若干份 | P1 |
| FR-SAVE-03 | 手动备份、恢复、删除、导入；恢复之前先备份当前存档 | P1 |

### 3.11 设置与通用（FR-GEN）

| 编号 | 需求 | 优先级 |
|---|---|---|
| FR-GEN-01 | 界面语言切换（默认跟随系统） | P0 |
| FR-GEN-02 | 主题：浅色/深色/跟随系统 | P0 |
| FR-GEN-03 | 数据目录、Prefix 根目录、运行器目录可配置 | P0 |
| FR-GEN-04 | 网络设置：代理、GitHub Token（可选，用于提高 API 限额） | P1 |
| FR-GEN-05 | 首次启动向导：语言、Steam 检测、默认运行器下载、元数据凭据（可跳过） | P1 |
| FR-GEN-06 | Windows 便携模式（程序目录下存在标记文件时数据存放于程序目录） | P2 |

## 4. 非功能需求

| 编号 | 类别 | 需求 |
|---|---|---|
| NFR-PERF-01 | 性能 | 库中 5000 个游戏时，冷启动至可交互 ≤ 2 s（SSD），滚动保持流畅 |
| NFR-PERF-02 | 性能 | 进程追踪的 CPU 占用可忽略（轮询间隔 ≥ 1 s，单次扫描 ≤ 10 ms 量级） |
| NFR-PERF-03 | 性能 | 封面使用本地缩略图缓存，网络图片异步加载 |
| NFR-REL-01 | 可靠性 | 任何时刻崩溃不得导致库数据损坏（SQLite WAL + 事务） |
| NFR-REL-02 | 可靠性 | 时长记录在 Vintner 崩溃时最多丢失 1 个心跳周期（默认 60 s） |
| NFR-REL-03 | 可靠性 | 下载/解压过程可中断，中断后无残留半成品被识别为可用版本 |
| NFR-SEC-01 | 安全 | API 凭据存入系统密钥环（Linux Secret Service / Windows DPAPI），不可用时退化为仅当前用户可读的文件并提示 |
| NFR-SEC-02 | 安全 | 下载的运行器/组件在有校验文件时必须校验 |
| NFR-SEC-03 | 安全 | 不以 shell 方式拼接执行用户参数（除非用户显式启用“通过 shell 执行”） |
| NFR-PRIV-01 | 隐私 | 无遥测；仅向用户启用的服务发起网络请求 |
| NFR-I18N-01 | 国际化 | 所有界面文本可翻译；日期、数字、时长按区域格式化；CJK 字体正确回退 |
| NFR-COMP-01 | 兼容性 | 兼容 X11/Wayland；兼容原生/Flatpak/Snap 版 Steam |
| NFR-MAINT-01 | 可维护性 | 平台相关代码隔离在平台层；核心业务逻辑单元测试覆盖率 ≥ 70% |
| NFR-MAINT-02 | 可维护性 | 运行器下载源、元数据源以“提供者”形式扩展，新增来源不修改核心逻辑 |
| NFR-TRANS-01 | 透明性 | 后台自动执行的操作（创建 Prefix、安装依赖、下载）均有可查看的日志与状态 |
| NFR-A11Y-01 | 可访问性 | 支持键盘导航；关键控件有可读的自动化名称 |

## 5. 典型用例

### UC-01 Linux 上添加并运行一个 Windows 游戏（核心流程）

1. 用户点击“添加游戏”，选择 `Game.exe`；
2. Vintner 识别为 PE 文件 → 类型 `Translated`；使用默认运行器（如最新 GE-Proton）与默认模板；
3. 后台匹配元数据，展示封面与名称（置信度不足时提示用户确认）；
4. 用户点击“启动”；
5. Vintner 检查运行器、umu 是否就绪（未就绪则下载）→ 创建 Prefix → 应用模板（区域、字体、依赖）→ 启动；
6. 追踪进程，游戏完全退出后记录会话。

### UC-02 安装一个带安装程序的 galgame

1. 用户选择“从安装程序安装”，选择 `setup.exe`，选择模板 “galgame”；
2. Vintner 创建 Prefix 并应用日语区域，运行安装程序；
3. 安装程序退出后，Vintner 对比安装前后文件变化与快捷方式，列出候选主程序；
4. 用户确认主程序 → 进入元数据匹配（VNDB/Bangumi 优先）。

### UC-03 一键导入 Steam 游戏

1. 用户在“Steam”页点击“导入”，Vintner 列出已安装游戏（已过滤工具类条目）；
2. 用户勾选后导入；元数据由 Steam 商店与 SteamGridDB 提供；
3. 启动时调用 Steam，Vintner 识别游戏进程并计时。

### UC-04 查看游玩统计

1. 用户打开“统计”页，查看本周时长、日历热力图、各游戏排行；
2. 对 Steam 游戏，可切换显示 Vintner 统计或 Steam 统计。

## 6. 验收标准（摘要）

- 每条 P0 需求在对应模块文档中有实现方案与测试要点；
- UC-01 ~ UC-04 在 Arch 系（CachyOS）、Ubuntu LTS、Fedora 以及 Windows 11 上手工验收通过；
- 时长统计：对“启动器拉起主程序后自身退出”的游戏，统计误差 ≤ 心跳周期。
