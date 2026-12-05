# M07 Steam 集成

对应需求：FR-STM-*、FR-LIB-12、FR-PT-05

## 1. 定位 Steam（FR-STM-01）

### 1.1 Linux

依次探测以下根目录，存在 `steamapps/` 与 `config/` 即视为有效，按真实路径去重（`~/.steam/steam` 等通常是符号链接）：

| 安装方式 | 路径 |
|---|---|
| 原生 | `~/.local/share/Steam`、`~/.steam/steam`、`~/.steam/root`、`~/.steam/debian-installation` |
| Flatpak | `~/.var/app/com.valvesoftware.Steam/.local/share/Steam` |
| Snap | `~/snap/steam/common/.local/share/Steam` |
| 用户指定 | 设置中填写 |

多个安装同时存在时全部支持，并记录每个安装的类型（决定启动命令，见 M05 §5.1）。

### 1.2 Windows

- 注册表 `HKCU\Software\Valve\Steam` 的 `SteamPath`；
- 回退 `HKLM\SOFTWARE\WOW6432Node\Valve\Steam` 的 `InstallPath`。

### 1.3 库目录与账户

- 库目录：解析 `<SteamRoot>/steamapps/libraryfolders.vdf`（文本 VDF），每个条目的 `path` 为一个库，`apps` 为该库中的 AppID 列表；
- 账户：解析 `<SteamRoot>/config/loginusers.vdf`，键为 SteamID64，取 `PersonaName` 与 `MostRecent`；32 位 AccountId = SteamID64 − 76561197960265728，用于定位 `userdata/<AccountId>/`；
- VDF 解析使用自带的解析器：文本格式（`KeyValues`）与 `appinfo.vdf` 二进制格式（`SteamAppInfoReader`，支持 v27–v29，v29 的键名位于文件末尾的字符串表）。

## 2. 扫描已安装游戏（FR-STM-02）

对每个库的 `steamapps/appmanifest_<appid>.acf`：

| 字段 | 用途 |
|---|---|
| `appid`、`name` | ID 与名称 |
| `installdir` | 安装目录：`<库>/steamapps/common/<installdir>` |
| `StateFlags` | 是否完整安装（包含 `4` = FullyInstalled 位）；正在更新等状态显示在界面 |
| `SizeOnDisk`、`LastUpdated` | 展示用 |

### 2.1 过滤非游戏条目（FR-STM-03）

Steam 库中混有 Proton、Steam Linux Runtime、Steamworks Common Redistributables 等工具：

1. 内置黑名单（数据文件维护）：已知工具类 AppID（如 Steamworks Common Redistributables、各 Steam Linux Runtime、Proton 各版本、Proton Experimental、Proton EasyAntiCheat Runtime 等）；
2. 名称规则：`Proton *`、`Steam Linux Runtime*`、`Steamworks Common*`；
3. 可选精确判断（P1）：解析二进制 `appcache/appinfo.vdf` 中各 App 的 `common/type`，保留 `game`（排除 `tool`、`config`、`application` 等）。appinfo.vdf 格式会随 Steam 更新变化，解析失败时回退到 1 和 2。

## 3. 导入与同步

### 3.1 一键导入

- “Steam”页面列出扫描结果，标注已导入/未导入，支持全选与按库筛选；
- 导入即创建 `Kind=Steam` 的 Game，`SteamAppId` 必填，`InstallDir` 为安装目录；
- 元数据：Steam 商店按 ID 获取 + SteamGridDB 媒体（M06 §3），置信度 1.0，无需确认；
- 本地封面优先：Steam 客户端已缓存的库图片位于 `<SteamRoot>/appcache/librarycache/`（新旧客户端目录结构不同：旧版为 `<appid>_library_600x900.jpg` 平铺文件，新版为 `<appid>/` 子目录），能找到时直接使用，减少网络请求；
- 用户在 Steam 中设置的自定义封面（`userdata/<AccountId>/config/grid/`）可选导入。

### 3.2 一键移除

移除全部（或所选）`Kind=Steam` 的游戏，可选是否保留其会话记录。

### 3.3 同步（FR-STM-06）

- 应用启动时与用户手动触发时重新扫描；
- 已导入但 manifest 消失 → 标记“未安装”（不删除条目，保留时长与自定义信息）；重新出现 → 恢复“已安装”；
- 新安装的游戏：根据设置“自动导入新安装的 Steam 游戏”（默认关闭）决定是否自动添加，否则在 Steam 页面提示。

## 4. 启动与追踪

见 [M05 §5](05-launch-and-tracking.md#5-steam-游戏)。Steam 游戏的运行器、Prefix、启动参数均由 Steam 管理，Vintner 不提供这些设置，只提供跳转到 Steam 对应页面的入口（`steam://nav/games/details/<appid>`）。

## 5. Steam 游玩时长（FR-STM-05 / FR-PT-05）

### 5.1 数据来源

| 来源 | 方式 | 特点 |
|---|---|---|
| 本地配置（默认） | `<SteamRoot>/userdata/<AccountId>/config/localconfig.vdf` 中 `UserLocalConfigStore/Software/Valve/Steam/apps/<appid>/` 下的 `Playtime`（分钟）、`LastPlayed`（Unix 时间） | 无需联网与凭据；只有总时长，没有逐次记录 |
| Steam Web API（可选） | 用户填写 Steam Web API Key 后调用 `IPlayerService/GetOwnedGames`（`include_played_free_games=1`），取 `playtime_forever`、`rtime_last_played` | 包括未安装的游戏；需联网与凭据 |

- 多账户时按账户分别读取，界面选择当前账户或合并；
- `localconfig.vdf` 由 Steam 写入，Steam 运行时可能尚未落盘，读取以“最近一次成功读取”为准，不加锁、只读。

### 5.2 快照与差分

每次读取后写入 `SteamPlaytimeSnapshot`。与上次快照比较，若某游戏总时长增加了 Δ 分钟，而同期 Vintner 没有记录该游戏的会话（例如在 Vintner 未运行时从 Steam 直接启动），则生成一条 `Source=SteamDelta` 的推算会话：结束时间取 `LastPlayed`，时长为 Δ。这样即使不使用 Vintner 启动，看板也能得到近似的按日分布。

### 5.3 口径

口径选项（全局默认 + 单游戏覆盖）：`Vintner` / `Steam` / `Both`。具体计算与展示规则见 [M08 §3](08-playtime.md#3-steam-游戏的统计口径)。

## 6. 非 Steam 游戏迁移

见 [M01 §6](01-library.md#6-从-steam-非-steam-游戏迁移fr-lib-12)。

## 7. 不做的事

- 不修改 Steam 的任何文件（不写 `shortcuts.vdf`、不改 `localconfig.vdf`）；
- 不依赖 Steam 客户端协议（如 Steamworks SDK、CM 网络）；
- 不管理 Steam 游戏的下载与更新。

## 8. 实现说明（M4）

- 分类：`game`/`demo` 为游戏；`application`/`music`/`video` 等为“其他”，Steam 页面默认隐藏，不参与“导入全部”；`tool`/`config`、内置黑名单与名称规则为工具，从不显示。`appinfo.vdf` 读不到时只靠黑名单与名称规则；
- 标题取 `appinfo.vdf` 中与界面语言对应的 `name_localized`，否则用 manifest 的 `name`；随后按 AppID 从 Steam 商店获取元数据（无需确认，不受“自动采用”开关影响），其他来源（VNDB/Bangumi）作为补充；
- 本地图片：在 `<appid>/` 下递归查找 `library_600x900*`/`library_capsule*`、`library_hero*`（排除 `_blur`）、`logo*`，优先界面语言后缀（如 `_schinese`），复制到 Vintner 的媒体目录，不锁定字段，联网后可被更清晰的版本替换；
- Linux 启动命令：原生 `steam <uri>`（找不到则 `xdg-open`），Flatpak `flatpak run com.valvesoftware.Steam <uri>`，Snap `snap run steam <uri>`；命令在游戏追踪范围之外运行，输出丢弃（它可能启动 Steam 客户端本身）；
- 追踪方式记为 `steam:<appid>`，Vintner 重启后可重新接管；等待阶段的上限为 1 小时，用户可随时“停止”以取消等待；
- 差分去重：扣除“结束于上次快照之后”或“开始于上次快照的 LastPlayed 之后（+1 分钟容差）”的 `Tracked` 会话；后者覆盖了 Steam 延迟写入 `localconfig.vdf` 的情况；差额小于 2 分钟视为取整误差；
- Steam 游戏启动后结束 15 秒再读取一次时长。

## 9. 测试要点

- 用伪造目录树测试原生/Flatpak/Snap 定位、多库、符号链接去重；
- `appmanifest`、`libraryfolders.vdf`、`localconfig.vdf`、`loginusers.vdf` 真实样本解析（含非 ASCII 名称）；
- 快照差分：与 Vintner 自身会话重叠时不重复计时。
