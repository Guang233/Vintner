# M02 运行器管理（Proton / Wine）

对应需求：FR-RNR-*  ｜ 仅 Linux

## 1. 概念

| 运行器类型 | 运行方式 | 自带 DXVK/VKD3D | 适用 |
|---|---|---|---|
| Proton | 经 umu-launcher 在 Steam Linux Runtime 容器中运行（推荐），或直接调用 `proton` 脚本（回退） | 是 | 默认选择，兼容性最好 |
| Wine | 直接调用运行器的 `bin/wine` | 否，需按需安装组件 | 部分老游戏/galgame 在纯 Wine 下更稳定；用户偏好 |

Prefix 与运行器**类型**绑定（Proton Prefix 与 Wine Prefix 结构不同，混用易损坏），同类型内可切换版本。

## 2. 运行器发现

运行器 Id 形如 `<type>:<origin>:<目录名>`（如 `proton:managed:GE-Proton11-16`、`proton:steam:GE-Proton10-34`），系统 Wine 固定为 `wine:system`；同一目录经符号链接出现多次时按真实路径去重，托管来源优先。运行器不入库：每次扫描得到，自定义目录保存在设置（`Runners.CustomPaths`）中。

每次启动应用及打开运行器页面时扫描（结果缓存，文件系统变化时刷新）：

| 来源 | 位置 | 识别方式 |
|---|---|---|
| Steam 官方 Proton | `<每个 Steam 库>/steamapps/common/Proton*/` | 目录内存在 `proton` 脚本与 `version` 文件 |
| Steam 第三方兼容工具 | `<SteamRoot>/compatibilitytools.d/*/` | `compatibilitytool.vdf`（读取 `display_name`）+ `proton` |
| 系统级兼容工具 | `/usr/share/steam/compatibilitytools.d/`、`/usr/local/share/steam/compatibilitytools.d/` | 同上（发行版打包的 proton-ge-custom 等） |
| Vintner 托管 | `<data>/runners/proton/`、`<data>/runners/wine/`（目录可更改，见 [M03 §12](03-prefix.md)） | 安装完成标记文件 `.vintner-installed` |
| 系统 Wine | `PATH` 中的 `wine`（`wine --version`） | Id 固定为 `wine:system` |
| 用户自定义 | 用户指定的任意目录 | 按类型校验结构 |

`<SteamRoot>` 的定位见 [M07](07-steam.md)。Flatpak 版 Steam 的 `compatibilitytools.d` 也需扫描。

Proton 目录里的 `version` 文件（`<时间戳> <名称>`，如 `1787951532 GE-Proton11-6`）给出它实际装的版本，排序和日志都用这个名称，目录名只用于 Id。ProtonPlus 等工具会维护一个自动更新的 `Proton-GE Latest` 目录，目录名里没有数字，只看目录名时它会排在最旧的位置，自动选择的默认运行器就落到旧版本上（实测因此选中 GE-Proton10-34，而不是 `Proton-GE Latest` 里的 GE-Proton11-6）。没有 `version` 文件时才用目录名。系列先按目录名识别，识别不出时再看 `version` 里的名称。

非 Proton 的 Steam 兼容工具（如 Steam Linux Runtime、Boxtron）通过 `compatibilitytool.vdf`/`toolmanifest.vdf` 识别后排除。

## 3. 下载源（数据驱动）

下载源定义在 `src/Vintner.Core/Runners/runner-sources.json`（嵌入程序集）中，可在不改代码的情况下增加来源（参考 ProtonPlus 的做法）。实际格式（M2 实现）：

```jsonc
{
  "id": "proton-cachyos",
  "type": "Proton",
  "family": "Proton-CachyOS",
  "repo": "CachyOS/proton-cachyos",
  "tagPattern": "^cachyos-.*-slr$",          // 只列出匹配的 tag（同一仓库可拆成多个来源，如 Kron4ek 的 Wine 与 Wine-Proton）
  "variants": [
    { "id": "x86_64_v3", "assetPattern": "-x86_64_v3\\.tar\\.xz$", "requires": "x86-64-v3" },
    { "id": "x86_64", "assetPattern": "-x86_64\\.tar\\.xz$" }
  ],
  "checksum": { "algorithm": "sha512", "sidecarSuffix": ".sha512sum" }   // 或 { "algorithm": "sha256", "listAsset": "sha256sums.txt" }
}
```

`sidecarSuffix` 先按“去掉扩展名的文件名 + 后缀”查找（`GE-Proton11-16-x86_64.sha512sum`），找不到再按“完整文件名 + 后缀”（`proton-rtsp-….tar.gz.sha512sum`）。预发布（如 CachyOS 的 nightly）不列出。最初设计稿如下（保留供参考）：

```jsonc
{
  "id": "ge-proton",
  "type": "Proton",                  // Proton | Wine | Component:DXVK | ...
  "family": "GE-Proton",
  "provider": "github-releases",
  "repo": "GloriousEggroll/proton-ge-custom",
  "assetPattern": "^GE-Proton.*\\.tar\\.gz$",
  "checksumPattern": "^GE-Proton.*\\.sha512sum$",   // 可空
  "variants": [],                    // 如 x86-64-v3 变体
  "versionPattern": "^GE-Proton(?<major>\\d+)-(?<minor>\\d+)$",
  "installDirName": "{tag}",
  "deprecated": false
}
```

内置来源（首批）：

| 来源 | 类型 | 仓库 | 说明 |
|---|---|---|---|
| GE-Proton | Proton | `GloriousEggroll/proton-ge-custom` | 默认推荐 |
| Proton-CachyOS | Proton | `CachyOS/proton-cachyos` | 有 x86-64-v3 变体，按 CPU 能力推荐 |
| DW-Proton | Proton | `dawn-winery/dwproton-mirror` | Dawn Winery 的分支，附带额外游戏修复 |
| Proton-Wineland | Proton | `nanomatters/proton-cachyos` | 默认启用原生 Wayland；x86-64-v3 / x86-64 / wow64 变体；旧版 tag 为 `cachyos-wineland-*` |
| Proton-EM | Proton | `BananaWorks07/Proton` | FSR 4、HDR、Wine Wayland 改进 |
| Proton-RTSP | Proton | `SpookySkeletons/proton-rtsp` | VRChat 用的 RTSP / 媒体播放补丁；旧版 tag 为 `GE-Proton*-rtsp*` |
| Proton-Anime | Proton | `MrLGamer/proton-anime` | GE-Proton 分支，修复二次元抽卡游戏及其启动器 |
| WE-Proton | Proton | `SHORiN-KiWATA/we-proton` | 修复腾讯 WeGame 的下载、窗口、黑屏问题 |
| Proton-HEVC | Proton | `changeforan/zzz-cloud-hevc` | 实验性：Direct3D 11 硬件 HEVC 解码（云游戏客户端） |
| Kron4ek Wine | Wine | `Kron4ek/Wine-Builds` | vanilla / staging / staging-tkg / wow64 多种变体 |
| Wine-GE（已停止维护） | Wine | `GloriousEggroll/wine-ge-custom` | 仅供旧配置兼容，标记 deprecated |
| DXVK | 组件 | `doitsujin/dxvk` | Wine Prefix 用 |
| VKD3D-Proton | 组件 | `HansKristian-Work/vkd3d-proton` | Wine Prefix 用 |
| DXVK-NVAPI | 组件 | `jp7677/dxvk-nvapi` | NVIDIA DLSS 等 |
| umu-launcher | 工具 | `Open-Wine-Components/umu-launcher` | zipapp 版本 |

Proton 分支列表参考 ProtonPlus（2026-12）。未收录的：Proton-Tkg 只发布在 GitHub Actions 的构建产物里，需要经过第三方 nightly.link 下载，不是正式 Release；Luxtorpeda、Boxtron、Roberta、Rosemary 是用原生引擎 / DOSBox / ScummVM / macOS 兼容层运行游戏的 Steam 兼容工具，不能运行 Windows 游戏；aarch64 / arm64 变体不收录。每个来源在下载页显示一句说明（`Source.<id>.Description`）和仓库链接。安装后的家族名（用于“最新的 X”）按目录名识别，旧命名（如 `GE-Proton10-33-rtsp24-1`）也能归到正确的家族。

变体推荐：x86-64-v3 判断依据为 CPU 同时支持 AVX2、BMI1/2、FMA、MOVBE 等（.NET 硬件内在函数检测）。

### 3.1 GitHub API 使用

- 列表：`GET /repos/{repo}/releases?per_page=30`，带 `If-None-Match`（ETag）缓存到 `<cache>/github/`，304 不计入限额；
- 未认证限额为每小时 60 次；用户可在设置中填写 GitHub Token 提升限额；
- 资源下载走 `browser_download_url`，不占用 API 限额。

## 4. 安装流程

```
选择版本 → 下载到 <cache>/downloads/<file>.part（支持 Range 断点续传）
        → 校验（有 checksum 文件时必须通过；没有时用 GitHub 为资源记录的 SHA-256 digest）
        → 解压到 <data>/runners/<type>/.staging-<name>/
        → 结构校验（Proton：proton 脚本；Wine：bin/wine）
        → 原子重命名为 <data>/runners/<type>/<name>/
        → 写入 .vintner-installed 标记 → 登记 Runner
```

- 解压：`System.Formats.Tar` 处理 tar 本体，gz 用 `GZipStream`，xz/zst 用 SharpCompress（或 ZstdSharp）解压流；必须保留符号链接与可执行权限；如遇不支持的格式回退到系统 `tar`；
- 解压安全：拒绝路径穿越条目；
- 应用启动时清理残留的 `.staging-*` 与超过 7 天的 `.part` 文件；
- 全程作为 `TaskQueue` 任务，持有 `runner:<name>` 锁。

## 5. 删除与更新

- 删除前查询引用（`RunnerRemovalService`）：`exact:` 引用该运行器的 Prefix 和默认运行器设置会列在确认框里。删除后，它们改为 `latest:<同系列>`；没有同系列的其他版本时改为 `default`。`latest:`/`default` 引用自动重新解析；
- 有游戏正在用该运行器运行时拒绝删除；
- Steam/System 来源的运行器不可在 Vintner 中删除；
- 可选（FR-RNR-10）：将托管的 Proton 以符号链接方式暴露到 `<SteamRoot>/compatibilitytools.d/`，让 Steam 也能使用。

### 5.1 检查更新

- `RunnerUpdateService` 在启动 10 秒后检查一次，之后每 24 小时一次；“运行环境 → 工具”中可以关闭，“运行器”页可以手动检查。
- 只查询已安装的系列，图形组件同样检查。来源按安装标记识别，没有标记的（Steam 目录、自定义目录）按系列识别。
- 只由发行版软件包提供的系列不提示，由包管理器更新。
- 版本只比较数字部分，忽略目录名中的 CPU 后缀。最新版本必须有当前变体的文件，刚发布还没上传完的版本不会提示。
- 只提示，不自动安装。每个新版本只弹出一次提示（`AnnouncedUpdates`），“运行器”页的“可更新”列表一直显示到安装为止。
- 新版本装在旧版本旁边。Steam 目录中的旧版本不会被改动，新版本下载到 Vintner 自己的目录。
- 某个项目查询失败时记录日志，其他项目照常比较；手动检查时会提示失败。

### 5.2 清理旧版本

- 只列出 Vintner 下载的、同一来源同一变体中已有更新版本的运行器，以及同类组件的旧版本；
- 被 Prefix 或默认运行器用 `exact:` 指定的版本不列出；
- 显示占用空间，用户勾选并确认后才删除，不会自动清理。

## 6. 版本排序与引用解析

- 每个来源提供 `versionPattern`，提取数字段生成可比较的版本键；无法解析时按发布时间排序；
- `latest:<Family>` 解析为该系列已安装的最高版本；若无已安装版本，启动前自动下载远端最新版（需用户在设置中允许自动下载，否则提示）；
- `default` 解析为全局默认运行器引用（再递归解析）。
- 全局默认没有设置时自动选择：与首次启动向导的推荐一致，CachyOS 上先选 Proton-CachyOS，其他系统先选 GE-Proton；然后是两者中的另一个，再是其他 Proton，最后是 Wine。同一系列取最高版本，不选 Experimental。

## 7. 运行方式细节

### 7.1 Proton + umu（默认）

| 环境变量 | 值 |
|---|---|
| `WINEPREFIX` | Prefix 目录 |
| `PROTONPATH` | 运行器目录 |
| `GAMEID` | umu 游戏 ID（见下） |
| `STORE` | 可选，`steam`/`gog`/`egs` 等，配合 GAMEID 查询修复 |
| `PROTON_VERB` | 默认 `waitforexitandrun` |

命令：`umu-run <exe> <args...>`

**GAMEID 的确定**：umu 通过 GAMEID 应用 umu-protonfixes 中针对具体游戏的修复。

1. 线索中有 Steam AppID → `umu-<appid>`；
2. 否则查询 umu-database（按标题与商店查询，结果缓存）；
3. 都没有 → 使用 umu 文档规定的默认值；
4. 用户可在游戏设置中手动填写。

**首次运行**：umu 会下载 Steam Linux Runtime（数百 MB）。Vintner 将其作为“准备运行环境”任务展示，转发 umu 输出到任务日志。

**M6 实现（开箱即用）**：
- 之前只有在引导中下载运行器时才会顺带安装 umu。用户已经有 Proton（比如 Steam 里装的 GE-Proton）时，umu 从来不会被装上，所有游戏都走 §7.2 的直接调用。
- 现在每次通过 Proton 启动游戏前，`UmuSetup` 都会检查（“使用 umu”设置开启时）：umu 没装，或者该运行器所需运行时的就绪标记 `<data>/tools/umu-runtime/<appid>.ready` 不存在，就先运行一个可见的后台任务“准备 Steam 运行环境（umu）”：
  1. umu 没装时，下载 umu 的 zipapp；
  2. 运行 `UMU_NO_PROTON=1 PROTONPATH=<运行器> umu-run true`。这会下载或更新运行器所需的 Steam Linux Runtime（由 `toolmanifest.vdf` 的 `require_tool_appid` 决定，如 1628350 = sniper），并启动一次容器，不碰任何 Prefix；
  3. 成功后写入就绪标记。
- 首次约 800 MB。启动时提示用户正在准备，准备完成后游戏自动启动。准备失败时提示原因，游戏照常不经 umu 启动。同一运行时的准备进行中时，再次点击启动会等待同一个任务。
- **为什么要默认用 umu**（实测）：系统没有生成 `ja_JP.UTF-8` 时，直接调用 Proton 的日文游戏对话框是乱码；经 umu 运行时，容器内的 pressure-vessel 会生成缺失的 locale（日志中有 `pv-locale-gen: Missing locale ja_JP.UTF-8`），同一游戏显示正常的日文。因此使用 umu 时不再提示缺少 locale（modules/05 §2.5）。
- 由直接调用 Proton 创建的 Prefix（含真实的 `pfx/` 目录）可以直接改用 umu：umu 只在 `pfx` 不是目录时才创建指向自身的链接。

### 7.2 Proton 直接调用（回退）

umu 不可用且用户拒绝下载时使用：

```
STEAM_COMPAT_DATA_PATH=<prefix 目录>
STEAM_COMPAT_CLIENT_INSTALL_PATH=<SteamRoot 或空目录>
<proton>/proton waitforexitandrun <exe> <args...>
```

同时设置 `SteamAppId=0`、`SteamGameId=0`：GE-Proton 等带 protonfixes 的版本在没有游戏 Id 时会从 `STEAM_COMPAT_DATA_PATH` 中提取数字，提取失败直接崩溃（M2 实测发现）。

此模式不在运行时容器中执行，兼容性可能下降，界面明确提示（启动日志中注明 “Proton without umu”）。

### 7.3 Wine

```
WINEPREFIX=<prefix>  WINEARCH=win64  WINEDEBUG=-all（可配置）
<runner>/bin/wine <exe> <args...>
```

- 同时设置 `WINESERVER=<runner>/bin/wineserver`，保证 Prefix 工具使用同一版本的 wineserver；
- 同步原语（esync/fsync/ntsync）按运行器能力与内核能力提供开关。

### 7.4 常用运行器选项（可视化开关，映射到环境变量）

| 选项 | Proton | Wine |
|---|---|---|
| 日志 | `PROTON_LOG=1` | `WINEDEBUG` 级别 |
| 使用 WineD3D（OpenGL） | `PROTON_USE_WINED3D=1` | 不安装 DXVK |
| NVAPI | `PROTON_ENABLE_NVAPI=1` | 安装 DXVK-NVAPI |
| Wayland 原生驱动 | 支持的分支提供的变量（如 GE-Proton 的 `PROTON_ENABLE_WAYLAND=1`） | `DISPLAY=` 置空 + 注册表驱动设置 |
| 禁用 fsync/esync | `PROTON_NO_FSYNC=1` / `PROTON_NO_ESYNC=1` | 对应变量 |

选项表也在数据文件中维护，不同系列/版本可声明支持的选项。

## 8. 组件管理（Wine Prefix）

DXVK / VKD3D-Proton / DXVK-NVAPI 的安装方式：

1. 下载并解压到 `<data>/components/<type>/<version>/`（与运行器相同流程）；
2. 安装到 Prefix：将 `x64/` 下的 DLL 复制到 `drive_c/windows/system32/`，`x32/`（或 `x86/`）下的 DLL 复制到 `drive_c/windows/syswow64/`；
3. 在 Prefix 注册表 `HKCU\Software\Wine\DllOverrides` 中将对应 DLL 设为 `native`（DXVK：`d3d8/d3d9/d3d10core/d3d11/dxgi`；VKD3D-Proton：`d3d12/d3d12core`）；
4. 记录 `PrefixComponent`；
5. 卸载：删除覆盖项后执行 `wineboot -u` 恢复内置 DLL。

切换组件版本 = 卸载旧版 + 安装新版，作为一个任务原子执行。

**M6 实现**

- **下载**：
  - DXVK、VKD3D-Proton、DXVK-NVAPI 作为带 `component` 字段的来源写在 `runner-sources.json` 中，出现在“运行环境 → 下载”里，与运行器共用下载与解压流程；
  - 这三个项目都不发布校验文件，改用 GitHub API 返回的资源 `digest`（`sha256:…`，2025 年中以后上传的文件都有）校验；更早的版本没有 digest，不做校验；
  - DXVK 只匹配 `dxvk-<版本>.tar.gz`，排除 `dxvk-native-*`（Linux 原生版）。
- **存放**：`<data>/components/<kind>/<目录>/`，目录名取自压缩包，版本号取自安装标记中的 tag（去掉开头的 `v`）。下载的组件列在“运行环境 → 运行器”页底部，可以删除；删除不影响已经复制到 Prefix 中的文件。
- **安装到 Prefix**：在游戏“运行环境”页的“图形组件”卡片中，为每种组件选择“不使用（Wine 内置）”或某个已下载的版本，选择后立即作为后台任务执行，持有 `prefix:<id>` 锁：
  1. Prefix 未创建时先 `wineboot -u`；
  2. 按是否存在 `windows/syswow64` 判断 64 位：64 位 Prefix 中 `x64/` → `system32`、`x32/` 或 `x86/` → `syswow64`；32 位 Prefix 中 32 位 DLL → `system32`。只复制 `.dll`，例如 DXVK-NVAPI 中的测试程序不会复制；
  3. 生成 `C:\vintner\components.reg`，用 `regedit /S` 导入，把这些 DLL 在 `DllOverrides` 中设为 `native`；
  4. 在 Prefix 的 `Components` 列中记录版本、复制的文件和覆盖项。
- **切换版本**：复制新文件。旧版本有而新版本没有的文件会被删除，对应覆盖项也会删除，然后执行 `wineboot -u`，让 Wine 放回自带的 DLL。
- **移除**：删除记录的文件和覆盖项，再执行 `wineboot -u`。
- **DXVK-NVAPI**：Prefix 装有它时，启动时设置 `DXVK_ENABLE_NVAPI=1`。
- **Proton Prefix**：Proton 自带这些组件，因此卡片只显示说明，不提供选择；对 Proton Prefix 调用会被拒绝。外部 Prefix 也不提供。
- 组件列表以 JSON 列保存在 `Prefixes` 表中（迁移 `AddPrefixComponents`）。
- Wine 运行器的下载来源为 Kron4ek 的 Wine 与 Wine-Proton（M2 已实现）；Wine-GE 已停止维护，没有加入下载来源，已有的 Wine-GE 可通过“添加目录”使用。

## 9. umu-launcher 管理

| 情况 | 处理 |
|---|---|
| `PATH` 中存在 `umu-run` | 使用系统版本（推荐发行版包） |
| 不存在 | 提示安装发行版包，或一键下载 zipapp 到 `<data>/tools/umu/`（需要系统 `python3`，检测并提示） |
| 有更新 | 仅对 Vintner 下载的 zipapp 提供更新 |

## 10. M2 实现状态

组件管理（§8）已在 M6 实现。

已实现：发现（Steam/Flatpak Steam/系统目录/托管/自定义/系统 Wine）、版本排序与引用解析、GE-Proton / Proton-CachyOS / Kron4ek Wine / Wine-Proton 下载（断点续传、校验、tar.gz 进程内解压、xz/zst 调用系统 tar）、删除托管运行器、umu zipapp 与 winetricks 下载、umu / 直接 Proton / Wine 三种运行方式、ETag 缓存与用户自填 GitHub Token。

检查更新、清理旧版本与删除前的引用检查已在 M6 实现（§5）。

未实现（后续里程碑）：链接到 Steam `compatibilitytools.d`（FR-RNR-10）、umu-database 查询 GAMEID（目前固定 `umu-default`，可在环境变量中覆盖 `GAMEID`）、运行器层配置的界面、§7.4 的可视化开关（目前通过环境变量设置）、`latest:` 引用在未安装时自动下载。

## 11. 测试要点

- 发现逻辑：使用伪造的目录树测试原生/Flatpak Steam、系统级目录、损坏目录；
- 版本排序：各系列真实版本名样本；
- 下载：断点续传、校验失败、取消、中途崩溃后的残留清理；
- 解压：符号链接与权限保留、路径穿越样本。
