# M03 Prefix 与运行环境管理

对应需求：FR-PFX-*  ｜ Prefix 相关内容仅 Linux；区域设置（转区）两平台均有

## 1. 设计原则

- **开箱即用**：Prefix 在首次启动时自动创建并按模板配置，用户无需感知；
- **不黑箱**：每个 Prefix 有独立页面，展示其运行器、已装依赖、字体、区域设置、DLL 覆盖、注册表改动记录，并可一键打开 Wine 工具；
- **默认隔离**：每个游戏独立 Prefix；需要时用户可创建共享 Prefix 并让多个游戏使用。

## 2. 目录布局

```
<prefixRoot>/                      # 默认 <data>/prefixes，可在设置中改到其他磁盘
└─ <prefixId>/
   ├─ drive_c/  system.reg  user.reg ...   # Wine Prefix 本体（umu 模式下位于此层）
   ├─ pfx -> .                              # Proton 兼容布局（由 umu/Proton 维护）
   ├─ version                               # Proton 写入的 Prefix 版本
   └─ .vintner/
      ├─ prefix.json                        # Vintner 元信息（Id、类型、模板、改动记录）
      └─ backups/                           # 注册表改动前的备份
```

- Proton 原生的 compatdata 布局是 `<dir>/pfx/drive_c`，umu 会让 `WINEPREFIX` 本身成为 Prefix 并维护兼容链接。Vintner 不硬编码层级：以“`drive_c` 实际所在目录”为准定位真实 Prefix，兼容迁移来的 Steam compatdata（M01 §6）；
- 外部 Prefix（迁移时选择“复用”）登记为 `External`，Vintner 不会主动删除。

## 3. 生命周期

```
Uninitialized ──首次启动/手动“准备”──► Initializing ──► Ready
                                         │失败
                                         ▼
                                       Broken ──修复（重新 wineboot / 重建）──► Ready
```

### 3.1 初始化步骤（任务，持有 `prefix:<id>` 锁）

1. 解析运行器引用，确保运行器（与 umu）已安装；
2. 创建目录，执行 `wineboot -u`（Proton 模式经 umu 执行，首次运行即会创建 Prefix）；
3. 应用模板（§4）：区域 → 字体 → 依赖 → 组件 → DLL 覆盖 → 注册表；
4. 执行 `wineserver -w` 等待写盘，写入 `.vintner/prefix.json`，状态置为 `Ready`。

每一步的输出进入任务日志；任一步失败时，已完成的步骤保留，状态为 `Broken` 并指明失败步骤，可从失败处重试。

### 3.2 运行器版本切换

- 同类型内切换版本：允许；Proton 会在下次运行时自动升级 Prefix；
- **降级检测**：比较 Prefix 的 `version` 文件（或 `LastRunnerId`）与目标版本，降级时警告“可能损坏 Prefix”，建议先备份；
- 跨类型（Proton ↔ Wine）：两种 Prefix 不能混用。选择另一类型的运行器时询问是否切换 Prefix（`PrefixService.MoveToRunner`，后台任务）：
  - 游戏已有该类型的独立 Prefix 时继续使用它，否则新建 `<标题> (Wine)` 或 `<标题> (Proton)`，沿用启动设置并重新应用原来的模板；
  - 复制 Windows 用户文件夹（`users/<用户>` 与 `Public`）中的文件（`PrefixUserFiles`），跳过 `Temp` 与 `AppData/*/Microsoft`；目标已有同名文件时只有较新的才会替换，被替换的旧文件移到目标 Prefix 的 `vintner-replaced/<时间>/`；
  - Wine 把“文档”等链接到真实的用户目录：写入时只新增、不替换；读取时只取另一个 Prefix 中已有的同名文件或文件夹；
  - 共享 Prefix 中的文件可能属于其他游戏，不复制；winetricks 单独安装的依赖、图形组件与注册表中的游戏设置不迁移；
  - 全部成功后游戏才改用新 Prefix，失败时删除未完成的新 Prefix；原 Prefix 始终保留，可在 Prefix 列表中直接切回；
  - 游戏运行时不允许切换。

### 3.3 Mono 与 Gecko 提示

Wine 构建不含 Mono 或 Gecko 时，创建 Prefix 会弹窗询问是否下载。Vintner 创建 Wine Prefix 时对缺少的一项设置 `WINEDLLOVERRIDES=mscoree,mshtml=`（`WineAddons`），只作用于 `wineboot`；首次启动游戏前若 Prefix 尚不存在，也先这样创建。程序真正需要时 Wine 会再次询问。

## 4. 模板（FR-PFX-09）

模板是一组可重复应用的配置步骤，存储为 JSON，内置并允许用户自定义：

| 模板 | 内容 |
|---|---|
| 默认 | 无额外步骤 |
| Galgame（日文） | 区域 `ja_JP.UTF-8`；安装用户字体库中的 CJK 字体并设置日文字体替换；依赖可选（如视频播放相关的 `quartz`、`lavfilters`，按需勾选） |
| Galgame（中文汉化版） | 区域 `zh_CN.UTF-8`；中文字体替换 |
| 老游戏 | 可选 `d3dx9`、`vcrun2005~2010`、32 位 Wine Prefix（仅 Wine） |

新游戏的模板选择顺序：用户手动选择 > 自动推断（线索判定为视觉小说/日文游戏时建议 Galgame 模板，需确认）> 全局默认模板。

### 4.1 自定义模板

- **内容**：名称、区域、字体替换方案（不替换、日文、中文）、winetricks 依赖、环境变量。DLL 覆盖写在环境变量 `WINEDLLOVERRIDES` 里，不另设字段。模板只改 Prefix 和它的启动设置，不碰游戏文件（需求 C-6）。
- **应用**：与内置模板相同的后台任务（§12.1），最后把环境变量合并进 Prefix 的启动设置：模板里有的变量用模板的值，没有提到的保留原样。
- **管理**：“运行环境”页的“模板”标签页列出自己的模板和内置模板，每项下面一行写明应用后会做什么，并显示用于几个 Prefix。
  - 自己的模板可以新建、编辑、复制、导出、删除；内置模板只能复制后修改，或导出。
  - 编辑对话框逐项检查：名称必填（最多 64 个字符），区域形如 `ja_JP.UTF-8`，依赖名只含 winetricks 用的字符，环境变量每行一个 `名称=值`（空行和 `#` 开头的行忽略）。有问题时说明原因，不能保存。
  - 游戏“运行环境”页的“存为模板”：把这个游戏 Prefix 当前的区域、字体方案（来自它应用过的模板）、已装的 winetricks 依赖和环境变量存成新模板，默认用游戏名命名。
- **视觉小说**：设置的“字体”中可以选视觉小说自动套用哪个模板，默认“自动”（按标题选 Galgame 日文或中文）。选中的模板被删除后回到“自动”。
- **存储**：`<config>/templates.json`（camelCase JSON，先写临时文件再改名）。导出的文件格式相同，只含一个模板；导入时每个模板都作为新模板加入（重新分配 Id），无效的跳过。文件损坏时改名为 `templates.json.corrupt-<时间>` 保留，不丢弃。
- **删除**：已经应用过的 Prefix 保留现有配置；它们的 `TemplateId` 不变，界面显示为“已删除的模板”。

## 5. 依赖安装（winetricks）

### 5.1 获取 winetricks

- 优先使用系统 `winetricks`；
- 否则下载官方脚本到 `<data>/tools/winetricks`（来源：`Winetricks/winetricks` 仓库），检查更新；
- winetricks 依赖的系统工具（`cabextract`、`unzip`、`7z` 等）缺失时给出提示。

### 5.2 执行方式

| Prefix 类型 | 命令 |
|---|---|
| Proton（umu） | `WINEPREFIX=<p> GAMEID=<id> PROTONPATH=<runner> umu-run winetricks -q <verbs>`（umu 支持直接运行 winetricks） |
| Proton（回退） | `WINEPREFIX=<p> WINE=<proton>/files/bin/wine WINESERVER=<proton>/files/bin/wineserver winetricks -q <verbs>` |
| Wine | `WINEPREFIX=<p> WINE=<runner>/bin/wine WINESERVER=<runner>/bin/wineserver winetricks -q <verbs>` |

- `-q` 无人值守；
- 依赖列表来自 `winetricks list-all` 的解析结果（缓存），在界面按类别展示（dlls/fonts/settings）；
- 已安装状态以 Prefix 根目录下 winetricks 自身维护的 `winetricks.log` 为准，与 `PrefixDependency` 同步，因此用户在 Vintner 外手动执行 winetricks 也能被识别。

## 6. 字体管理（FR-PFX-05）

galgame 在 Wine 下最常见的问题是缺少日文字体导致方块字或排版错位。

### 6.1 字体库

- 用户将字体文件（`.ttf/.ttc/.otf`）导入 Vintner 字体库，复制到 `<data>/fonts/`，解析字体名称（含本地化名称，如“ＭＳ ゴシック”）；
- 可选：一键下载开源 CJK 字体（如 Noto Sans/Serif CJK）；
- Vintner **不分发**任何专有字体（如微软字体），只提供导入入口。

### 6.2 安装到 Prefix

1. 将字体复制（或符号链接，可选）到 `drive_c/windows/Fonts/`；
2. 在注册表 `HKLM\Software\Microsoft\Windows NT\CurrentVersion\Fonts` 写入 `"<字体名> (TrueType)"="<文件名>"`；
3. 记录 `PrefixFont`。

### 6.3 字体替换

游戏自带的字体（汉化补丁的映射字体等）在启动前复制进游戏 Prefix，优先于这里的替换，见 modules/05 §2.5。

在 `HKCU\Software\Wine\Fonts\Replacements` 中把 Windows 常见字体名映射到已安装字体。提供预设映射表（数据文件维护），用户可编辑：

| Windows 字体名 | 默认替换为（用户可选） |
|---|---|
| MS Gothic / ＭＳ ゴシック、MS PGothic / ＭＳ Ｐゴシック、MS UI Gothic、Meiryo / メイリオ、Yu Gothic | 用户选择的日文无衬线字体 |
| MS Mincho / ＭＳ 明朝、MS PMincho / ＭＳ Ｐ明朝 | 用户选择的日文衬线字体 |
| SimSun / 宋体、Microsoft YaHei / 微软雅黑、SimHei / 黑体 | 用户选择的中文字体 |

## 7. 区域设置与转区（FR-PFX-06）

### 7.1 Linux

- 通过环境变量设置：`LANG=<locale>`、`LC_ALL=<locale>`；Wine 据此确定 ANSI 代码页（`ja_JP` → CP932），解决 Shift-JIS 乱码；
- **Proton 还要设置 `HOST_LC_ALL`**：Steam 会把 `LC_ALL` 设为 `C`，Proton 脚本因此丢弃 `LC_ALL`，只在 `HOST_LC_ALL` 存在时用它恢复。只设 `LC_ALL` 等于没设（实测：路径中的中文变成 `?`，游戏找不到数据文件）；
- 可选时区 `TZ`（个别游戏校验时区）；
- **前置检查**：执行 `locale -a` 检查目标 locale 是否已生成；未生成时给出按发行版区分的修复说明（如 Arch 系编辑 `/etc/locale.gen` 后执行 `locale-gen`；Debian 系 `dpkg-reconfigure locales`；Fedora 安装对应 `glibc-langpack-*`）。Vintner 不自动执行需 root 的操作；
- **没有设置区域时按名称推测**（M6）：Windows 游戏的游戏、Prefix、全局都没有设置区域时，如果标题、目录名或启动的程序名（如 `BGI_CHS.exe`、`SakuraChs.exe`）里有明确标记，就使用推测的区域，并在启动日志中写明：
  - `汉化`/`简体`/`简中`/`中文版`/`CHS` → `zh_CN.UTF-8`；
  - `漢化`/`繁體`/`繁中`/`CHT` → `zh_TW.UTF-8`；
  - 含假名 → `ja_JP.UTF-8`；
  - 其余（包括只有汉字的标题）不推测。

  游戏“运行环境”页的区域选项：“自动”（Prefix 的设置，其次按名称推测，并显示当前结果）、“不设置”（保存为 `none`，沿用桌面区域，不继承也不推测）、具体区域。

  实测：《东方非想天则》汉化版不是视觉小说，不会套用 Galgame 模板。它沿用了桌面的 `zh_TW` 区域，文字按 Big5 解读，于是乱码。
- **启动时再检查一次**（M6）：无论区域设置来自游戏、Prefix 模板还是全局，启动前都用 `locale -a` 检查；缺失时在启动日志中写明、启动时提示用户（附各发行版的生成方法），日志页的诊断中也会列出。实测：系统没有 `ja_JP.UTF-8` 时，Wine 回退到英文代码页，日文对话框变成乱码。
- umu 模式下游戏运行在 Steam Linux Runtime 容器中，容器会尝试处理缺失的 locale；尚未实测，目前缺失时一律提示。

### 7.2 Windows

- 以**包装器**形式支持转区工具：
  - Locale Emulator：`LEProc.exe -run <exe> <args>`（默认配置）或 `LEProc.exe -runas <profileGuid> <exe> <args>`；
  - Locale Remulator、NTLEA 等：以“自定义包装器”方式配置命令模板；
- 转区工具路径由用户指定，或从其 GitHub Release 下载（Vintner 不内置）；
- 进程追踪需考虑转区工具“拉起目标进程后自身退出”的行为，见 M05。

## 8. DLL 覆盖与注册表（FR-PFX-07）

- DLL 覆盖有两种生效方式：
  - **运行时**：通过 `WINEDLLOVERRIDES` 环境变量（归入配置继承模型，推荐，不改 Prefix）；
  - **持久化**：写入 `HKCU\Software\Wine\DllOverrides`；
- 注册表修改：生成 `.reg` 文件（`Windows Registry Editor Version 5.00`，UTF-16LE）后用 `regedit /S` 导入；导入前导出对应键做备份到 `.vintner/backups/`，记录改动日志，支持回滚；
- 常用注册表开关（如渲染器、虚拟桌面、Wayland/X11 驱动选择）以可视化选项提供，背后是预设的 `.reg` 片段。

## 9. Prefix 工具（FR-PFX-03）

| 工具 | 执行 |
|---|---|
| Wine 配置 | `winecfg` |
| 注册表编辑器 | `regedit` |
| 任务管理器 | `taskmgr` |
| 命令行 | `wineconsole cmd` / 在终端中打开已设置好环境变量的 shell（检测用户终端） |
| 卸载程序 | `uninstaller` |
| 运行任意 exe | 文件选择后在该 Prefix 中运行（例如补丁、汉化工具） |
| 打开 `drive_c` | 系统文件管理器 |
| 结束所有进程 | `wineserver -k`（使用对应运行器的 wineserver） |

工具均通过与游戏相同的运行器与环境执行（Proton 模式经 umu），保证一致性。工具进程不计入游玩时长。

## 10. 共享 Prefix

- 创建时指定名称与运行器，`IsShared=true`；
- 游戏设置中可选择“使用共享 Prefix”；
- 同一共享 Prefix 中的游戏同时运行时，共用一个 wineserver，允许但给出提示；
- 删除共享 Prefix 前须先解除所有游戏的引用。

## 11. 备份与恢复（P2）

- 以 `tar.zst` 打包 Prefix（可排除 `drive_c/windows` 以减小体积，恢复时执行 `wineboot -u`）；
- 恢复前自动备份当前状态。

## 12. M2 实现状态

已实现：默认独立 Prefix（记录在首次查看/启动时创建，目录 `<data>/prefixes/<游戏标题>`，`OwnerGameId` 记录归属，切到共享后再切回仍使用原目录）、共享 Prefix 的创建/分配/删除（有游戏使用时拒绝删除）、运行器切换（跨 Proton/Wine 类型时改用另一个 Prefix，见 §3.2，降级只在启动日志中警告）、Prefix 工具（winecfg、regedit、taskmgr、control、uninstaller、运行任意 exe、打开 drive_c、`wineserver -k`）、winetricks（umu 模式使用 umu 自带，其余模式使用系统或下载的 winetricks，未初始化时先 `wineboot -u`）、`winetricks.log` 解析、区域设置（`LANG`/`LC_ALL` + `locale -a` 检查）、移除游戏时可选删除其 Prefix。

与设计的差异与遗留：

- Prefix 状态不入库，以 `drive_c` 是否存在判断（Uninitialized / Ready），`Broken` 尚未实现；
- `.vintner/prefix.json`、注册表改动记录与备份（§8）、32 位 Prefix 尚未实现；
- Prefix 目录和 Proton/Wine 目录可在“设置 → 安装与目录”中更改（`StorageService`，FR-GEN-03、FR-PFX-08）：
  - 更改只影响之后新建的；已有的留在原处继续可用（旧目录记在设置的 `PastDirectories` 中，扫描与删除检查都包含它们），也可以选择“移动过来”，之后随时能在同一行补做；
  - 选中非空的文件夹时，在其中新建 `Vintner/prefixes` 或 `Vintner/runners`；会先检查写入权限、符号链接和可执行权限（FAT、exFAT、`noexec` 挂载不可用），也不允许放进已有的 Prefix 或运行器里；
  - 移动是后台任务：有 Windows 游戏在运行时拒绝，移动期间不能启动 Windows 游戏；同一文件系统直接改名，跨文件系统用 `cp -a` 复制到 `*.vintner-moving` 再改名，全部成功后才删除原来的；装在 Prefix 里的游戏，其安装目录、启动文件和工作目录随之更新；
  - 导入备份时不改变本机的这两个目录；
- 模板（§4）、字体（§6）与 Windows 端转区（§7.2）在 M5 实现，见 §12.1。

### 12.1 M5 实现状态

**模板**

- 内置四种模板，另可自定义（§4.1）：
  - 默认；
  - Galgame（日文）：`ja_JP.UTF-8` + 日文字体替换；
  - Galgame（中文汉化版）：`zh_CN.UTF-8` + 中文字体替换；
  - 老游戏：winetricks `d3dx9`、`vcrun2008`。
- 应用模板是一个后台任务，依次执行：
  1. 初始化 Prefix，并等待 `wineserver -w`；
  2. 复制字体并导入注册表；
  3. 安装 winetricks 依赖；
  4. 写入区域设置与 `TemplateId`。
- 共享 Prefix 不会自动应用模板，可手动应用；外部 Prefix（如 Steam compatdata）不能应用模板。
- **自动应用**：新添加的 Windows 游戏若被判定为视觉小说（与元数据线索相同的规则），且其 Prefix 尚未应用过模板，就自动应用 Galgame 模板。标题含“汉化/漢化/中文/简体”，或只含汉字不含假名时，选中文模板，否则选日文模板。设置中可关闭自动应用；游戏的“运行环境”页也会提示建议的模板。

**字体**

- **来源**：
  - 系统字体目录：`/usr/share/fonts`、`/usr/local/share/fonts`、`$XDG_DATA_HOME/fonts`、`~/.fonts`；
  - Vintner 字体库 `<data>/fonts`，用户可在设置中导入。
- **解析**：只读取 OpenType `name`（nameID 1/16，Windows 平台，含本地化名称）与 `cmap` 表，支持 TTC。
- **判定**：同时含“あ、ア、漢”的字体算日文字体，同时含“汉、这、们”的算中文字体。
- **自动选择**：
  - 优先带地区标记（JP / SC）的字体；
  - 排除名称含字重词或 Mono 的字体；
  - 其余按名称最短、文件最小排序。
  用户也可在设置中分别指定日文无衬线、日文衬线与中文字体。
- **安装到 Prefix**：
  1. 把字体文件复制到 `drive_c/windows/Fonts`（不使用符号链接）；
  2. 生成 `.reg` 文件（UTF-16LE 带 BOM），用 `regedit /S` 导入：`HKLM\…\Fonts` 登记字体，`HKCU\Software\Wine\Fonts\Replacements` 写入替换规则；
  3. Prefix 记录 `InstalledFonts` 与 `FontReplacements`。
- 一键下载 Noto CJK 尚未实现。Vintner 不附带任何字体。

**Windows 转区**

- 设置中填写 `LEProc.exe` 路径后，游戏详情的“设置”页可开启 Locale Emulator。
- 开启后，启动命令包装为 `LEProc.exe -run <exe> <args>`，以日文区域运行，启动预览中有说明。
- Locale Emulator 启动游戏后自身会退出，这种情况由 M05 的进程追踪处理。

## 13. 测试要点

- 布局识别：umu 布局、Proton compatdata 布局、纯 Wine 布局、迁移来的 Steam compatdata；
- `winetricks.log` 解析与状态同步；
- `.reg` 生成的编码与转义（反斜杠、引号、非 ASCII 字体名）；
- locale 检测在缺失 locale 时的提示。
