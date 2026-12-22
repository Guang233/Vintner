# 打包与发布

| 产物 | 说明 | 脚本 |
|---|---|---|
| `Vintner-x86_64.AppImage` | 单个文件，适用于大多数发行版。文件名不带版本号，换成新版后快捷方式和开机自启仍然有效 | `linux/build.sh` |
| `vintner-<版本>-linux-x64.tar.gz` | 按 `bin`、`lib`、`share` 排好的目录，供发行版打包使用，AUR 包由它制作 | `linux/build.sh` |
| `vintner-bin`（AUR） | `aur/PKGBUILD` 是模板，`aur/fill.sh` 填入版本号和校验和 | `aur/fill.sh` |
| `vintner-<版本>-win-x64-setup.exe` | Inno Setup 安装程序，装给当前用户，不需要管理员权限 | `windows/build.ps1` |
| `vintner-<版本>-win-x64-portable.zip` | 便携版，数据保存在程序旁边的 `UserData` 中 | `windows/build.ps1` |

所有产物都自带 .NET，用户不需要另外安装。Linux 上还需要系统提供 ICU、fontconfig 和 OpenSSL，桌面发行版一般都有。

## 发布一个版本

1. 修改 `Directory.Build.props` 中的 `Version`，提交并推送；
2. 打标签并推送：`git tag v0.1.0 && git push origin v0.1.0`；
3. `Release` 工作流构建全部产物，在 Linux 和 Windows 上各启动一次，然后创建**草稿**发布；
4. 检查草稿，补充说明，在 GitHub 上点击发布；
5. 从工作流的 `aur` 产物中取出 `PKGBUILD` 和 `SRCINFO`（提交时改名为 `.SRCINFO`），推送到 `ssh://aur@aur.archlinux.org/vintner-bin.git`。下载地址要公开可访问，因此必须在第 4 步之后进行。

只想试打包时，在 Actions 页面手动运行 `Release`，它不会创建发布。

## 说明

- 图标 `vintner.svg`（24 px 及以下用 `vintner-small.svg`）与程序内绘制的图标（`Services/AppIcon.cs`）相同，界面测试会检查两者一致；修改后运行 `packaging/windows/icon.sh` 重新生成 `vintner.ico`；
- `notices.py` 列出产物中包含的第三方组件及其许可证，遇到不知道许可证的组件会报错；
- AppImage 与 Inno Setup 工具都固定了版本和校验和；
- 安装程序和 AppImage 都没有代码签名，Windows SmartScreen 首次运行时会提示未知发布者。
