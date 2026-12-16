#!/usr/bin/env bash
# Build geoapp_kernels cdylib into native/out/<rid>/
set -euo pipefail
ROOT="$(cd "$(dirname "$0")" && pwd)"
cd "$ROOT"

RID="${1:-}"
if [[ -z "$RID" ]]; then
  case "$(uname -s)" in
    Linux*) RID=linux-x64 ;;
    MINGW*|MSYS*|CYGWIN*|Windows_NT) RID=win-x64 ;;
    Darwin*) RID=osx-x64 ;;
    *) echo "Unknown OS; pass RID (linux-x64|win-x64)" >&2; exit 1 ;;
  esac
fi

cargo build --release -p geoapp_kernels
mkdir -p "out/$RID"

case "$RID" in
  linux-x64|linux-arm64)
    cp -f target/release/libgeoapp_kernels.so "out/$RID/"
    echo "Wrote out/$RID/libgeoapp_kernels.so"
    ;;
  win-x64|win-arm64)
    if [[ -f target/release/geoapp_kernels.dll ]]; then
      cp -f target/release/geoapp_kernels.dll "out/$RID/"
    elif [[ -f target/release/geoapp_kernels.dll.dll ]]; then
      cp -f target/release/geoapp_kernels.dll.dll "out/$RID/geoapp_kernels.dll"
    else
      # Windows cargo names the cdylib geoapp_kernels.dll
      cp -f target/release/deps/geoapp_kernels.dll "out/$RID/" 2>/dev/null \
        || { echo "geoapp_kernels.dll not found — build on Windows host" >&2; exit 1; }
    fi
    echo "Wrote out/$RID/geoapp_kernels.dll"
    ;;
  *)
    echo "Unsupported RID: $RID" >&2
    exit 1
    ;;
esac
