# M05 游戏启动与进程追踪

对应需求：FR-RUN-*、FR-CFG-*；为 [M08 时长统计](08-playtime.md) 提供会话边界

本模块是运行器、Prefix、Steam、时长统计的交汇点。核心难点：**准确判断“游戏何时真正开始、何时真正结束”**。启动器拉起主程序后自身退出、Proton 的多层进程、Steam 的异步启动，都会让“直接等待子进程退出”失效。

## 1. 启动状态机

```
Idle → Preparing（准备环境：下载/创建 Prefix/应用模板）
     → Launching（进程已创建，等待游戏进程出现）
     → Running（会话开始计时）
     → Stopping（用户请求停止，可选）
     → Ended（会话写入）
任一阶段失败 → Failed（展示错误 + 查看日志）
```

- 会话开始时间 = 进入 `Running` 的时刻，**准备环境的时间不计入游玩时长**；
- 同一游戏处于非 `Idle/Ended/Failed` 状态时禁止再次启动（FR-RUN-07）。

## 2. 启动计划（Launch Plan）构建

### 2.1 步骤

1. **解析有效配置**：按 [数据模型 §3](../03-data-model.md#3-配置继承模型) 合并 全局 → 运行器 → Prefix → 游戏 → 启动项；
2. **前置依赖**（作为任务提交到 TaskQueue，失败即中止）：
   - 解析运行器引用并确保已安装；确保 umu 可用（Proton）；
   - 确保 Prefix 为 `Ready`（必要时初始化，见 M03）；
   - 检查包装器可执行文件是否存在（`gamescope`、`mangohud` 等），缺失时提示；
   - 检查区域设置是否可用（M03 §7）；
3. **组装命令**（参数数组，不经 shell）：

   ```
   [包装器链…] [运行器命令] <可执行文件> [启动项参数] [附加参数]
   ```

   | 游戏类型 | 运行器命令 |
   |---|---|
   | Translated + Proton | `umu-run`（或回退：`<proton>/proton waitforexitandrun`） |
   | Translated + Wine | `<runner>/bin/wine` |
   | Native（Linux） | 无，直接执行 |
   | Native（Windows） | 无；若启用转区包装器则为 `LEProc.exe -run` 等 |
   | Steam | 特殊：见 §5 |

4. **环境变量**：继承 Vintner 自身环境（剔除 Vintner 内部变量）→ 叠加运行器变量（M02 §7）→ 叠加有效配置中的环境变量 → 注入标记变量 `VINTNER_GAME_ID`、`VINTNER_SESSION_ID`；
5. **工作目录**：默认为可执行文件所在目录（很多游戏依赖相对路径）。

### 2.2 包装器链

包装器定义（数据文件维护，可自定义）包含：可执行文件、参数模板、是否需要 `--` 分隔、**层级序号**。组装时按层级排序，保证常见组合的正确嵌套，例如：

```
gamemoderun  gamescope -W 2560 -H 1440 -f --  mangohud  umu-run Game.exe
  (外层)          (显示层，需 --)              (叠加层)   (运行器)
```

预置包装器：`gamemoderun`、`gamescope`、`mangohud`、`obs-gamecapture`、`prime-run`/PRIME 环境变量（双显卡）、Locale Emulator（Windows）。

### 2.3 兼容 Steam 的 `%command%` 写法（FR-CFG-04）

用户可直接粘贴 Steam 社区/ProtonDB 上的启动选项：

- 以类 shell 词法解析（支持单双引号与反斜杠转义，**不做**变量展开与命令替换）；
- 含 `%command%` 时：其前方形如 `KEY=VALUE` 的词 → 环境变量；其余前方词 → 外层包装器；后方词 → 追加参数；
- 不含 `%command%` 时：整串视为追加参数（与 Steam 行为一致）；
- 解析结果并入有效配置，在启动预览中逐项展示。

高级选项“通过 shell 执行”（NFR-SEC-03 例外）：用 `/bin/sh -c` 执行，用户需显式开启。

#### 2.3.1 图形化启动选项

游戏详情「运行环境」页的「启动选项」把常用设置做成开关、下拉框和数字框，打开即自动写进游戏层的启动参数（`CommandTemplate`）；也可以直接编辑这一行，开关随之更新。参考 ProtonPlus 的启动选项目录，但只保留常用项：

| 分组 | 选项 | 写入 | 适用 |
|------|------|------|------|
| 显示（gamescope） | 在 gamescope 中运行；输出/游戏分辨率（`-W -H` / `-w -h`）、全屏 `-f`、无边框 `-b`、缩放方式 `-S`、缩放滤镜 `-F`、帧率上限 `-r`、锁定鼠标 `--force-grab-cursor`、HDR `--hdr-enabled` | `gamescope … --` | 所有 Linux 游戏；子项仅在开启 gamescope 时显示 |
| Proton | 原生 Wayland、WineD3D、禁用 NTSync/fsync/esync、HDR | `PROTON_*=1` | 仅 Proton |
| 图形（DXVK） | 叠加信息 `DXVK_HUD`、帧率上限 `DXVK_FRAME_RATE` | 环境变量 | Wine 与 Proton |
| 性能与显卡 | GameMode、MangoHud、NVIDIA 独显（PRIME 三个变量）/ `DRI_PRIME=1` | 包装器 / 环境变量 | 所有 Linux 游戏；独显项仅在检测到两块 GPU 时显示 |

规则：

- 行的结构为 `环境变量… [外层包装器] [gamescope 参数 --] [包装器] %command% 游戏参数`（`LaunchOptionsLine`）。编辑器不认识的变量、包装器、gamescope 参数和游戏参数都原样保留；
- 同一选项的其他写法也能识别（`--output-width=1920`、`/usr/bin/gamescope`），改动时就地替换为短写法；
- 不适用的选项（如 Wine 运行器下的 Proton 选项）隐藏，但已经写在行里的仍显示，便于关闭；
- 旧版单独保存的 GameMode/MangoHud/gamescope 设置载入时并入这一行，保存后清除旧字段；
- 各 Proton 构建认识的变量不同，不认识的会被忽略。选中的构建在 `proton` 脚本和 `wineserver` 中都没有某个变量时，在选项下注明“不支持，开启后没有效果”（`ProtonOptionSupport`）；选项仍可设置，换构建后生效。例：Proton-CachyOS 11 没有 `PROTON_ENABLE_HDR`；
- 启动时检查行中的 gamescope/gamemoderun/mangohud 是否已安装，缺失时报 `WrapperNotFound`，而不是进程启动失败；
- 启动配置（profile）里单独填写的命令模板按层级覆盖游戏层的这一行；游戏层的又取代全局的。界面在两处都写明实际生效的是哪一行：「运行环境」页列出单独填写了启动选项的启动项（附前往按钮），并说明全局启动选项是否用于这个游戏；「启动设置」页说明留空时用哪一行、填写后取代哪一行；
- **DLL 覆盖**（仅 Wine 与 Proton）：每行一个 DLL 名称和加载方式（优先游戏自带 `n,b`、优先 Wine `b,n`、只用游戏自带 `n`、只用 Wine `b`、禁止加载），写入这一行的 `WINEDLLOVERRIDES`；直接编辑这一行时列表随之更新。Vintner 自动优先使用的游戏自带 DLL（§2.5）会列出，添加同名条目可以改变。启动时与 Prefix 等其他层级设置的覆盖按 DLL 合并，这一行优先（`DllOverrides`）。

### 2.4 启动预览（FR-CFG-06）

不启动，仅展示：最终参数数组（可复制为 shell 命令）、与当前环境不同的环境变量、每一项的来源层级、将要执行的前置任务。

### 2.5 启动前准备（M6）

在真实游戏上发现的问题，启动 Wine/Proton 游戏前统一处理（`LaunchPreparation`）：

- **创建 Prefix 目录**：不用 umu 直接运行 Proton 时，Proton 要在 `STEAM_COMPAT_DATA_PATH` 里创建 `pfx.lock`，目录不存在就直接报 `FileNotFoundError` 退出。之前每个新游戏的第一次启动都会因此失败。
- **Enigma Virtual Box 打包的可执行文件（Proton 本身的问题，Vintner 不处理）**：汉化补丁常用 Enigma Virtual Box 把补丁文件打包进 exe。实测的两个问题都只出在部分 Proton 上，换 Proton 版本即可：
  - GE-Proton（10 和 11 都是）会把这类 exe 放到别的地址，游戏一访问绝对地址就崩溃：《素晴日》汉化版 `BGI-CHS.exe` 报 `page fault on read access to 00503734`，《千恋＊万花》汉化版 `SenrenBankaCHS.exe` 报 `0x007ad930`。Proton-CachyOS 11、DW-Proton 11 能直接运行原版 exe。
  - Proton 10 读不到 Enigma 打包文件的大小，《千恋＊万花》汉化版的 `config.tjs` 读空后报 `Member "KAGWindow_config" does not exist`；Proton 11 正常。排查时注意：只有从游戏目录启动时 Enigma 才接管这些文件，从别的目录启动读的是原版日文脚本，看起来能运行。
  - 曾经的做法（已删除）：先是另存一份 `<名称>.vintner.exe` 副本来启动，后来改为备份原文件，再在原文件上清掉 ASLR 标志。两种做法都会改动用户的游戏目录，而且用户看不到改了什么。原则是 Vintner 不修改游戏文件，Proton 自身的问题交给用户选择 Proton 版本解决，和 Steam 一样。
- **游戏自带的代理 DLL**：
  - 汉化补丁、插件加载器常把 `version.dll`、`winmm.dll`、`dinput8.dll`、`dsound.dll`、`winhttp.dll` 放在 exe 旁边，让 Windows 先加载它们。Wine 对这些系统 DLL 默认用自己的内置版本，补丁就不会运行。实测《千恋＊万花》目录里的 `version.dll` 是去码补丁（KirikiriTools），从 `unencrypted` 目录加载替换的图片。
  - 处理方式：exe 所在目录里有这些 DLL（不分大小写）时，在 `WINEDLLOVERRIDES` 里加上 `<名称>=n,b`（先用游戏自带的，失败再用 Wine 的）。用户在启动设置里已经为某个 DLL 设过的值优先，不覆盖。
  - `d3d9`、`dxgi` 等图形 DLL 不处理，它们由 DXVK 提供。
- **游戏自带的字体**：
  - 汉化补丁常自带一个“映射字体”：把汉字放在日文编码的位置上，再用常见字体名命名。《素晴日》汉化版的 `font.ttf` 名为 SimHei（黑体），说明里要求“运行游戏前请安装 font.ttf，否则会乱码”。没装时 Wine 用 galgame-zh 模板替换成的普通黑体来画，对话就成了乱码，菜单不受影响。
  - 处理方式：把 exe 所在目录和其中 `font`、`fonts`、`字体` 等子目录里的 `.ttf`、`.ttc`、`.otf` 复制进游戏 Prefix 的 `C:\windows\Fonts`。Wine 会直接加载这个目录里的字体，不需要登记注册表；同名字体已经存在时，Wine 会跳过 `Fonts\Replacements` 里对它的替换（日志里是 `"SimHei" is available. Skip this replacement.`）。
  - 已复制过的（大小和修改时间相同）不再复制。共享 Prefix 里已有另一个同名文件时，新文件改名为 `<名称>-<8 位哈希>.ttf`，不覆盖别的游戏的字体。Prefix 还没初始化时只在日志里说明，下次启动再装。
  - 可在游戏的“运行环境”页关闭（仅在游戏自带字体时显示）。关闭时同时删除 Vintner 已复制到独立 Prefix 的副本；共享 Prefix 中的保留，其他游戏可能需要。
- **区域设置**：Proton 需要 `HOST_LC_ALL`（modules/03 §7）；系统缺少所需 locale 时在启动时提示。
- 这些处理都写在启动日志开头（`Executable:`、`Removed:`、`DLLs:`、`Fonts:`、`Warning:` 行）。
- 游戏自己写的日志附在启动日志末尾。UTF-16 的日志（如 Kirikiri 的 `savedata/krkr.console.log`）按 UTF-16 解码，不再每个字之间夹一个空字符。

另外，Proton 脚本本身（`python3 …/proton waitforexitandrun …`）不算游戏进程，Proton 启动失败时不会记下几秒的游玩时间。

## 3. Linux 进程启动与追踪

### 3.1 启动方式

**首选：systemd 用户作用域（scope）**

```
systemd-run --user --scope --collect --unit=vintner-<sessionId> \
            --description="Vintner: <游戏名>" -- <命令…>
```

- 游戏及其所有后代（包括脱离父进程的 wineserver、双 fork 的守护进程）都位于同一个 cgroup：`/sys/fs/cgroup/.../app.slice/vintner-<sessionId>.scope/`；
- 不依赖进程树与环境变量，Steam Linux Runtime 容器（bwrap）不改变 cgroup，因此对 umu 也有效；
- 启动前检测 `systemd-run` 与用户 systemd 实例可用（`systemctl --user is-system-running` 可返回结果）。

**回退：环境标记扫描**（无 systemd 的发行版）

- 直接启动进程；
- 每轮轮询遍历 `/proc/<pid>`（仅当前用户的进程），读取 `/proc/<pid>/environ` 查找 `VINTNER_SESSION_ID=<id>`；环境变量会被所有后代继承，包括 Wine 进程；
- 风险：个别包装器或容器可能清空环境，需在兼容性测试中验证；在日志中标注所用追踪方式。

### 3.2 输出重定向

游戏的 stdout/stderr **直接写入启动日志文件**（日志文件描述符由子进程继承），而不是通过管道连到 Vintner。原因：若 Vintner 在游戏运行中退出，管道写端会收到 `SIGPIPE`/`EPIPE`，可能导致游戏崩溃。日志文件设大小上限（默认 20 MB，超出截断尾部）。

### 3.3 “游戏进程”判定

cgroup（或标记扫描结果）中存在的进程分为两类：

| 类别 | 例子 | 作用 |
|---|---|---|
| 基础设施进程 | `wineserver`、`services.exe`、`winedevice.exe`、`plugplay.exe`、`svchost.exe`、`rpcss.exe`、`explorer.exe`（无窗口的桌面进程）、`conhost.exe`、`tabtip.exe`、Proton 的 `steam.exe` 桩程序、`pressure-vessel*`、`srt-bwrap`、`umu-run`/python、`reaper`、包装器进程自身 | 不代表游戏在运行 |
| 游戏进程 | 其他所有进程 | 代表游戏在运行 |

- 进程名取 `/proc/<pid>/cmdline` 首参数的文件名（Wine 进程为 Windows 路径，如 `C:\Game\Game.exe`），对 `comm` 截断（15 字符）做兜底；
- 基础设施清单放在数据文件中，可更新；
- **开始**：首次出现游戏进程 → `Running`；
- **结束**：游戏进程数持续为 0 达到去抖时间（默认 5 s，用于跨过“启动器退出 → 主程序启动”的间隙）→ 会话结束时间取最后一次看到游戏进程的采样时刻；若整个进程树都已退出则立即结束，结束时间取当前采样时刻（最多多计一个轮询间隔，默认 2 s，避免短会话被记为 0）；
- 结束后基础设施进程通常自行退出；若 60 s 后仍残留，对 Wine/Proton 游戏执行该 Prefix 的 `wineserver -k` 清理（可在设置中关闭）。

### 3.4 监测机制

- cgroup 方式：监听 `cgroup.events` 中的 `populated` 字段（inotify），并以 2 s 间隔读取 `cgroup.procs` 进行分类；
- 回退方式：2 s 间隔扫描；
- 每次扫描开销需控制在毫秒级（NFR-PERF-02）。

### 3.5 停止游戏（FR-RUN-03）

1. Wine/Proton 游戏：先执行 `wineserver -k`（使用对应运行器）以让 Wine 进程有序退出；原生游戏：向游戏进程发送 `SIGTERM`；
2. 10 s 后仍有残留：cgroup 方式写入 `cgroup.kill`（内核 ≥ 5.14）或 `systemctl --user kill --signal=SIGKILL vintner-<id>.scope`；回退方式逐个 `SIGKILL`。

### 3.6 重新接管（FR-PT-02）

Vintner 启动时，对数据库中 `State=Running` 的会话：

- 若对应 scope 仍存在（`systemctl --user list-units 'vintner-*.scope'`）或扫描到带该会话标记的进程 → 重新接管，继续追踪；
- 否则 → 按最后心跳时间结束会话，标记为 `Recovered`（见 M08）。

## 4. Windows 进程启动与追踪

### 4.1 Job Object

1. 创建**命名** Job Object：`Local\Vintner-<sessionId>`（不设置 `KILL_ON_JOB_CLOSE`，Vintner 退出不影响游戏；也不允许 breakaway）；
2. 以 `CREATE_SUSPENDED` 调用 `CreateProcessW`，`AssignProcessToJobObject` 后再 `ResumeThread`（.NET `Process.Start` 无法挂起创建，需 P/Invoke）；
3. 将 Job 关联到 I/O 完成端口，接收 `NEW_PROCESS`、`EXIT_PROCESS`、`ACTIVE_PROCESS_ZERO` 消息；
4. 所有后代进程（包括 Locale Emulator 拉起的目标进程、启动器拉起的主程序）自动进入同一个 Job；
5. 游戏进程判定与去抖规则同 Linux（基础设施清单不同：`LEProc.exe`、各类启动器等可配置）；
6. 停止：`TerminateJobObject`；
7. 重新接管：Vintner 重启后通过名称 `OpenJobObject` 重新打开（Job 在有进程存活时一直存在）。

stdout/stderr 通过 `STARTUPINFO` 直接继承日志文件句柄。

### 4.2 需要管理员权限的游戏

`CreateProcessW` 返回 `ERROR_ELEVATION_REQUIRED (740)` 时：

- 改用 `ShellExecuteEx`（`runas`）启动并获取进程句柄，此时无法放入 Job；
- 回退为**快照追踪**：每 2 s 用 Toolhelp32 快照，按父子关系 + “镜像路径位于游戏安装目录内”判定游戏进程；
- 在会话中标记追踪方式，便于排查误差。

## 5. Steam 游戏

### 5.1 启动

| 平台 | 方式 |
|---|---|
| Linux（原生 Steam） | `steam steam://rungameid/<appid>`（或 `xdg-open`） |
| Linux（Flatpak Steam） | `flatpak run com.valvesoftware.Steam steam://rungameid/<appid>` |
| Windows | `ShellExecute("steam://rungameid/<appid>")` |

启动方式由 M07 中检测到的 Steam 安装类型决定。

### 5.2 追踪

| 平台 | 方式 |
|---|---|
| Linux | 扫描 `/proc`，查找命令行包含 `SteamLaunch` 与 `AppId=<appid>` 的 `reaper` 进程（Steam 用它包裹每个游戏的进程树）；该进程存在即为运行中。兜底：查找环境中 `SteamAppId=<appid>` 的进程 |
| Windows | 读取注册表 `HKCU\Software\Valve\Steam\Apps\<appid>` 下的 `Running` 值（1 = 运行中），以 `RegNotifyChangeKeyValue` 监听变化，并辅以轮询 |

- 发出启动请求后进入 `Launching`，等待游戏出现。Steam 可能先更新游戏或先启动客户端，因此**不设硬超时**：超过 60 s 后界面显示“等待 Steam…”并提供“取消等待”；
- 停止：Linux 向 `reaper` 进程树发送 `SIGTERM`；Windows 结束 `Running` 对应的游戏进程（按安装目录匹配）。

### 5.3 外部启动检测（可选，P1）

开启后，Vintner 在后台（托盘）持续以低频率（5 s）检测已导入的 Steam 游戏，即使用户直接从 Steam 客户端启动，也能记录会话。对非 Steam 游戏按安装目录匹配的外部启动检测列为 P2。

## 6. 启动前/退出后脚本（P2）

- 以用户指定的可执行文件或脚本执行，传入环境变量 `VINTNER_GAME_ID`、`VINTNER_GAME_NAME`、`VINTNER_INSTALL_DIR`、`VINTNER_PREFIX`；
- 启动前脚本失败（非零退出码）可配置为中止启动；均有超时（默认 60 s）。

## 7. 启动日志（FR-RUN-05）

每次启动生成 `<state>/logs/games/<gameId>/<timestamp>.log`。日志是为了排查问题，所以除了游戏输出，还要把排查需要的环境写清楚，并在结束后给出诊断。

```
=== Vintner launch log ===
Time / Game / Profile / Session
System:    Vintner 0.1.0 (859e309), Arch Linux, X64, .NET 11.0.0, zh-TW, Asia/Taipei, wayland on niri, x86-64-v3
Kernel:    7.3.1-1-cachyos
GPU:       NVIDIA (10de:2684) nvidia          ← /sys/class/drm，每张显卡一行
NVIDIA:    driver 620.85.02
Vulkan:    intel, nvidia, radeon              ← 已安装的 Vulkan 驱动（ICD）；没有时明确写出
Runner:    Proton-GE Latest [GE-Proton11-6] (proton:steam:Proton-GE Latest) at <路径>   ← 方括号里是 version 文件给出的实际版本，与显示名相同时省略
Prefix:    <路径> (64-bit)
Components: DXVK 2.7.1                         ← 装进 Prefix 的组件
Mode:      umu (...)
Debug:     debug launch (...)                 ← 仅调试启动
Directory / Command
Environment (non-inherited): KEY=VALUE ...（凭据类变量脱敏）
=== Output ===
<游戏 stdout/stderr>
=== Ended: reason=Exited, exit code=139 (killed by SIGSEGV, segmentation fault), ran for 00:00:04, played=00:00:00 ===
=== Files the game wrote during this session ===
  <路径> (<大小>)
--- last 80 lines of <路径> ---
...
--- end of <文件名> ---
=== Diagnosis ===
- crash in Wine: page fault on read access to 00000000 at address 0040123A
- d3dx9_43.dll is missing (needed by Z:\games\vn\game.exe); winetricks verb: d3dx9
```

**M6 实现**

- **默认就记录 Wine 的报错**：
  - 游戏启动时设置 `WINEDEBUG=fixme-all,+msgbox`，保留 `err`（缺少 DLL、崩溃），去掉刷屏的 `fixme`，并记录消息框的文字：很多游戏只在弹窗里说明为什么无法启动，关掉弹窗后以代码 0 退出；
  - `DXVK_LOG_LEVEL=info`：启动时记录显卡、驱动、功能级别；`DXVK_LOG_PATH=none`：只写到 stderr，不在游戏目录生成 `d3d11.log`；
  - `VKD3D_DEBUG=err`。
  - Proton 在这些变量未设置时会全部关掉（`WINEDEBUG=-all`），所以要由 Vintner 设置。游戏、Prefix 等层级里用户自己设置的同名变量优先。
  - winetricks 和 Prefix 工具仍然使用 `-all`。
- **调试启动**（游戏右键菜单、详情页“日志”页）：
  - 只对这一次启动生效；
  - 设置与 `PROTON_LOG=1` 相同的一组变量：`WINEDEBUG=+timestamp,+pid,+tid,+seh,+unwind,+threadname,+debugstr,+loaddll,+mscoree,+msgbox`、`DXVK_LOG_LEVEL=info`、`VKD3D_DEBUG=warn`、`VKD3D_SHADER_DEBUG=fixme` 等；
  - 输出仍写进本次启动日志，而不是 `PROTON_LOG` 的 `~/steam-<appid>.log`。
- **游戏自己的日志**：
  - 很多引擎把调用堆栈写在自己的文件里，而不是打印出来，例如 Ren'Py 的 `traceback.txt`、`errors.txt`，Unity 的 `Player.log`（在 Prefix 的 `AppData/LocalLow` 下），以及崩溃转储；
  - 游戏结束后，在游戏目录、工作目录（深 3 层）和 Prefix 中各用户的 `AppData/Roaming|Local|LocalLow`、`Documents`、`Saved Games`（深 3 层）中，查找本次运行期间修改过的 `*.log`、`traceback.txt`、`errors.txt`、`log.txt`、`*crash*.txt`、`*.dmp` 等；
  - 跳过 `Temp`、`Microsoft`、`windows` 等目录，最多扫描 3000 个目录，最多列出 12 个文件；
  - 文本文件附上最后 80 行；编码按 UTF-8 / Shift-JIS / GBK / Big5 自动判断。
- **诊断**（`LaunchLogAnalyzer`）。游戏结束后分析本次日志，结论写进日志末尾，界面上用当前语言显示：

| 发现 | 依据 | 说明 |
|---|---|---|
| 缺少 DLL | `err:module:import_dll Library X.dll (which is needed by …) not found` | 常见 DLL 给出对应的 winetricks 组件（d3dx9、vcrun2022、quartz、xact 等） |
| 路径中的字符 | 缺少的 DLL 带完整路径，且路径含非 ASCII 字符 | 汉化补丁的加载器（如《樱花，萌放。》的 `SakuraChs.exe`）把 DLL 的完整路径以 GBK 写进游戏的导入表，Wine 在这里只认 ASCII，任何运行器都会失败。通知和卡片提供“改用英文路径启动”：保存到游戏设置（`AsciiPath`）并重新启动。Vintner 在数据目录 `links/<游戏 ID>` 建立指向游戏目录的符号链接，从链接启动；不改动游戏目录。可在“运行环境”标签关闭 |
| Wine 中崩溃 | `wine: Unhandled page fault/exception`、winedbg 的 `Unhandled exception:` | 附 winedbg 的寄存器和 Backtrace（调用堆栈），不含模块列表；常见异常码给出名称（如 `0eedfade` = Delphi 异常） |
| Python 错误 | `Traceback (most recent call last):`、Ren'Py 的 `Full traceback:` | 附完整的 traceback，直到错误行 |
| .NET 异常 | `Unhandled exception. System.…` | 附 `at …` 堆栈 |
| 被信号终止 | 退出码 129–159 | 如 139 = SIGSEGV（段错误） |
| 没有 Vulkan | `vkCreateInstance failed`、`err:vulkan:… Failed to load` 等 | 提示检查驱动和 Vulkan 包 |
| 视频播放出错 | `err:quartz:` / `err:mfplat:` / `err:winegstreamer:` 等 | galgame 的 OP/ED 常见问题，提示换 GE-Proton 或装媒体组件 |
| 游戏自己的日志 | 上面列出的文件 | 指出文件位置 |
| 游戏弹出的消息 | `trace:msgbox:MSGBOX_OnInit L"…"`（非 ASCII 字符为 `\` 加 4 位十六进制） | 显示消息原文，最多 5 条；60 秒内结束且不是问句（“确定要退出吗？”）时视为退出原因，游戏结束时提示 |
| 启动后很快退出 | 30 秒内非 0 退出且没有其他发现 | 建议调试启动 |
| 启动后很快关闭 | 30 秒内以 0 退出且没有其他发现 | 可能是用户自己关的，所以只用普通通知，附“查看启动日志” |

  用户从 Vintner 停止游戏（日志中的 `[vintner] stop requested by user`）之后的信号、退出码和崩溃不算问题。以后再打开旧日志时，退出码和运行时长从 `=== Ended` 行读取，所以结论与游戏结束时相同。

  调试日志可能很大，分析只读取开头 4 MB 和结尾 16 MB。
- **提示用户**：
  - 有崩溃、缺少 DLL 或没有 Vulkan 时，不再显示“游戏结束”，而是提示“「游戏」异常退出”或“运行时出现问题”，内容为第一条发现，按钮“查看启动日志”直接打开游戏详情的“日志”页；
  - 应用日志同时记一条 Warning，包括游戏名、全部发现和启动日志路径。
  - 游戏没能启动时，错误提示带有前往处理位置的按钮：没有任何运行器 → “运行环境”页的下载；运行器不存在或类型不符、包装程序未安装 → 游戏的“运行环境”标签；找不到可执行文件或工作目录、参数有误 → 游戏的“启动设置”标签。
- **日志页**：
  - 每条发现一张卡片，可展开“相关日志（调用堆栈）”，文字可选中复制；
  - 卡片上有对应的处理按钮，都不改动游戏文件：缺少 DLL → 安装对应的 winetricks 组件；崩溃、异常退出、很快关闭、弹出的消息、视频出错 → 更换运行器（打开“运行环境”标签）；崩溃和异常退出 → 调试启动（该日志本身就是调试启动时不显示）；很快退出 → 检查启动设置；语言区域未安装 → 更改语言区域；游戏自己的日志 → 打开所在文件夹；
  - **换回上次正常的运行器**（`RunnerHistory`）：崩溃、异常退出或很快关闭的日志，与最近一次正常运行的日志比较运行器。两者不同（包括自动更新的 “Latest” 换了版本）时，最上面多一张卡片，说明上次正常运行的时间、时长和运行器，以及这次用的运行器，按钮“换回 …”直接切换；需要在 Proton 和 Wine 之间换 Prefix 时先确认。
    - 数据来自日志的 `Runner:` 和 `=== Ended` 行，只读取开头 64 KB 和结尾 256 KB；
    - “正常运行”：游戏进程运行 45 秒以上；崩溃过或由用户从 Vintner 停止的（可能是黑屏）要 10 分钟以上；
    - 当时的版本已经不在本机上时，说明这一点并给出“下载运行器”；
    - 当前设置已经是那个运行器，或原因是路径中的字符时，不显示；
  - 游戏运行时自动选中本次日志，每秒追加新输出并滚动到末尾（“实时”标记），游戏结束后重新载入，显示诊断；
  - 提供复制整份日志（最多 8 MB）、打开目录、调试启动。
- **Steam 游戏**：由 Steam 启动，输出不经过 Vintner。日志里会写明这一点，以及如何在 Steam 启动选项中用 `PROTON_LOG=1` 取得 Proton 日志。

每个游戏保留最近 10 份启动日志；如果最近一次正常运行的日志不在其中，另外保留这一份。

## 8. 测试要点

- 用测试程序模拟：启动器启动主程序后自身退出、双 fork 守护进程、短暂间隙（去抖）、仅残留基础设施进程；
- Linux：有/无 systemd 用户会话两种路径；Vintner 中途退出再启动后的重新接管；
- Windows：普通进程、需要提权的进程、经 Locale Emulator 启动的进程；
- `%command%` 解析：Steam 社区常见写法的样本集。
