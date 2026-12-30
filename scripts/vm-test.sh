#!/bin/sh
# Compile the UI-free logic of the browser with its console test in the VM and run it.
set -e
VM="Windows 11"
ROOT=$(cd "$(dirname "$0")/.." && pwd)
W='C:\meulab-lumia640'
CSC='C:\Program Files (x86)\Microsoft Visual Studio\2017\Community\MSBuild\15.0\Bin\Roslyn\csc.exe'
tar -C "$ROOT" -cf - tests/NavegadorTest.cs src/Navegador/Core tests/RemoteTest.cs src/Navegador/Remote/RemoteCore.cs |
  prlctl exec "$VM" cmd /c "(if not exist $W mkdir $W) & tar -xf - -C $W"
run() {
  prlctl exec "$VM" cmd /c "cd /d $W && \"$CSC\" /nologo /utf8output /out:tests\\$1.exe tests\\$1.cs $2 && tests\\$1.exe" </dev/null | tr -d '\r'
}
run NavegadorTest 'src\Navegador\Core\Address.cs src\Navegador\Core\Store.cs'
run RemoteTest 'src\Navegador\Remote\RemoteCore.cs'
