#!/usr/bin/env bash
# Rearrange a dotnet publish folder into archive-root layout:
#   GeoAPP(.exe)   — tiny launcher
#   README-URUCHOM.txt
#   bin/           — full self-contained app + deps
#
# Usage:
#   arrange-release-layout.sh <rid> <publish-root>
# Example:
#   arrange-release-layout.sh linux-x64 publish/linux-x64
set -euo pipefail

RID="${1:?rid required (e.g. win-x64, win-arm64, linux-x64)}"
ROOT="${2:?publish root required}"
ROOT="$(cd "$ROOT" && pwd)"
SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
VERSION="${VERSION:-0.0.0}"

BIN="$ROOT/bin"
mkdir -p "$BIN"

# Move everything currently at ROOT into bin/ (except bin itself and any prior launcher).
shopt -s dotglob nullglob
for item in "$ROOT"/*; do
  base="$(basename "$item")"
  if [[ "$base" == "bin" ]]; then
    continue
  fi
  mv "$item" "$BIN/"
done
shopt -u dotglob nullglob

# Publish tiny root launcher as GeoAPP(.exe)
LAUNCHER_OUT="$ROOT/_launcher_build"
rm -rf "$LAUNCHER_OUT"
dotnet publish "$REPO_ROOT/packaging/GeoAPP.Launcher/GeoAPP.Launcher.csproj" \
  -c Release \
  -r "$RID" \
  --self-contained true \
  -p:PublishSingleFile=true \
  -p:DebugType=None \
  -p:DebugSymbols=false \
  -p:AssemblyName=GeoAPP \
  -p:Version="$VERSION" \
  -o "$LAUNCHER_OUT"

if [[ "$RID" == win-* ]]; then
  LAUNCHER_NAME="GeoAPP.exe"
else
  LAUNCHER_NAME="GeoAPP"
fi

cp "$LAUNCHER_OUT/$LAUNCHER_NAME" "$ROOT/$LAUNCHER_NAME"
rm -rf "$LAUNCHER_OUT"

if [[ "$RID" == linux-* ]]; then
  chmod +x "$ROOT/$LAUNCHER_NAME"
  if [[ -f "$BIN/GeoAPP" ]]; then
    chmod +x "$BIN/GeoAPP"
  fi
fi

# Short user-facing note at archive root (optional; keeps root nearly empty).
cat > "$ROOT/README-URUCHOM.txt" <<EOF
GeoAPP — uruchamianie
=====================

Uruchom plik GeoAPP (Windows: GeoAPP.exe) z tego katalogu.
Wszystkie biblioteki i pliki runtime są w podfolderze bin/.

Nie przenoś samego launchera bez folderu bin/.
EOF

echo "Arranged layout under $ROOT:"
echo "  root entries:"
ls -la "$ROOT" | sed 's/^/    /'
echo "  bin/ count: $(find "$BIN" -maxdepth 1 | wc -l) entries"
