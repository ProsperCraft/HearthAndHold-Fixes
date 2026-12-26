#!/usr/bin/env bash
set -eu
cd "$(dirname "$0")"
mkdir -p dist
for name in HHWalk HHEconomy; do
    folder="hh-${name:2}"
    folder="${folder,,}"
    dotnet build "$folder/$name.csproj" -c Release
    dotnet run --project "$folder/tests/Tests.csproj" -c Release
    python3 - "$folder" "$name" <<'PY'
import json, pathlib, sys, zipfile
folder = pathlib.Path(sys.argv[1])
manifest = folder / 'modinfo.json'
meta = json.loads(manifest.read_text())
output = pathlib.Path('dist') / (meta['modid'] + '_' + meta['version'] + '.zip')
with zipfile.ZipFile(output, 'w', zipfile.ZIP_DEFLATED) as archive:
    for file in [manifest, folder / 'bin/Release/net10.0' / (sys.argv[2] + '.dll')]:
        archive.write(file, file.name)
print(output)
PY
done
