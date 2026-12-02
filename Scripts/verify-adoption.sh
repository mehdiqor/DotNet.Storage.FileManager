#!/usr/bin/env bash
set -euo pipefail

root=$(cd "$(dirname "$0")/.." && pwd)
feed=$(cd "${1:?Pass the local package directory}" && pwd)
source_url=${FM_NUGET_SOURCE:-https://api.nuget.org/v3/index.json}
if [[ ${FM_REQUIRE_RUNTIME_MATRIX:-0} == 1 ]]; then
    for variable in FM_POSTGRESQL FM_MYSQL FM_SQLSERVER FM_MONGODB; do
        if [[ -z ${!variable:-} ]]; then
            printf 'Missing %s for the runtime matrix.\n' "$variable" >&2
            exit 1
        fi
    done
fi
work=$(mktemp -d)
export NUGET_PACKAGES="$work/packages"

trap 'rm -rf "$work"' EXIT
mkdir -p "$work/samples"
cp "$root/FilePorter.Version.props" "$work/samples/"
cp "$root/Samples/Adoption/AdoptionScenario.cs" "$root/Samples/Adoption/Directory.Build.props" "$work/samples/"
for sample in Console Web Worker; do
    mkdir "$work/samples/$sample"
    cp "$root/Samples/Adoption/$sample/"*.cs "$root/Samples/Adoption/$sample/"*.csproj "$work/samples/$sample/"
done

python3 - "$work/samples/NuGet.Config" "$feed" "$source_url" <<'PY'
import sys
import xml.etree.ElementTree as ET
config = ET.Element("configuration")
sources = ET.SubElement(config, "packageSources")
ET.SubElement(sources, "clear")
ET.SubElement(sources, "add", key="preview", value=sys.argv[2])
ET.SubElement(sources, "add", key="dependencies", value=sys.argv[3])
ET.ElementTree(config).write(sys.argv[1])
PY

cd "$work/samples"
for engine in Sqlite PostgreSql MySql SqlServer MongoDb; do
    var="FM_$(printf %s "$engine" | tr "[:lower:]" "[:upper:]")"
    if [[ "$engine" == Sqlite ]]; then
        database="Data Source=$work/console.sqlite"
    else
        database=${!var:-}
    fi

    if [[ -z "$database" ]]; then
        printf 'Skipping %s runtime verification. Set %s for the full matrix.\n' "$engine" "$var"
        dotnet build Console -warnaserror -p:FileManagerProvider="$engine"
        continue
    fi

    dotnet build Console -warnaserror -p:FileManagerProvider="$engine"
    python3 - "$engine" Console/obj/project.assets.json <<'PYASSETS'
import json
from pathlib import Path
import sys
engine, path = sys.argv[1:]
data = json.loads(Path(path).read_text())
libs = {name.split("/")[0].lower() for name in data["libraries"]}
drivers = {
    "Sqlite": "microsoft.data.sqlite.core", "PostgreSql": "npgsql", "MySql": "mysqlconnector",
    "SqlServer": "microsoft.data.sqlclient", "MongoDb": "mongodb.driver",
}
assert libs.intersection(drivers.values()) == {drivers[engine]}
assert all("Microsoft.AspNetCore.App" not in framework.get("frameworkReferences", {})
           for framework in data["project"]["frameworks"].values())
PYASSETS
    FM_DATABASE="$database" dotnet run --project Console --no-build -p:FileManagerProvider="$engine"
done

for sample in Web Worker; do
    dotnet build "$sample" -warnaserror
    FM_DATABASE="Data Source=$work/$sample.sqlite" dotnet run --project "$sample" --no-build -- --verify
done