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

### 2.4 启动预览（FR-CFG-06）

不启动，仅展示：最终参数数组（可复制为 shell 命令）、与当前环境不同的环境变量、每一项的来源层级、将要执行的前置任务。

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

每次启动生成 `<state>/logs/games/<gameId>/<timestamp>.log`：

```
=== Vintner launch log ===
Game / Profile / Session
Runner: GE-Proton9-20 (managed)   Prefix: <path>   Tracking: cgroup
Command: [...参数数组...]
Environment (non-inherited): KEY=VALUE ...（凭据类变量脱敏）
=== Output ===
<游戏 stdout/stderr>
=== Ended: exit code / duration / reason ===
```

每个游戏保留最近 10 份；界面可查看、复制、在文件管理器中打开。

## 8. 测试要点

- 用测试程序模拟：启动器启动主程序后自身退出、双 fork 守护进程、短暂间隙（去抖）、仅残留基础设施进程；
- Linux：有/无 systemd 用户会话两种路径；Vintner 中途退出再启动后的重新接管；
- Windows：普通进程、需要提权的进程、经 Locale Emulator 启动的进程；
- `%command%` 解析：Steam 社区常见写法的样本集。
