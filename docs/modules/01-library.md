# M01 游戏库与游戏添加

对应需求：FR-LIB-*

## 1. 职责

- 游戏条目的增删改查、搜索/排序/筛选、收藏夹与标签；
- 添加游戏时的类型识别、主程序识别与线索提取；
- 桌面快捷方式与命令行接口；
- 库的导入导出、从 Steam 非 Steam 游戏迁移。

## 2. 添加游戏

### 2.1 入口

| 入口 | 说明 |
|---|---|
| 选择可执行文件 | 最常用 |
| 选择游戏目录 | 自动在目录内找主程序 |
| 拖放文件/目录到窗口 | 同上 |
| 从安装程序/压缩包安装 | 见 [M04](04-installation.md) |
| 扫描目录（批量） | FR-LIB-05 |
| 导入 Steam 游戏 | 见 [M07](07-steam.md) |
| 迁移 Steam 非 Steam 游戏 | 本文 §6 |

**批量添加（M6 实现，FR-LIB-05）**：通过“添加游戏”菜单中的“扫描文件夹中的游戏…”进入。

- 对所选文件夹的每个子文件夹调用 `GameDetector`，最多深入两层。
- 如果某个文件夹本身没有可执行文件，而其下有两个以上能识别为游戏的子文件夹（例如按厂商分组），就把这些子文件夹分别作为游戏。
- 跳过隐藏目录、`steamapps`、`compatdata`、`pfx`、`drive_c` 等目录，以及安装程序和已在游戏库中的游戏。
- 结果列表中可修改标题；识别有把握的游戏默认勾选，主程序不确定的游戏标记为“请确认”，默认不勾选。

### 2.2 类型识别（GameDetector）

按文件内容而非扩展名判断：

| 检测 | 判定 |
|---|---|
| 以 `MZ` 开头且有 `PE\0\0` 头 | Windows 程序：Linux 上 → `Translated`；Windows 上 → `Native` |
| `.msi`（OLE 复合文档头 `D0 CF 11 E0`） | 安装包 → 转入安装流程 |
| 以 `\x7fELF` 开头 | Linux 原生程序 → `Native` |
| 以 `#!` 开头 | 脚本 → `Native`（`.sh` 游戏、GOG Linux 版启动脚本） |
| AppImage（ELF + 偏移 8 处魔数 `AI\x02`） | `Native`，确保有执行权限 |
| `.bat`/`.cmd` | Windows 批处理：Linux 上用运行器的 `cmd /c` 执行 |
| `.lnk` | 解析快捷方式目标后再判断 |

额外的 PE 信息（通过 PeNet 读取）：位数（x86/x64）、子系统（GUI/控制台）、版本资源（ProductName、CompanyName、FileDescription）、是否请求管理员权限（manifest `requireAdministrator`，Windows 上影响进程追踪，见 M05）、内嵌图标。

Linux 上为原生程序确保执行权限：缺少 `x` 位时提示并可一键添加。

### 2.3 主程序识别（选择目录时）

对目录内（限定深度 3）所有候选可执行文件打分，最高分者作为默认，其他列为候选：

| 规则 | 影响 |
|---|---|
| 文件名匹配排除模式：`unins*`、`setup*`、`install*`、`*crash*`、`vc_redist*`、`dxsetup`、`dotnet*`、`UnityCrashHandler*`、`*config*`/`*設定*`（设置程序列为第二启动项候选）等 | 大幅降分 |
| 文件名与目录名相似度 | 加分 |
| PE ProductName 与目录名相似度 | 加分 |
| 位于根目录或常见子目录（`bin`、`Binaries/Win64`、`x64`） | 加分 |
| 文件大小（游戏主程序通常较大，Unity/UE 启动器除外） | 小幅加分 |
| GUI 子系统 | 加分；控制台程序降分 |
| 根目录里有文件名指明启动哪个 exe 的说明文件，例如《素晴日》汉化版的空文件“BGI_patch.exe 启动游戏 汉化移植v1.01版本.txt”（文件名里同时有 `<名称>.exe` 和“启动/运行/開始/起動/start/run/launch/play”之一） | 大幅加分（60） |
| 汉化/翻译版程序与原版在同一目录，如 `BGI_CHS.exe` 与 `BGI.exe`、`SakuraChs.exe` 与 `Sakura.exe`（后缀 CHS、CHT、汉化、中文、`_cn`、`_en` 等） | 比原版高 40 分 |
| 位于补丁或备份目录（目录名含“补丁”“备份”“backup”或为 `patch`） | 降 40 分 |
| 补丁安装程序（`patch_setup*`、名称含“补丁”）和 BGI 引擎附带的支持工具（`BHVC`、`ESUfor*`、`PCInformationViewer`） | 排除 |
| 引擎特征：Unity（同级 `*_Data` 目录）、Unreal（`Engine/` + `<Name>/Binaries`）、RPG Maker（`Game.exe` + `www/` 或 `Data/`）、KiriKiri（`*.xp3`）、Ren'Py（`renpy/` + 同名 `.exe`/`.sh`） | 直接确定主程序 |

识别出的“设置程序”（如 `config.exe`、`環境設定.exe`）自动添加为非默认启动项。

### 2.4 线索提取（供元数据匹配）

| 提取器 | 线索 |
|---|---|
| `steam_appid.txt` | Steam AppID（强线索） |
| `goggame-<id>.info` | GOG ID 与名称（强线索） |
| PE 版本信息 | ProductName、CompanyName |
| 目录名/文件名 | 名称候选（规范化见 M06） |
| 路径中的 `RJ\d{6,8}` / `VJ\d+` | DLsite 作品编号 |
| 路径中的 `v\d+`（VNDB 形式，仅在用户开启时） | VNDB ID |
| 引擎类型 | 帮助判断是否为视觉小说（KiriKiri、Ren'Py、Artemis 等 → 优先 galgame 数据源） |

### 2.5 添加流程

```
选择文件 → 类型识别 → 主程序/启动项 → 线索提取
       → 创建 Game（Translated 时同时分配 Prefix 记录，State=Uninitialized，不立即创建）
       → 提交元数据匹配任务（异步，不阻塞添加）
```

Prefix 延迟到首次启动才实际创建，以加快添加速度；用户也可在详情页立即“准备运行环境”。

## 3. 库视图与检索

- 列表使用虚拟化容器；封面使用 `<cache>/thumbs` 中的缩略图（按显示尺寸生成，WebP/PNG）；
- 搜索在内存索引中进行：标题、原名、别名、标签、公司；可选拼音首字母/全拼（中文）与假名转罗马字（日文）匹配，作为 P2；
- 筛选条件同时用于“智能收藏夹”，条件以 JSON 存储（字段、运算符、值的组合）。

**收藏夹（M6 实现）**

- 收藏夹以筛选标签的形式显示在“全部 / 收藏 / 最近游玩 / 已隐藏”之后，点击标签右侧的“+”新建；右键收藏夹标签可编辑或删除，删除收藏夹不会影响其中的游戏。
- **手动收藏夹**：保存游戏 Id 列表，通过游戏右键菜单的“收藏夹…”加入或移出，也可在该对话框中直接新建；游戏被移除时自动从收藏夹中去掉。
- **智能收藏夹**：保存条件（字段、运算符、值），可选择满足全部条件或任一条件；编辑时实时显示符合的游戏数，游戏信息变化后自动更新。
  - 文本字段：标题（含原名）、标签、开发商/发行商，支持“包含 / 不包含”，不区分大小写、全半角与平假名/片假名。
  - 选项字段：类型、状态、收藏、已安装，支持“是 / 不是”。
  - 数值字段：游玩时长（小时，Steam 游戏按时长口径计算）、评分，支持“至少 / 少于”。
  - 时间字段：最近游玩、添加时间，支持“最近 N 天内 / 不在最近 N 天内”。
- 已隐藏的游戏不出现在任何收藏夹中。

## 4. 删除

| 选项 | 行为 |
|---|---|
| 仅从库移除（默认） | 删除 Game 及关联元数据/媒体/会话（会话可选保留为“已删除游戏”统计） |
| 同时删除 Prefix | 仅当 Prefix 非共享或无其他游戏引用 |
| 同时删除游戏文件 | 二次确认，显示将删除的目录与大小；路径安全检查见架构文档 §9 |

Steam 游戏不提供删除文件，提供“在 Steam 中卸载”（`steam://uninstall/<appid>`）。

## 5. 快捷方式与命令行

### 5.1 命令行

```
vintner                         # 打开主界面
vintner launch <gameId|slug>    # 启动游戏（转发给运行中的实例）
vintner open <gameId>           # 打开详情页
vintner --minimized             # 启动到托盘
```

### 5.2 快捷方式

- Linux：在 `$XDG_DATA_HOME/applications/vintner-<gameId>.desktop` 生成桌面项，`Exec=vintner launch <gameId>`，图标使用提取/下载的图标（导出为 PNG 到 `<data>/media`）；可选同时放到桌面目录（`xdg-user-dir DESKTOP`）；
- Windows：在开始菜单/桌面生成 `.lnk`，目标为 `Vintner.exe launch <gameId>`。

快捷方式统一经由 Vintner 启动，以保证配置生效与时长统计。

### 5.3 M6 实现状态

**命令行**

- 支持 `vintner`、`vintner launch <游戏>`、`vintner open <游戏>` 和 `--minimized`。
- `<游戏>` 可以是 Id、完整标题，也可以是忽略大小写、空格和标点的标题或原名（例如 `hollow-knight`）。找不到时以提示告知。

**单实例**

- 以“用户名 + 数据目录”的哈希命名本地管道（Linux 上为 Unix 套接字，限当前用户）。
- 再次启动时，把命令转发给已运行的实例并立即退出；已运行的实例会切到前台，再启动游戏或打开详情页。
- `--minimized`：桌面有托盘时只显示托盘图标、不打开窗口；没有托盘时最小化（docs/06-ui-design.md §4.11）。转发来的不带 `--minimized` 的命令会把窗口从托盘中带回来。

**开机自动启动**

- 设置 → 系统中的开关，以 `--minimized` 启动（`Core/Platform/IAutostart`）。
- Windows：`HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 下的 `Vintner` 值；在任务管理器中被关闭（`Explorer\StartupApproved\Run`）时，开关显示为关，重新打开会一并清除该标记。
- Linux：`$XDG_CONFIG_HOME/autostart/vintner.desktop`；桌面环境以 `Hidden=true` 或 `X-GNOME-Autostart-enabled=false` 关闭时，开关显示为关。
- 状态只保存在系统中，不写入设置文件；登记的是另一份 Vintner（路径不同）时显示为关，打开后改为当前这份。

**快捷方式**

- 游戏右键菜单“创建快捷方式”，可选“添加到应用菜单”或“添加到桌面”。
- Linux：
  - 生成 `vintner-<Id>.desktop`，`Exec` 按规范转义，已通过 `desktop-file-validate` 校验；
  - 图标为从封面中央裁成的 256×256 圆角 PNG（存放在 `<data>/media/icons`），没有封面时使用占位色块加标题首字；
  - 桌面目录从 `user-dirs.dirs` 读取，支持本地化目录名。
- Windows：通过 WScript.Shell 在“开始菜单\程序\Vintner”或桌面创建 `.lnk`，图标取游戏主程序。
- 开发环境（`dotnet Vintner.dll`）下，快捷方式会带上 dll 路径。
- 移除游戏时同时删除其快捷方式。

## 6. 从 Steam 非 Steam 游戏迁移（FR-LIB-12）

用户此前在 Steam 中添加的非 Steam 游戏，可迁移到 Vintner：

1. 读取 `<SteamRoot>/userdata/<accountId>/config/shortcuts.vdf`（二进制 VDF），获取每项的 `AppName`、`Exe`、`StartDir`、`LaunchOptions`、`icon`、`appid`（32 位，可能为负数，需按无符号处理）；
2. 读取 `<SteamRoot>/config/config.vdf` 中的 `CompatToolMapping`，得到该快捷方式使用的兼容工具（Proton 版本名）；
3. 计算其 Prefix：`<SteamLibrary>/steamapps/compatdata/<unsigned appid>/`（存在 `pfx/` 则可复用）；
4. 迁移选项：**复用原 Prefix**（登记为外部 Prefix，不移动文件）或 **复制到 Vintner Prefix 根目录**；
5. `LaunchOptions` 按 `%command%` 语法转为启动项配置；
6. 封面可从 `<SteamRoot>/userdata/<accountId>/config/grid/` 中的自定义图片导入（文件名为 `<appid>p.png` 竖版封面、`<appid>_hero.png`、`<appid>_logo.png`）。

迁移不修改 Steam 中的任何数据。

**M5 实现**：入口为 Steam 页面的“非 Steam 游戏”标签，可勾选后导入。

- 已导入的游戏会标记出来；可执行文件已不存在的游戏无法选择。
- 若存在 compatdata，则登记为外部 Prefix，运行器按 `CompatToolMapping` 匹配；可取消“复用 Steam 的 Proton Prefix”。复制 compatdata 尚未实现。
- `LaunchOptions` 中含 `%command%` 时作为命令模板，否则作为参数。
- 封面从 `grid` 目录导入并锁定。

## 7. 导出与导入

- 导出：见数据模型 §6；
- 导入：校验版本 → 冲突处理（同 Id 跳过/覆盖/另存）→ 路径重映射（允许用户批量替换路径前缀，如换机后挂载点变化）。

**M6 实现**：入口为“设置 → 备份与迁移”。

- 导出可选是否包含封面等图片；导出在后台线程进行。
- 导入前先读取 `manifest.json` 生成预览：游戏/游玩记录/收藏夹数量、已在库中的游戏数、安装目录在本机不存在的游戏数。
  - 格式不对、版本比当前程序新的文件会被拒绝。
- 冲突处理（按游戏 Id）：
  - 跳过：保留现有游戏；
  - 覆盖：删除现有游戏（连同其游玩记录与元数据链接）后导入；
  - 两者都保留：以新 Id 另存。
- 收藏夹按同样策略处理：跳过时合并成员，覆盖时替换，两者都保留时另存一份。
- 路径重映射：
  - 预览会把“不存在的安装目录”的上一级目录按游戏数排序，作为待替换的前缀预填进去，用户只需填写新位置；
  - 按最长前缀匹配；Windows 路径（`C:\`、`\\server`）匹配时忽略大小写；替换后的分隔符跟随目标路径，因此 Windows ↔ Linux 迁移也可用；
  - 重映射作用于安装目录、主程序（绝对路径时）、启动项工作目录，以及（可选）设置中的路径。
- 导入的启动项、游玩记录、元数据链接都分配新 Id；正在运行的会话不导出。
- 游戏引用的 Prefix 若在本机不存在，则清空引用，与新添加的游戏相同处理。
- 图片导入到本机 `<data>/media/<新 gameId>/`。
- 可选“同时恢复设置”；恢复后不会再次显示首次启动向导。密码与 API 密钥保存在系统密钥环中，不会导出。
- 整个导入在一个数据库事务中完成，失败时不留下部分数据；完成后游戏库与 Steam 页面自动刷新。

## 8. 移动过的游戏文件夹

用户在文件管理器里移动或改名游戏文件夹后，不用重新添加：设置、游玩记录、Prefix 和存档备份都保留。

- 入口：概览页“安装目录”旁的按钮；文件夹不存在时，那里显示说明和“重新定位”，启动失败的通知也带这个按钮。Steam 游戏除外，由 Steam 管理。
- Vintner 只改记录，不移动文件。安装目录、启动项里的绝对路径和工作目录一起更新（`GameFolder.Follow`，移动 Prefix 时也用它）。
- 选中的文件夹里没有主程序时，也查看上下两级。有多个同名程序时，选与原文件夹同名的那个；仍不能确定就不猜。
- 找不到主程序时由用户决定是否仍然使用，确认后打开启动设置。

## 9. 测试要点

- 类型识别对各种魔数与扩展名伪装的样本正确；
- 主程序打分对常见引擎目录结构（Unity、UE、RPG Maker、KiriKiri、Ren'Py）有快照测试；
- `shortcuts.vdf` 解析覆盖负 appid、中文/日文名称。
