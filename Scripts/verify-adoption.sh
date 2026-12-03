#!/usr/bin/env bash
set -euo pipefail

root=$(cd "$(dirname "$0")/.." && pwd)
feed=$(cd "${1:?Pass the local package directory}" && pwd)
endpoint=${2:?Pass the S3-compatible test endpoint}
access_key=${3:?Pass the test access key}
secret_key=${4:?Pass the test secret key}
dependency_source=${FILEPORTER_DEPENDENCY_SOURCE:-https://api.nuget.org/v3/index.json}

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
export NUGET_PACKAGES="$work/packages"

cp "$root/Samples/Adoption/Console/"*.cs "$root/Samples/Adoption/Console/"*.csproj "$work/"
cp "$root/FilePorter.Version.props" "$work/"
cat > "$work/Directory.Build.props" <<'PROPS'
<Project>
  <Import Project="FilePorter.Version.props" />
</Project>
PROPS

dotnet restore "$work/Console.csproj" --source "$feed" --source "$dependency_source"
python3 - "$work/obj/project.assets.json" <<'PYASSETS'
import json
from pathlib import Path
import sys

assets = json.loads(Path(sys.argv[1]).read_text())
libraries = {name.split("/")[0].lower() for name in assets["libraries"]}
assert libraries.intersection({"microsoft.data.sqlite.core", "npgsql", "mysqlconnector", "microsoft.data.sqlclient",
                               "mongodb.driver"}) == {"microsoft.data.sqlite.core"}
assert not any("aspnetcore" in name for name in libraries)
assert all("Microsoft.AspNetCore.App" not in framework.get("frameworkReferences", {})
           for framework in assets["project"]["frameworks"].values())
PYASSETS

dotnet build "$work/Console.csproj" --no-restore -warnaserror
dotnet run --project "$work/Console.csproj" --no-build -- "$endpoint" "$access_key" "$secret_key" "$work/files.db"