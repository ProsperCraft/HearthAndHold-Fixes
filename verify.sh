#!/usr/bin/env bash
set -eu
cd "$(dirname "$0")"
test -f "${VINTAGE_STORY:?Set VINTAGE_STORY to the game directory}/VintagestoryAPI.dll"
test -f "${HH_DIR:?Set HH_DIR to the extracted mod directory}/HearthAndHold.dll"
for dir in hh-party hh-walk hh-economy hh-window-fix hh-wall-fix hh-ice-fix hh-help-fix hh-rumour-hints hh-crypt-entrance hh-village-protection charter-tooltip prosperquestmarkers; do
    echo "Checking $dir"
    dotnet build "$dir"/*.csproj -c Release --nologo
    dotnet run --project "$dir/tests/Tests.csproj" -c Release
done
