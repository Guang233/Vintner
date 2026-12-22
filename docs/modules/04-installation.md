# M04 游戏安装

对应需求：FR-INS-*

## 1. 背景

Linux 无法直接运行 Windows 安装程序，因此“安装”必须由 Vintner 在目标 Prefix 中完成。galgame 尤其常见：安装程序（setup.exe）、压缩包（文件名常为 Shift-JIS 编码）、光盘镜像（iso/mdf）。Windows 平台同样提供安装与压缩包流程，以统一体验。

## 2. 支持的安装来源

| 来源 | Linux | Windows | 优先级 |
|---|---|---|---|
| 安装程序 exe / msi | 在 Prefix 中运行 | 直接运行 | P0 |
| 压缩包 zip / 7z / rar（含分卷） | 解压到目标目录 | 同左 | P1 |
| 光盘镜像 iso（及 mdf/mds、cue/bin） | 挂载或解压后运行其中的安装程序 | 挂载 | P2 |
| 已安装的游戏目录 | 直接添加（见 M01） | 同左 | P0 |

## 3. 安装程序流程

```
选择安装程序 → 选择/新建 Prefix（应用模板，含区域设置——日文安装程序需日语区域）
  → 快照（安装前）
  → 在 Prefix 中运行安装程序（追踪进程直到全部退出，同 M05）
  → 快照（安装后）→ 差异分析 → 主程序候选
  → 用户确认主程序与游戏名称 → 创建 Game → 元数据匹配
```

### 3.1 快照与差异

安装程序可能把游戏装到任意位置，需要定位安装结果：

| 依据 | 方法 |
|---|---|
| 快捷方式 | 扫描 `drive_c/users/<user>/Desktop`、`AppData/Roaming/Microsoft/Windows/Start Menu` 及 `drive_c/users/Public/` 下对应目录中**新增**的 `.lnk`，解析目标路径与参数（最可靠） |
| 卸载信息 | 对比注册表 `HKLM\Software\Microsoft\Windows\CurrentVersion\Uninstall`（及 `WOW6432Node`）新增项，读取 `DisplayName`、`InstallLocation`、`DisplayIcon` |
| 文件差异 | 对比 `drive_c/Program Files*`、`drive_c/` 一级目录下新增的目录与 exe |

快照只记录路径、大小与修改时间，不做内容哈希，保证速度。Windows 平台使用同样的三种依据（真实的开始菜单、桌面与注册表）。

候选主程序综合以上结果，再经 M01 §2.3 的打分排序，供用户确认。`.lnk` 的参数直接作为启动项参数。

### 3.2 安装到 Prefix 外部

用户可选择让游戏安装到 Prefix 之外（如共享游戏盘）：Linux 上通过 Wine 驱动器映射（`dosdevices/` 下新增盘符链接，如 `g: -> /mnt/games`），在安装程序中选择该盘符。映射记录在 Prefix 元信息中。

### 3.3 特殊处理

- **msi**：使用 `msiexec /i <file>` 运行；
- **安装程序要求重启**：安装程序结束后检查它是否留下了下次启动才做的事（注册表的 `PendingFileRenameOperations`、`RunOnce`、`RunServicesOnce`，以及 `wininit.ini`）。有就执行 `wineboot -r` 模拟重启并等它做完，再进入差异分析，这样分两段的安装程序也能找全文件。第二段又要求重启时再来一次，最多 3 次。失败只记录日志，因为 Wine 下次启动时也会做这些事。不看退出码：3010 在 Linux 上会变成 194，多数安装程序也不返回它；
- **多张光盘**：安装程序提示换盘时，用户在界面中“更换光盘”，Vintner 更新挂载映射；
- **安装程序无法正常退出**（残留后台进程）：提供“安装已完成”按钮，手动进入差异分析；
- 安装过程中的输出写入任务日志。

## 4. 压缩包流程

```
选择压缩包 → 选择目标目录 → 检测文件名编码 → 解压（进度、可取消）
  → 若解压结果中只含安装程序 → 转入 §3
  → 否则 → 主程序识别 → 创建 Game
```

### 4.1 文件名编码

- zip 条目未设置 UTF-8 标志（general purpose bit 11）时，文件名为本地代码页编码，常见 Shift-JIS（CP932）与 GBK（CP936）；
- 检测策略：分别用 UTF-8、CP932、CP936、Big5 解码所有文件名，按“无非法序列 + 字符分布合理（假名/常用汉字比例）”打分，选择最高者，并允许用户在预览中手动切换；
- 需要注册 `CodePagesEncodingProvider`；
- 7z / rar 内部使用 Unicode 文件名，无需处理。

### 4.2 其他

- 支持分卷（`.part1.rar`、`.7z.001`、`.zip`+`.z01`）；
- 加密压缩包提示输入密码；
- 解压同样执行路径穿越检查；
- 可选：解压成功后删除压缩包。

## 5. 光盘镜像（P2）

| 平台 | 方式 |
|---|---|
| Linux | 优先通过 `udisksctl loop-setup` + `udisksctl mount` 免 root 挂载 iso；不可用时用 7z 解压到临时目录；在 Prefix 的 `dosdevices` 中映射为光驱盘符（如 `d:`），保证安装程序和需要光盘的游戏能找到 |
| Windows | PowerShell `Mount-DiskImage` 挂载 |

mdf/mds、cue/bin 等格式优先尝试解压；需要光盘校验（DRM）的游戏不在支持范围内。

## 6. 测试要点

- 快照差异：模拟安装产生 `.lnk` 与卸载注册表项的 Prefix 样本；
- `.lnk` 解析（含 Unicode 路径、相对路径、参数）；
- zip 文件名编码检测：CP932、GBK、UTF-8 混合样本；
- 分卷与加密压缩包。

## 7. M5 实现状态

**入口**：游戏库的“安装游戏”与“从压缩包导入”菜单；添加游戏时选中的文件若是安装程序、压缩包或 `.lnk`，也会自动转入对应流程。

**安装程序**

- Linux 上可为游戏新建 Prefix，也可选择已有 Prefix；新建时可选模板，日文名称的安装程序默认建议 Galgame 模板，模板会先于安装程序应用。
- 运行方式：
  - msi 文件用 `msiexec /i` 运行；
  - 运行时设置 Prefix 的区域；
  - 用 `WINEDLLOVERRIDES=winemenubuilder.exe=d` 禁止 Wine 在宿主桌面生成菜单项。
- 安装程序退出后会等待 `wineserver -w`；若有残留进程，可点击“安装已完成”直接进入差异分析。
- **差异分析**综合三种依据：
  - 新增的 `.lnk`：自行解析 MS-SHLLINK，含 Unicode/ANSI 路径与参数；
  - `system.reg` 中新增的卸载项：解析 Wine 注册表文本，含 `\xNNNN` 转义；
  - `Program Files*` 与 `drive_c` 下新增的目录。
  Windows 路径通过 `dosdevices` 映射为宿主路径，路径段大小写不敏感。
- 候选按来源与 M01 主程序打分排序；用户可手动选择程序；`.lnk` 中的参数会写入启动项。
- 用户中途取消且尚未得到结果时，会删除新建的 Prefix。
- Windows 平台使用真实的开始菜单、桌面、Program Files 与注册表卸载项，不涉及 Prefix。

**压缩包**

- 使用 SharpCompress 处理 zip、7z、rar，支持分卷（`.partN.rar`、`.7z.001`、`.z01`）与加密包。
- 文件名编码：
  - 检查时以 Latin-1 读取原始字节，对 UTF-8、Shift-JIS、GBK、Big5 分别按常用字符区间打分；
  - 对话框中可切换编码并预览文件名；
  - 只对未设置 UTF-8 标志的 zip 生效。
- 解压位置：
  - 默认解压到设置中的“游戏目录”（默认 `~/Games`）；
  - 压缩包只有一个顶层文件夹时直接解压，名称冲突时加序号；
  - 否则解压到以压缩包命名的新文件夹。
- 每个条目都做路径穿越检查；可选择解压后删除压缩包（包括全部分卷）。
- 解压完成后按 M01 的规则识别主程序并打开“添加游戏”；若只找到安装程序，可在对话框中直接运行它。

**留待后续**

- 安装到 Prefix 外部（§3.2）；
- 多光盘换盘；
- 光盘镜像（§5）。

