"""Check the package family and optional dependency boundaries before publication."""
from pathlib import Path
import re
from zipfile import ZipFile
from xml.etree import ElementTree as ET
import sys

directory = Path(sys.argv[1])
prefix = "FilePorter"
version = ET.parse(Path(__file__).resolve().parents[1] / "FilePorter.Version.props").findtext(".//FilePorterVersion")
family = (
    "", ".AspNetCore", ".Persistence.Relational", ".Persistence.MongoDb",
    ".Persistence.MySql", ".Persistence.PostgreSql", ".Persistence.Sqlite",
    ".Persistence.SqlServer", ".Processing.ClamAv", ".Processing.Media",
    ".Storage.MinIo", ".Storage.S3", ".Storage.SeaweedFs",
)

for suffix in family:
    package_id = prefix + suffix
    with ZipFile(directory / f"{package_id}.{version}.nupkg") as package:
        members = set(package.namelist())
        assert {"LICENSE", "README.md", "Docs/release-notes.md"}.issubset(members), package_id
        for extension in ("dll", "xml"):
            assert f"lib/net10.0/FileManager{suffix}.{extension}" in members, package_id

        manifest = ET.fromstring(package.read(f"{package_id}.nuspec")).find("{*}metadata")
        assert manifest is not None, package_id
        assert manifest.findtext("{*}id") == package_id, package_id
        assert manifest.findtext("{*}license") == "MIT", package_id
        repository = manifest.find("{*}repository")
        assert repository is not None, package_id
        commit = repository.get("commit", "")
        assert re.fullmatch(r"[a-f0-9]{40}", commit), package_id
        assert manifest.findtext("{*}version") == version, package_id
        assert manifest.findtext("{*}description") and manifest.findtext("{*}tags"), package_id
        assert len(ET.fromstring(package.read(f"lib/net10.0/FileManager{suffix}.xml")).findall(".//member")) > 0, package_id
        dependencies = {item.attrib["id"] for item in manifest.findall(".//{*}dependency")}
        assert not any(item.endswith(".Legacy") for item in dependencies), package_id
        if not suffix:
            assert dependencies == {"FluentValidation", "Microsoft.Extensions.DependencyInjection.Abstractions",
                                    "Microsoft.Extensions.Hosting.Abstractions", "Microsoft.Extensions.Logging.Abstractions"}
            assert manifest.find("{*}frameworkReferences") is None
        if suffix == ".Persistence.MongoDb":
            assert not any("EntityFrameworkCore" in item for item in dependencies)

    with ZipFile(directory / f"{package_id}.{version}.snupkg") as symbols:
        pdb = symbols.read(f"lib/net10.0/FileManager{suffix}.pdb")
        assert b'"documents"' in pdb and commit.encode() in pdb, package_id

print(f"Verified manifests, assets, symbols and dependency boundaries for {len(family)} packages.")