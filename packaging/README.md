# Packaging and releases

| Package | Description | Script |
|---|---|---|
| `Vintner-x86_64.AppImage` | A single file for most distributions. Its name has no version, so shortcuts and autostart entries survive an update | `linux/build.sh` |
| `vintner-<version>-linux-x64.tar.gz` | Files laid out in `bin`, `lib` and `share` for distribution packages; the AUR package is made from it | `linux/build.sh` |
| `vintner_<version>_amd64.deb` | For Debian 12, Ubuntu 22.04 and later, and distributions based on them | `linux/build.sh` |
| `vintner-<version>-1.x86_64.rpm` | For Fedora and openSUSE Tumbleweed | `linux/build.sh` |
| `vintner-bin` (AUR) | `aur/PKGBUILD` is a template; `aur/fill.sh` fills in the version and the checksum | `aur/fill.sh` |
| `vintner-<version>-win-x64-setup.exe` | Inno Setup installer for the current user; needs no administrator rights | `windows/build.ps1` |
| `vintner-<version>-win-x64-portable.zip` | Portable version, which keeps its data in `UserData` beside the program | `windows/build.ps1` |

All packages include .NET. On Linux, the system must provide ICU, fontconfig and OpenSSL, as desktop distributions usually do.

## Making a release

1. Change `Version` in `Directory.Build.props`, commit and push.
2. Tag the commit and push the tag: `git tag v0.1.0 && git push origin v0.1.0`.
3. The `Release` workflow builds all packages, starts them on Linux and Windows, installs and removes the `.deb` and `.rpm` in containers of several distributions, and creates a **draft** release.
4. Check the draft, complete the notes and publish it on GitHub.
5. Take `PKGBUILD` and `SRCINFO` from the workflow's `aur` artifact, rename the latter to `.SRCINFO`, and push both to `ssh://aur@aur.archlinux.org/vintner-bin.git`. (Not uploaded so far: the AUR is closed to new accounts at the moment.) This has to come after step 4, because the download address must be public.

To try the packaging only, run `Release` by hand from the Actions page. It does not create a release then.

## Notes

- The icon `vintner.svg` (`vintner-small.svg` at 24 px and below) is the same as the one drawn by the application (`Services/AppIcon.cs`); a UI test compares them. After a change, run `packaging/windows/icon.sh` to make `vintner.ico` again.
- `notices.py` lists the third-party components in the packages with their licenses, and fails if it does not know the license of one.
- The `.deb` and `.rpm` are described in `linux/nfpm.yaml`. To test one, run `packaging/linux/package-test.sh debian:13 artifacts/vintner_<version>_amd64.deb` (needs Docker). The ICU library is named after its version there: when a distribution moves to a newer ICU than those listed, add it.
- The AppImage, nfpm and Inno Setup tools are pinned by version and checksum.
- None of the packages is signed, so Windows SmartScreen reports an unknown publisher at the first start.
