#!/bin/sh
# Brings the browser engine (Venetium for Windows 10 Mobile, GPL-3.0) to C:\meulab-lumia640\engine in the build VM.
# The version and its SHA-256 are fixed here on purpose: a new one is tried by hand first.
set -e
TAG=v150.7871.222.79; NAME=Venetium_150.7871.222.79_ARM.appx
SHA=fc84fa5b00955cb449fd3fb85ed9967b3c93b7e0fcc638bb417446c180630582
W='C:\meulab-lumia640'
vm() { prlctl exec "Windows 11" cmd /c "$1" </dev/null | tr -d '\r'; }
vm "if not exist $W\\$NAME curl -sfL -o $W\\$NAME https://github.com/Computershik73/venetium-w10m/releases/download/$TAG/$NAME"
vm "certutil -hashfile $W\\$NAME SHA256" | grep -q "$SHA" || { echo "error: $NAME is not the expected file"; exit 1; }
vm "if not exist $W\\engine mkdir $W\\engine"
vm "tar -xf $W\\$NAME -C $W\\engine --exclude Venetium.exe --exclude AppxManifest.xml --exclude resources.pri --exclude AppxBlockMap.xml --exclude AppxSignature.p7x --exclude Assets --exclude AppxMetadata --exclude *Content_Types*.xml"
vm "dir /s /b $W\\engine | find /c /v \"\""
