# 03 数据模型设计

本文描述逻辑数据模型与关键规则，不规定具体类设计。字段列表为核心字段，非穷举。

## 1. 总览（ER）

```
Game 1──* LaunchProfile
Game *──1 Prefix (可空；Native/Steam 游戏无 Prefix)
Game 1──* MetadataLink ──* (Provider 外部条目)
Game 1──* MediaAsset
Game *──* Tag
Game *──* Collection
Game *──* Company (角色：开发/发行)
Game 1──* PlaySession
Prefix *──1 Runner (创建时/当前使用的运行器)
Prefix *──* Font
Prefix 1──* PrefixDependency
Prefix 1──* PrefixComponent ──1 Component
SteamAccount 1──* SteamPlaytimeSnapshot
```

## 2. 实体

### 2.1 Game

| 字段 | 说明 |
|---|---|
| Id | GUID |
| Kind | `Native` / `Translated` / `Steam` |
| Title, SortTitle, OriginalTitle | 展示标题、排序标题、原名 |
| Aliases | 别名列表（来自元数据与用户，用于搜索与匹配） |
| Description | 简介（富文本，Markdown 子集） |
| ReleaseDate | 发售日期（可只有年/年月） |
| InstallDir | 游戏目录 |
| IsInstalled | 是否已安装（文件存在性/Steam 状态） |
| SteamAppId | Kind=Steam 时必填 |
| PrefixId | Kind=Translated 时必填 |
| Status, Rating, IsFavorite, IsHidden, Notes | 用户管理字段 |
| AddedAt, LastPlayedAt | 时间戳（UTC） |
| PlaytimeMode | Steam 游戏时长口径：`Inherit` / `Vintner` / `Steam` / `Both` |
| Settings | 游戏层配置（见 §3，JSON 列） |
| LockedFields | 用户锁定的字段集合（见 §4） |

### 2.2 LaunchProfile（启动项）

| 字段 | 说明 |
|---|---|
| Id, GameId, Name, IsDefault, SortOrder | — |
| Executable | 相对 InstallDir 的路径（或绝对路径） |
| Arguments, WorkingDirectory | — |
| Settings | 启动项层配置（覆盖游戏层） |

Kind=Steam 的游戏只有一个隐式启动项（`steam://rungameid/<AppId>`）。

### 2.3 Runner（运行器）

| 字段 | 说明 |
|---|---|
| Id | 稳定标识，如 `proton:GE-Proton9-20`、`wine:system` |
| Type | `Proton` / `Wine` |
| Family | 系列，如 `GE-Proton`、`Proton-CachyOS`、`Valve-Proton`、`Kron4ek-Wine` |
| Version | 版本字符串（用于排序的规范化版本） |
| Path | 安装目录 |
| Origin | `Managed`（Vintner 下载）/ `Steam`（Steam 安装）/ `System` / `Custom`（用户指定路径） |
| Settings | 运行器层默认配置 |

运行器表是“发现结果 + 托管记录”的合并视图：`Steam`/`System` 来源每次启动时重新扫描并刷新，`Managed`/`Custom` 持久保存。

> M2 实现：运行器不建表，每次扫描文件系统得到（托管运行器以目录中的 `.vintner-installed` 标记识别）；自定义目录与全局默认运行器引用保存在设置文件中。Id 格式为 `<type>:<origin>:<目录名>`。

**运行器引用（RunnerRef）**：游戏/Prefix 引用运行器时存储引用而非直接 Id：

- `exact:<RunnerId>` —— 固定版本；
- `latest:<Family>` —— 跟随某系列已安装的最新版；
- `default` —— 跟随全局默认。

### 2.4 Component（组件）

| 字段 | 说明 |
|---|---|
| Type | `DXVK` / `VKD3D-Proton` / `DXVK-NVAPI` / `LatencyFleX` 等 |
| Version, Path | — |

仅对 Wine 类运行器的 Prefix 有意义（Proton 自带这些组件）。

### 2.5 Prefix

| 字段 | 说明 |
|---|---|
| Id, Name | — |
| Path | Prefix 目录（Proton 时为 compatdata 风格目录，见 M03） |
| RunnerType | `Proton` / `Wine`（Prefix 与运行器类型绑定，不可混用） |
| RunnerRef | 默认运行器引用 |
| LastRunnerId | 最近一次实际使用的运行器（用于检测版本降级） |
| IsShared | 是否共享 Prefix |
| Arch | `win64`（默认）/ `win32`（仅 Wine） |
| State | `Uninitialized` / `Ready` / `Broken` |
| Settings | Prefix 层配置（区域、DLL 覆盖、环境变量等） |
| TemplateId | 最近应用的模板（M5） |
| OwnerGameId | 独立 Prefix 所属的游戏（M2） |
| IsExternal | 外部登记的 Prefix，Vintner 不删除其文件（M2） |
| InstalledFonts | 已复制到 Prefix 的字体文件名（JSON 数组，M5） |
| FontReplacements | 已写入的字体替换（Windows 字体名 → 字体族名，JSON 对象，M5） |

> M2 实现：`State` 不入库，以 `drive_c` 是否存在计算；`Arch` 尚未实现。`Game.PrefixId` 删除 Prefix 时置空。
>
> M5 实现：字体不建独立的 `Font` 表，而是由字体服务实时扫描系统字体目录与 `<data>/fonts`；Prefix 中的字体记录在 `InstalledFonts`/`FontReplacements`（§2.6 的 `Font`/`PrefixFont` 未采用）。

### 2.6 PrefixDependency / PrefixComponent / Font

- `PrefixDependency`：PrefixId、Verb（winetricks verb）、InstalledAt、Status；
- `PrefixComponent`：PrefixId、ComponentId、InstalledAt；
- `Font`：Id、FamilyName、FilePath（位于 `<data>/fonts`）、Source（用户导入/下载）；`PrefixFont` 记录安装关系与替换规则。

### 2.7 元数据相关

- `MetadataLink`：GameId、Provider、ExternalId、Confidence、MatchedAt、LastFetchedAt、RawSnapshot（提供者原始响应的 JSON，用于离线重算合并结果）；
- `MediaAsset`：GameId、Type（`Cover`/`Hero`/`Logo`/`Icon`/`Screenshot`）、Source（Provider 或 `User`）、LocalPath、RemoteUrl、IsNsfw、IsSelected；
- `Tag`、`Company`、`Collection`（含智能收藏夹的条件 JSON）。

> M6 实现：`Collections` 表包含 `Id`、`Name`、`Order`、`GameIds`（JSON 数组，手动收藏夹的成员）、`Rule`（JSON，智能收藏夹的条件；为空表示手动收藏夹）和 `CreatedAt`。没有使用 Game–Collection 关联表。

> M3 实现：`MetadataLink` 已建表（`GameId + Provider` 唯一）。`MediaAsset`、`Tag`、`Company` 暂未建表：`Game` 上新增 JSON 列 `Cover`/`Hero`/`Logo`（`MediaRef`：本地路径、URL、缩略图、NSFW、来源）、`Screenshots`、`Developers`、`Publishers`、`Tags`、`LockedFields`，以及 `ReleaseDate`、`MetadataStatus`（None/Matched/Pending/NotFound）。

### 2.8 PlaySession

| 字段 | 说明 |
|---|---|
| Id, GameId, LaunchProfileId | — |
| StartedAt, EndedAt | UTC |
| Duration | 秒（冗余存储，便于聚合） |
| Source | `Tracked`（Vintner 追踪）/ `Manual`（手动）/ `SteamDelta`（Steam 快照差分推算，见 M08） |
| State | `Running` / `Completed` / `Recovered`（崩溃后恢复） |
| LastHeartbeatAt | 运行中每 60 s 更新 |
| ExitCode, RunnerId | 诊断用 |

### 2.9 Steam

- `SteamAccount`：AccountId（32 位）、PersonaName、SteamRoot（不入库，每次从 `loginusers.vdf` 读取）；
- `SteamPlaytimeSnapshot`：AccountId、AppId、TotalMinutes、LastPlayed、CapturedAt（仅在数值变化时追加一行；只记录已导入的游戏）。

`Game` 上的 Steam 字段：`SteamPlaytimeMinutes`（各本地账户最新快照之和）、`SteamLastPlayedAt`。`Game.PlaytimeSeconds` 只累计 `Tracked` 与 `Manual` 会话，`SteamDelta` 推算会话只用于按时间分布的图表，避免与 Steam 总时长重复计算。

## 3. 配置继承模型

启动相关配置在多层出现，所有层使用同一结构 `LaunchSettings`，每个字段**可空**，空表示“继承上一层”：

```
全局默认 → 运行器(Runner) → Prefix → 游戏(Game) → 启动项(LaunchProfile)
```

| 字段 | 合并规则 |
|---|---|
| 标量（工作目录、区域设置、是否启用 gamemode、gamescope 参数……） | 取最内层非空值 |
| 环境变量 | 按键合并，内层覆盖外层；值为显式“删除”标记时移除该键 |
| DLL 覆盖 | 同环境变量 |
| 包装器链 | 默认按层追加；某层可设置“替换”以清空外层链 |
| 附加参数 | 拼接（外层在前） |
| `%command%` 模板 | 取最内层非空值 |

解析结果为 `EffectiveLaunchSettings`，同时记录每个值来自哪一层，用于界面“值来源”提示与启动预览。

## 4. 用户字段锁定（自定义信息不被覆盖）

- 元数据合并产生“建议值”，`Game` 中保存的是“有效值”；
- 用户编辑任一展示字段（标题、简介、封面、标签、日期、公司……）时，该字段加入 `LockedFields`；
- 元数据刷新只更新未锁定字段；界面提供“恢复为自动值”（解除锁定并重新计算）。

## 5. 时间与时区

- 所有时间以 UTC 存储；
- 按日/周统计时，在查询时按用户本地时区切分；跨越本地午夜的会话按比例拆分到两天。

## 6. 存储与迁移

- SQLite 开启 WAL；启动时执行 EF Core 迁移，迁移前自动备份 `vintner.db` 到 `<data>/backups/`（保留最近 5 份）；
- JSON 列（Settings 等）带 `schemaVersion`，在读取时做向前兼容升级；
- 媒体文件以 `<data>/media/<gameId>/<type>-<hash>.<ext>` 存储，数据库只存相对路径；删除游戏时同步删除；
- 导出格式：`vintner-export.zip`，包含 JSON 化的全部实体与媒体文件（不含 Prefix 与运行器）：

| 条目 | 内容 |
|---|---|
| `manifest.json` | `format`（固定为 `vintner-export`）、`version`（当前为 1）、导出时的程序版本、导出时间、源数据目录、平台（`linux`/`windows`）、各类数量、是否含媒体与设置 |
| `games.json` | 游戏及其启动项 |
| `sessions.json` | 已结束的游玩记录 |
| `collections.json` | 收藏夹与智能收藏夹规则 |
| `metadata-links.json` | 元数据来源链接 |
| `steam-snapshots.json` | Steam 游戏的离线快照 |
| `settings.json` | 应用设置（与 `settings.json` 同一格式，不含密钥） |
| `media/<gameId>/…` | 封面等图片，路径相对于源数据目录（不压缩） |

  导入时版本号大于当前支持版本的文件会被拒绝；导入流程见 [M01 §7](modules/01-library.md)。
