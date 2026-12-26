#!/usr/bin/env bash
set -eu
cd "$(dirname "$0")"
dotnet run --project tests/Tests.csproj -c Release
mkdir -p dist
python3 - <<'PY'
import json,pathlib,zipfile
m=json.load(open('modinfo.json'))
with zipfile.ZipFile(f"dist/{m['modid']}_{m['version']}.zip","w",zipfile.ZIP_DEFLATED) as z:
    for src,dest in [('bin/Release/net10.0/HHParty.dll','HHParty.dll'),('modinfo.json','modinfo.json'),
                     ('party.png','modicon.png'),('../UPSTREAM-PERMISSION.md','UPSTREAM-PERMISSION.md')]:
        z.write(src,dest)
PY
