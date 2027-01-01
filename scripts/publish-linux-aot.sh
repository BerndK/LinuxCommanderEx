#!/usr/bin/env bash
# Builds the native AOT version for Linux x64. Run it in WSL or on Linux, from any directory:
#   bash scripts/publish-linux-aot.sh
# Native AOT cannot be cross-compiled from Windows to Linux.
# The app does not start on systems with an older glibc than the one of the build system.
set -euo pipefail

REPO="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PROJECT="$REPO/src/LinuxCommanderEx.Tui/LinuxCommanderEx.Tui.csproj"
OUT="$REPO/artifacts/linux-x64"
# Keeps the Linux obj/bin apart from the ones of Windows, and on the faster Linux filesystem
WORK="${XDG_CACHE_HOME:-$HOME/.cache}/LinuxCommanderEx/aot"

fail() { echo "ERROR: $*" >&2; exit 1; }

[ "$(uname -s)-$(uname -m)" = Linux-x86_64 ] || fail "This script needs Linux x64 (or WSL)."

# ~/.dotnet is only in the PATH of interactive shells
DOTNET=""
for candidate in "$HOME/.dotnet/dotnet" "$(command -v dotnet || true)"; do
  if [ -x "$candidate" ] && "$candidate" --list-sdks | grep -q '^10\.'; then DOTNET="$candidate"; break; fi
done
[ -n "$DOTNET" ] || fail ".NET SDK 10 not found. See https://learn.microsoft.com/dotnet/core/install/linux"

if ! command -v clang >/dev/null || ! echo 'int main(void){return 0;}' | clang -x c - -lz -o /dev/null 2>/dev/null; then
  fail "clang or zlib is missing. On Debian/Ubuntu: sudo apt update && sudo apt install clang zlib1g-dev"
fi

rm -rf "$WORK/publish"
"$DOTNET" publish "$PROJECT" -c Release -r linux-x64 --nologo \
  -p:CopyOutputSymbolsToPublishDirectory=false --artifacts-path "$WORK/artifacts" -o "$WORK/publish"
# The property does not cover the symbols of referenced projects
rm -f "$WORK/publish"/*.pdb
# Files from a Windows drive are executable for everyone
chmod 644 "$WORK/publish/appsettings.json"

"$WORK/publish/LinuxCommanderEx.Tui" --help >/dev/null || fail "The app was built, but does not start."

rm -rf "$OUT"
mkdir -p "$OUT"
cp "$WORK/publish"/* "$OUT/"
# tar keeps the execute permission
tar -czf "$OUT.tar.gz" -C "$WORK/publish" .

echo
echo "Program: $OUT"
echo "Package: $OUT.tar.gz"
