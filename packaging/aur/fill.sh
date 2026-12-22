#!/usr/bin/env bash
# Prints the PKGBUILD for a built archive. Usage: fill.sh vintner-<version>-linux-x64.tar.gz
set -euo pipefail

name=$(basename "$1")
version=${name#vintner-}
version=${version%-linux-x64.tar.gz}
sum=$(sha256sum "$1" | cut -d ' ' -f 1)
sed "1d; s/@VERSION@/$version/; s/@SHA256@/$sum/" "$(dirname "$0")/PKGBUILD"
