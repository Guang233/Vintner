#!/usr/bin/env bash
# Builds the Linux downloads into artifacts/: vintner-<version>-linux-x64.tar.gz,
# Vintner-x86_64.AppImage, vintner_<version>_amd64.deb and vintner-<version>-1.x86_64.rpm. Needs the .NET SDK, python3, rsvg-convert, curl and tar.
set -euo pipefail

cd "$(dirname "$0")/../.."
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props)
id=io.github.guang233.vintner
work=artifacts/work-linux
name=vintner-$version-linux-x64
rm -rf "$work"
mkdir -p "$work" artifacts/tools

# Pinned: a build tool that changes on its own would change what users run.
fetch() { # url sha256 file
    if ! echo "$2  $3" | sha256sum --check --status 2>/dev/null; then
        curl --fail --location --silent --show-error --retry 3 --output "$3" "$1"
        echo "$2  $3" | sha256sum --check --quiet
    fi
}
fetch https://github.com/AppImage/appimagetool/releases/download/1.9.1/appimagetool-x86_64.AppImage \
    ed4ce84f0d9caff66f50bcca6ff6f35aae54ce8135408b3fa33abfc3cb384eb0 artifacts/tools/appimagetool
fetch https://github.com/AppImage/type2-runtime/releases/download/20251108/runtime-x86_64 \
    2fca8b443c92510f1483a883f60061ad09b46b978b2631c807cd873a47ec260d artifacts/tools/runtime-x86_64
chmod +x artifacts/tools/appimagetool
fetch https://github.com/goreleaser/nfpm/releases/download/v2.49.2/nfpm_2.49.2_Linux_x86_64.tar.gz \
    494554fc9105c0bcea5c5e8e6cb9b4ac155ff5b22f27501c9e9e8d8803ca1c15 artifacts/tools/nfpm.tar.gz
tar --extract --gzip --file artifacts/tools/nfpm.tar.gz --directory artifacts/tools nfpm

# The tree of an installed Vintner; every package is made from it.
root=$work/$name
dotnet publish src/Vintner/Vintner.csproj --configuration Release --runtime linux-x64 --self-contained \
    -p:PublishReadyToRun=true -p:ContinuousIntegrationBuild=true --output "$root/lib/vintner"
mkdir -p "$root/bin" "$root/share/applications" "$root/share/metainfo" "$root/share/icons/hicolor/scalable/apps" "$root/share/licenses/vintner"
ln -s ../lib/vintner/Vintner "$root/bin/vintner"
cp packaging/linux/$id.desktop "$root/share/applications/"
sed "s/@VERSION@/$version/; s/@DATE@/$(git log -1 --format=%cs)/" packaging/linux/$id.metainfo.xml > "$root/share/metainfo/$id.metainfo.xml"
cp packaging/vintner.svg "$root/share/icons/hicolor/scalable/apps/vintner.svg"
for size in 16 24 32 48 128 256; do
    source=packaging/vintner.svg
    if [ $size -le 24 ]; then source=packaging/vintner-small.svg; fi
    mkdir -p "$root/share/icons/hicolor/${size}x$size/apps"
    rsvg-convert --width $size --height $size $source --output "$root/share/icons/hicolor/${size}x$size/apps/vintner.png"
done
cp LICENSE "$root/share/licenses/vintner/"
python3 packaging/notices.py "$root/lib/vintner" "$root/share/licenses/vintner/THIRD-PARTY-NOTICES.txt"
tar --create --gzip --owner=0 --group=0 --directory "$work" --file "artifacts/$name.tar.gz" "$name"

for format in deb rpm; do
    VERSION=$version ROOT=$root artifacts/tools/nfpm package --config packaging/linux/nfpm.yaml --packager $format --target artifacts/
done

appdir=$work/AppDir
mkdir -p "$appdir"
cp -a "$root" "$appdir/usr"
ln -s usr/lib/vintner/Vintner "$appdir/AppRun"
cp "$root/share/applications/$id.desktop" "$appdir/"
cp "$root/share/icons/hicolor/256x256/apps/vintner.png" "$appdir/vintner.png"
ln -s vintner.png "$appdir/.DirIcon"

# The file name has no version: shortcuts and autostart keep working when it is replaced by a newer one.
ARCH=x86_64 VERSION=$version artifacts/tools/appimagetool --appimage-extract-and-run --no-appstream \
    --runtime-file artifacts/tools/runtime-x86_64 "$appdir" artifacts/Vintner-x86_64.AppImage
rm -rf "$work"
ls -l artifacts
