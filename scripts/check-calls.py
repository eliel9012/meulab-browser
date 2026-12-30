#!/usr/bin/env python3
"""Lists the native calls .NET Native left unresolved in a package. Each one throws TypeLoadException on the phone
the first time it is used, and the compiler only warns. Usage: check-calls.py package.appx"""
import re, sys, zipfile

z = zipfile.ZipFile(sys.argv[1])
bad = set()
for n in z.namelist():
    if n.lower().endswith(('.dll', '.exe')) and n.lower().startswith('navegador'):
        # The message the call throws is kept as text: "Method!library.dll".
        for m in re.findall(rb'(?:[A-Za-z0-9_]\0){3,}!\0(?:[A-Za-z0-9_.\-]\0){3,}', z.read(n)):
            bad.add(m.decode('utf-16le'))
# Text of page styles, and four calls of .NET's own overlapped file reading, which this app does not use.
bad = {b for b in bad if b.lower().endswith('.dll') and 'ThreadpoolIo!' not in b}
for b in sorted(bad): print('unresolved call:', b)
sys.exit(1 if bad else 0)
