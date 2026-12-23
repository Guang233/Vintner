#!/usr/bin/env bash
# Installs a .deb or .rpm in a clean container, starts Vintner and uninstalls it again.
# Usage: package-test.sh <image> <package>, e.g. package-test.sh debian:13 artifacts/vintner_0.1.0_amd64.deb
set -euo pipefail

if [ "$1" != --inside ]; then
    here=$(cd "$(dirname "$0")" && pwd)
    package=$(realpath "$2")
    exec docker run --rm --volume "$here:/test:ro" --volume "$(dirname "$package"):/packages:ro" \
        "$1" bash /test/package-test.sh --inside "/packages/$(basename "$package")"
fi

package=$2
quiet() { "$@" > /tmp/output 2>&1 || { cat /tmp/output; echo "Failed: $*" >&2; exit 1; }; }
export DEBIAN_FRONTEND=noninteractive
if command -v apt-get > /dev/null; then
    quiet apt-get update
    install=(apt-get install --yes --no-install-recommends)
    remove=(apt-get purge --yes vintner)
    display=(xvfb xauth)
elif command -v dnf > /dev/null; then
    install=(dnf install --assumeyes --setopt=install_weak_deps=False)
    remove=(dnf remove --assumeyes vintner)
    display=(xorg-x11-server-Xvfb xorg-x11-xauth)
else
    install=(zypper --non-interactive --no-gpg-checks install --no-recommends --allow-unsigned-rpm)
    remove=(zypper --non-interactive remove vintner)
    display=(xvfb-run)
fi

quiet "${install[@]}" "$package"

# Before the test's own programs are installed, which would hide a missing dependency.
missing=0
for library in libX11.so.6 libICE.so.6 libSM.so.6 libXcursor.so.1 libXext.so.6 libXfixes.so.3 libXi.so.6 \
    libXrandr.so.2 libfontconfig.so.1 libssl.so.3 libstdc++.so.6 libicuuc.so; do
    ldconfig -p | grep -qF "$library" || { echo "Not installed with Vintner: $library" >&2; missing=1; }
done
[ $missing -eq 0 ]
for file in /usr/share/applications/io.github.guang233.vintner.desktop /usr/share/icons/hicolor/256x256/apps/vintner.png \
    /usr/share/licenses/vintner/THIRD-PARTY-NOTICES.txt; do
    test -f "$file" || { echo "Missing: $file" >&2; exit 1; }
done

quiet "${install[@]}" "${display[@]}"
bash "$(dirname "$0")/smoke-test.sh" xvfb-run -a -- vintner

quiet "${remove[@]}"
for left in /usr/lib/vintner /usr/bin/vintner /usr/share/applications/io.github.guang233.vintner.desktop; do
    if [ -e "$left" ] || [ -L "$left" ]; then echo "Left behind: $left" >&2; exit 1; fi
done
echo "OK: installed, started and removed on $(. /etc/os-release && echo "$PRETTY_NAME")"
