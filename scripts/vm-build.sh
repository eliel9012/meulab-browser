#!/bin/sh
# Build a UWP project inside the Parallels "Windows 11" VM and bring the package back.
# usage: scripts/vm-build.sh <Project> [Platform=ARM] [Configuration=Release]
# The repo's src/ is copied to C:\meulab-lumia640\src in the VM (the Mac share does not expose this folder).
set -e
VM="Windows 11"
PROJ=${1:?project name}; PLAT=${2:-ARM}; CONF=${3:-Release}
ROOT=$(cd "$(dirname "$0")/.." && pwd)
WROOT='C:\meulab-lumia640'
MSBUILD='C:\Program Files (x86)\Microsoft Visual Studio\2017\Community\MSBuild\15.0\Bin\MSBuild.exe'
vm() { prlctl exec "$VM" "$@" </dev/null; }

# One self-signed developer certificate, created once, kept only in the VM.
{ cat "$ROOT/scripts/vm-cert.ps1"; printf "\n\n"; } | prlctl exec "$VM" powershell -NoProfile -Command -

STAMP=$(mktemp)
# Copy sources in (bin/obj excluded).
vm cmd /c "if exist $WROOT\\src\\$PROJ\\nul (cd /d $WROOT\\src\\$PROJ && for %f in (*) do @del /q \"%f\")" >/dev/null 2>&1 || true
tar -C "$ROOT" --exclude bin --exclude obj --exclude .vs --exclude '._*' -cf - "src/$PROJ" |
  prlctl exec "$VM" cmd /c "(if not exist $WROOT mkdir $WROOT) & tar -xf - -C $WROOT"

vm cmd /c "\"$MSBUILD\" $WROOT\\src\\$PROJ\\$PROJ.csproj /restore /nologo /v:m /p:Configuration=$CONF /p:Platform=$PLAT /p:AppxBundle=Never /p:UapAppxPackageBuildMode=SideloadOnly /p:AppxPackageDir=$WROOT\\out\\$PROJ\\ /p:GenerateAppxPackageOnBuild=true" | tr -d '\r' | iconv -f cp850 -t utf-8 -c

# Bring the packages back.
mkdir -p "$ROOT/out"
prlctl exec "$VM" cmd /c "cd /d $WROOT\\out && tar -cf - $PROJ" </dev/null | tar -xf - -C "$ROOT/out"
# A dropped VM session or a compile error leaves only older packages: say so.
VER=$(sed -n 's/.* Version="\([0-9.]*\)".*/\1/p' "$ROOT/src/$PROJ/Package.appxmanifest" | head -1)
PKG=$(find "$ROOT/out/$PROJ" -name "*_${VER}_*.appx" -newer "$STAMP" | head -1)
rm -f "$STAMP"
[ -n "$PKG" ] || { echo "error: no new $PROJ $VER package"; exit 1; }
ls -la "$PKG"
