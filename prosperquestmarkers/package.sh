#!/usr/bin/env bash
# Builds, tests and packs the mod into ../dist. Needs VINTAGE_STORY and HH_DIR, like ../verify.sh.
set -eu
cd "$(dirname "$0")"
dotnet run --project tests/Tests.csproj -c Release
dotnet build ProsperQuestMarkers.csproj -c Release --nologo --no-incremental -p:DebugType=none -p:DebugSymbols=false
mkdir -p ../dist
python3 - <<'PY'
import json, zipfile
version = json.load(open('modinfo.json'))['version']
name_dll = f'ProsperQuestMarkers-{version}.dll'
assert f'<ModVersion>{version}</ModVersion>' in open('ProsperQuestMarkers.csproj').read(), 'version differs between modinfo.json and the project'
out = '../dist/prosperquestmarkers_' + version + '.zip'
with zipfile.ZipFile(out, 'w', zipfile.ZIP_DEFLATED) as z:
    for src, name in [('modinfo.json', 'modinfo.json'), (f'bin/Release/net10.0/{name_dll}', name_dll),
                      ('assets/prosperquestmarkers/lang/en.json', 'assets/prosperquestmarkers/lang/en.json')]:
        z.write(src, name)
dll = zipfile.ZipFile(out).read(name_dll)
assert b'/home/' not in dll and '/home/'.encode('utf-16le') not in dll, 'local path in the DLL'
print(out)
PY
