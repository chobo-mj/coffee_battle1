#!/usr/bin/env bash
# Windows용 단일 EXE와 배포 ZIP을 만든다. (Linux/macOS/Git Bash)
set -euo pipefail
cd "$(dirname "$0")/.."
out=artifacts/win-x64
rm -rf "$out"
dotnet publish src/DisasterCoffee.Server -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true \
  -p:DebugType=none -o "$out"
cp docs/실행방법.txt THIRD_PARTY_NOTICES.md "$out"/
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props)
zip=WhoIsBuyingCoffee-win-x64-v$version.zip
(cd "$out" && python3 -c "import shutil,sys; shutil.make_archive('../' + sys.argv[1][:-4], 'zip', '.')" "$zip")
(cd artifacts && sha256sum "$zip" > "$zip.sha256" && cat "$zip.sha256")
