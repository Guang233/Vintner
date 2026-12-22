# 05 路线图与里程碑

里程碑按“每一步都能端到端使用”划分。时间规划由维护者根据人力另定。

## M0 基础框架 ✅（2026-12-05 完成）

- 工程拆分（src/tests）、DI/Hosting、日志、设置、SQLite + EF Core 迁移；
- 平台抽象骨架、目录约定（XDG / LOCALAPPDATA）；
- 任务队列与任务面板；
- 本地化基础设施（resx、运行时切换、CJK 字体回退）；
- 接入 SukiUI（移除 Fluent2；2026-12 已改为完全自有的主题），按 [UI 设计](06-ui-design.md) 搭建窗口、侧边导航、主题与强调色；
- CI。

**交付**：可启动的空壳应用，切换语言/主题，任务面板可运行演示任务。

## ~~M0.5 UI 可运行原型~~（已取消）

维护者决定不做假数据原型：各里程碑直接实现真实功能与界面，维护者看到实际效果后再调整 UI。
界面验证使用无头渲染截图（`tests/Vintner.UI.Tests`，CI 产物 `screenshots`）。

> 开发方式：各里程碑先完成后端服务，再按 [UI 设计](06-ui-design.md) 实现对应页面，前后端以 ViewModel 为边界；1.0 前统一打磨。

## M1 游戏库 + 原生游戏 + 计时（MVP 核心）✅（2026-12-05 完成）

- FR-LIB-01/02/03/04/06/08；
- 类型识别、主程序识别（M01）；
- 启动管线（不含运行器）、配置继承、启动日志（M05）；
- Linux cgroup/标记扫描追踪、Windows Job Object 追踪；
- 会话记录、心跳、崩溃恢复（M08 §1）。

**交付**：在 Linux 与 Windows 上添加原生游戏、启动、准确计时。

实现说明与遗留：

- 游戏库网格/列表、搜索（忽略大小写/全半角/假名类型）、筛选、排序；详情页（概览/会话/启动设置/日志）；添加确认对话框；移除（可选删除文件，带安全检查）。
- 转译游戏（Windows 可执行文件）可以加入游戏库，但在 M2 之前不能启动（提示需要运行器）。
- 封面为按标题生成的占位渐变，M3 接入元数据后替换。
- 全局启动设置的 UI 暂只提供命令模板与附加参数；环境变量等在游戏/配置档层级编辑。
- Windows 端不重定向游戏的 stdout/stderr，启动日志只包含 Vintner 自身记录。
- Windows 追踪（Job Object、提权回退）仅在 CI 的 Windows 集成测试中验证，尚未经真机手测。

## M2 转译运行（Linux 核心能力）✅（2026-12-05 完成）

- 运行器发现、GE-Proton/Proton-CachyOS 下载安装、umu 管理（M02）；
- Prefix 生命周期、默认独立 Prefix、Prefix 工具（M03）；
- winetricks 依赖安装、区域设置（Linux）；
- 包装器（gamemode、MangoHud、gamescope）与 `%command%`。

**交付**：UC-01 在 Linux 上完整可用。（**MVP = M0 + M1 + M2 + M3 中的 P0 项**）

实现说明与遗留（详见 [M02 §10](modules/02-runners.md) 与 [M03 §12](modules/03-prefix.md)）：

- “运行环境”页：已安装运行器、默认运行器、下载（GE-Proton、Proton-CachyOS、Kron4ek Wine/Wine-Proton）、Prefix 列表与共享 Prefix、工具状态（umu、winetricks、python3、gamemode、MangoHud、gamescope）；
- 游戏详情新增“运行环境”标签：Prefix 与运行器选择、Prefix 工具、winetricks、区域设置、包装器；
- 包装器顺序：`gamescope [参数] -- gamemoderun mangohud <命令>`，再套用 `%command%` 模板；
- 转译游戏的启动超时为 10 分钟（首次运行要创建 Prefix，umu 还要下载运行时）；
- 已用真实 GE-Proton（直接调用模式）验证 Prefix 创建与程序运行；umu 模式只验证了命令与环境变量的构造（本机未安装 umu）；
- 移到后续：组件（DXVK 等）、模板与字体（M5）、运行器更新检查、umu-database 查询。

## M3 元数据 ✅（2026-12-05 完成）

- VNDB、Steam 商店、SteamGridDB 提供者；凭据安全存储；
- 规范化、打分、候选确认、字段合并与锁定（M06）；
- 封面选择器、NSFW 策略。

**交付**：添加游戏后自动出现封面与信息；用户可编辑任何字段。

实现说明（详见 [M06 §9](modules/06-metadata.md)）：VNDB、Bangumi、Steam 商店、SteamGridDB；自动匹配、待确认/未找到提示、手动匹配（支持粘贴链接）、刷新、解除关联、封面/背景/Logo 选择器（含本地文件）、字段锁定、NSFW 模糊/隐藏、凭据安全存储（Secret Service / DPAPI）。IGDB 与批量刷新的更多选项留待后续。

## M4 Steam 集成 ✅（2026-12-05 完成）

- Steam 定位、扫描、过滤、一键导入/移除/同步（M07）；
- Steam 启动与追踪；
- Steam 时长读取、快照差分、三种口径（M08 §3）。

**交付**：UC-03 可用。

实现说明（详见 [M07 §8](modules/07-steam.md)）：原生/Flatpak/Snap/Windows 定位与自定义目录；`appinfo.vdf`（v27–v29）类型判断与本地化名称；本地库图片（新旧目录结构、语言后缀）；导入/全部移除/启动时同步（未安装标记、可选自动导入）；`steam://rungameid` 启动，Linux 以 `reaper` 进程、Windows 以注册表 `Running` 追踪，可取消等待；`localconfig.vdf` 时长快照与差分推算会话；单游戏/全局口径。Steam Web API、`userdata/<id>/config/grid` 自定义封面与外部启动检测（§5.3）留待后续。

## M5 安装与 galgame 特化 ✅（2026-12-06 完成）

- 安装程序流程与快照差分、压缩包（编码检测）（M04）；
- 字体库与字体替换、Prefix 模板（Galgame）；
- Windows 转区包装器（Locale Emulator）；
- Bangumi、IGDB 提供者；
- 从 Steam 非 Steam 游戏迁移。

**交付**：UC-02 可用。

实现说明（详见 [M03 §12](modules/03-prefix.md)、[M04 §7](modules/04-installation.md)、[M01 §6](modules/01-library.md)）：

- **安装**：安装程序（exe/msi）在新建或已有 Prefix 中运行，结束后用快照差分找出主程序；
- **压缩包**：支持 zip/7z/rar 与分卷，自动检测 Shift-JIS/GBK/Big5 文件名编码，可预览并手动切换，支持加密包；
- **字体**：系统字体与 Vintner 字体库（导入）中的 CJK 字体，按地区自动选择或手动指定；
- **模板**：内置默认、Galgame（日文）、Galgame（中文汉化版）、老游戏四种；视觉小说添加后自动应用 Galgame 模板，可在设置中关闭。用户自定义模板在 M6 补上（M03 §4.1）；
- **Windows**：Locale Emulator 包装器；
- **迁移**：Steam 非 Steam 游戏可迁移，复用 compatdata Prefix 与 grid 封面。

Bangumi 已在 M3 完成。留待后续：

- IGDB（需要用户自行申请 Twitch 凭据）；
- 光盘镜像（P2）；
- 安装到 Prefix 外的盘符映射（M04 §3.2）；
- 将 compatdata 复制为 Vintner 自有 Prefix（目前只支持复用）；
- 一键下载 Noto CJK 字体。

## M6 1.0 打磨（进行中）

- 数据看板（M08 §4）✅ 见 [M08 §4.3](modules/08-playtime.md)；
- 收藏夹/智能收藏夹 ✅（[M01 §3](modules/01-library.md)）、批量添加 ✅（M01 §2.1）、快捷方式 ✅、命令行与单实例 ✅（M01 §5.3）；
- Wine 运行器与组件管理（DXVK/VKD3D-Proton）✅ 见 [M02 §8](modules/02-runners.md)；
- 光盘镜像安装 ✅ 见 [M04 §5](modules/04-installation.md)；
- 存档备份 ✅ 见 [M10](modules/10-saves.md)；
- 安装程序要求重启时自动模拟重启 ✅ 见 [M04 §3.3](modules/04-installation.md)；
- 运行器检查更新与清理旧版本 ✅ 见 [M02 §5](modules/02-runners.md)；
- 自定义 Prefix 目录与运行器目录 ✅ 见 [M03 §12](modules/03-prefix.md)；手动添加、修改、删除游玩记录 ✅ 见 [M08 §1.4](modules/08-playtime.md)；
- 网络代理 ✅ 见 [架构 §6.5](02-architecture.md)；控件的自动化名称 ✅ 见 [UI 设计 §7](06-ui-design.md)；
- 打包（AppImage、AUR、Windows 安装程序与便携版）、README 与 GPL-3.0-or-later 许可证 ✅ 见 [packaging](../packaging/README.md)；
- 自定义 Prefix 模板 ✅ 见 [M03 §4.1](modules/03-prefix.md)；
- 首次启动向导 ✅ 见 [UI 设计 §4.12](06-ui-design.md)；导入导出 ✅ 见 [M01 §7](modules/01-library.md)；
- 界面重新设计（进行中）：视觉语言“液滴 + 浮岛”已在 Figma 定稿（[UI 设计 §2](06-ui-design.md)），按 §10 先实现设计变量与弹簧动效，再逐个替换组件与页面；同时去掉字符串与代码中用“·”拼接的文字；
- zh-Hans、ja 翻译完成，接入 Weblate；
- 兼容性矩阵全量测试，发布 1.0。

## 1.0 之后（P2 / TODO）

| 项 | 说明 |
|---|---|
| 其他游戏平台 | Heroic（Epic/GOG/Amazon）、Lutris、itch.io、GOG Galaxy（Windows）库的导入与启动 |
| 外部启动检测 | 对非 Steam 游戏按安装目录匹配 |
| 前台时长 | 仅统计窗口处于前台的时间（Windows 可行；Linux Wayland 下无通用方案，需调研） |
| IGDB 元数据 | 需用户自行填写 Twitch 凭据 |
| Prefix 快照/备份 | M03 §11 |
| 更多元数据源 | DLsite、ErogameScape、PCGamingWiki |
| 大屏/手柄模式 | 手柄导航的全屏界面 |
| 拼音/罗马字搜索 | M01 §3 |
| RTL 语言正式支持 | M09 §4 |

## 风险与对策

| 风险 | 影响 | 对策 |
|---|---|---|
| Steam/Proton/umu 文件格式与行为变化 | 发现、追踪失效 | 数据驱动的规则 + 多重兜底 + 兼容性测试 |
| 元数据接口限流或变更（尤其非官方接口） | 匹配失败 | 缓存、限流、提供者隔离，单个失效不影响整体 |
| 进程追踪在特殊环境下失效（无 systemd、容器清空环境） | 计时不准 | 多种追踪方式，日志标注所用方式，提供手动修正会话 |
| locale/字体等需 root 或外部资源 | 转区失败 | 清晰的可修复提示，不自动执行特权操作 |
| 单人维护工作量大 | 进度延迟 | 严格按里程碑交付，P2 项开放给社区贡献 |
