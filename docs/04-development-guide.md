# 04 开发规范

## 1. 环境

| 项 | 要求 |
|---|---|
| SDK | 与 `global.json` 中锁定的 .NET SDK 版本一致 |
| IDE | Rider / VS Code（C# Dev Kit）/ Visual Studio，均需支持 `.editorconfig` |
| Linux 开发额外依赖 | 用于手动测试：Steam、umu-launcher、winetricks、gamescope、MangoHud（可选） |

## 2. 工程约定

- 按 [架构文档 §4](02-architecture.md#4-工程结构) 组织工程；现有 `Vintner/` 工程迁移至 `src/Vintner/`；
- 依赖规则（在 CI 中用架构测试检查）：
  - `Vintner.Core` 不引用 Avalonia、EF Core、任何平台 API；
  - `Vintner.Infrastructure` 不引用 Avalonia；
  - 平台工程只引用 `Vintner.Core`；
  - UI 工程不直接访问数据库或 HTTP，只调用应用服务；
- 包版本集中在 `Directory.Packages.props`；公共编译属性（`Nullable=enable`、`TreatWarningsAsErrors`、`LangVersion`）集中在 `Directory.Build.props`。

## 3. 代码规范

- 遵循 .NET 官方命名与编码约定，通过 `.editorconfig` + `dotnet format` 强制执行；
- 启用可空引用类型，警告视为错误；
- 代码标识符与代码注释使用**英文**（面向全球贡献者）；本开发文档使用中文；
- 异步：I/O 一律异步，`async` 方法以 `Async` 结尾，全链路传递 `CancellationToken`；禁止 `.Result`/`.Wait()`；
- MVVM：使用 CommunityToolkit.Mvvm 源生成器（`[ObservableProperty]`、`[RelayCommand]`）；ViewModel 不引用 View 类型；对话框、文件选择、导航通过服务接口完成；
- 平台代码用 `[SupportedOSPlatform("linux")]` / `[SupportedOSPlatform("windows")]` 标注，开启平台兼容性分析器；
- 进程启动只使用参数数组 API（`ProcessStartInfo.ArgumentList` 或 P/Invoke 的 argv），禁止字符串拼接命令行；
- 面向用户的文本只能来自本地化资源（见 M09）；
- 日志使用结构化模板（`_logger.LogInformation("Installed runner {RunnerId}", id)`），禁止插值字符串；不得记录凭据；
- 数据文件（运行器来源、基础设施进程清单、噪声词、Steam 工具黑名单、包装器定义）放在 `data/`，带 JSON Schema 校验。

## 4. 分支与提交

- 主分支：`main`（受保护，只接受 PR）。当前仓库本地分支为 `master`，首次推送前统一为 `main`；
- 功能分支：`feat/<简述>`、`fix/<简述>`、`docs/<简述>`、`refactor/<简述>`；
- 提交信息遵循 Conventional Commits：`feat(runners): support Proton-CachyOS variants`；
- PR 要求：关联需求编号（FR-/NFR-）或 Issue；CI 通过；涉及 UI 的变更附截图；新增文本已加入源语言资源；涉及数据模型的变更附 EF Core 迁移。

## 5. 测试策略

| 层次 | 范围 | 工具 | 说明 |
|---|---|---|---|
| 单元测试 | Core：配置继承合并、`%command%` 解析、名称规范化与打分、统计聚合、版本排序 | xUnit | 覆盖率目标 ≥ 70% |
| 快照测试 | 主程序打分、启动计划、`.reg` 生成、日期/时长格式化 | Verify | 输出变化需人工审阅 |
| 契约测试 | 元数据提供者、GitHub API | 录制的 HTTP 响应 | 测试不访问真实网络 |
| 文件系统测试 | Steam 定位、运行器发现、Prefix 布局识别 | 临时目录中的伪造目录树 | — |
| 界面测试 | 主题/语言切换、页面渲染、任务面板 | Avalonia.Headless（`HeadlessUnitTestSession`）+ Skia | 截图输出到 `tests/Vintner.UI.Tests/bin/<配置>/net11.0/screenshots/`，CI 中作为构件上传 |
| 平台集成测试 | Linux 进程追踪（cgroup/标记扫描）、Windows Job Object | 测试辅助程序模拟各种进程行为 | 在对应平台的 CI 运行 |
| 手工兼容性测试 | 真实游戏、真实 Steam | 兼容性矩阵 | 每个里程碑执行 |

兼容性矩阵（最低覆盖）：CachyOS/Arch、Ubuntu LTS、Fedora × (KDE Wayland, GNOME Wayland, X11) × (原生 Steam, Flatpak Steam)；Windows 10、Windows 11。

常用命令：

```bash
dotnet build Vintner.slnx
dotnet test --solution Vintner.slnx          # 全部测试（global.json 已启用 Microsoft.Testing.Platform）
dotnet format Vintner.slnx                   # 按 .editorconfig 格式化
dotnet tool restore && dotnet ef migrations add <Name> \
    --project src/Vintner.Infrastructure --output-dir Persistence/Migrations
```

> 注意：`Avalonia.Headless.XUnit` 与 xunit.v3 4.x 不兼容，界面测试直接使用 `HeadlessUnitTestSession`（见 `tests/Vintner.UI.Tests/TestAppBuilder.cs`）。

## 6. 持续集成

GitHub Actions：

- 触发：PR 与推送到 `main`；
- 任务：`dotnet format --verify-no-changes` → 构建 → 单元/快照/契约测试（`ubuntu-latest`、`windows-latest`）→ 平台集成测试 → 架构依赖检查 → 硬编码字符串检查；
- 数据文件 Schema 校验。

## 7. 版本与发布

- 版本号遵循 SemVer；`0.x` 阶段不保证配置与数据兼容，但必须提供数据库迁移；
- 发布产物（自包含，x64）：Linux 为 AppImage、`tar.gz` 和 AUR 包（`vintner-bin`），Windows 为安装程序和便携 zip；构建与发布步骤见 [packaging/README.md](../packaging/README.md)；
- 推送标签 `v<版本>` 后由 `Release` 工作流构建、试启动并创建草稿发布，检查后手动发布；
- 从 AppImage 启动时，快捷方式和开机自启指向 AppImage 文件本身，它的环境变量不会传给游戏（`LauncherCommand.DetectAppImage`）；
- 自动更新尚未实现，可评估 Velopack；通过发行版包安装时应禁用内置更新；
- 发布说明由 GitHub 自动生成，发布前人工整理。

## 8. 文档维护

- 需求变更先更新 `01-requirements.md`，再更新对应模块文档；
- 模块实现与文档不一致时，以“更新文档”作为该 PR 的一部分；
- 文档中的外部接口（API 路径、文件格式）在实现时须再次核对官方说明，有差异时修正文档。

## 9. 许可证

Vintner 采用 **GPL-3.0-or-later**（`LICENSE`）。新增依赖的许可证必须与它兼容，打包时 `packaging/notices.py` 会列出全部依赖及其许可证。不得在仓库中包含任何第三方凭据、专有字体或未授权的游戏资源。
