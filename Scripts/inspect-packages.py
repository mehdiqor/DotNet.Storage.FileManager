"""Check the packed family, documentation, symbols and runtime dependency boundaries."""
from pathlib import Path, PurePosixPath
import posixpath
import re
import sys
from xml.etree import ElementTree as ET
from zipfile import ZipFile

root = Path(__file__).resolve().parents[1]
directory = Path(sys.argv[1])
version = ET.parse(root / "FilePorter.Version.props").findtext(".//FilePorterVersion")
family = (
    "", ".Persistence.Relational", ".Persistence.MongoDb", ".Persistence.MySql", ".Persistence.PostgreSql",
    ".Persistence.Sqlite", ".Persistence.SqlServer", ".Processing.ClamAv", ".Processing.Media",
    ".Storage.MinIo", ".Storage.S3", ".Storage.SeaweedFs",
)
links = re.compile(r"\]\((?:<([^>]+)>|([^\s)]+))\)")


def relative_links(content):
    for angled, plain in links.findall(content):
        target = (angled or plain).split("#", 1)[0]
        if target and "://" not in target and not target.startswith("mailto:"):
            yield target


for document in (root / "README.md", *sorted((root / "Docs").glob("*.md"))):
    for target in relative_links(document.read_text()):
        assert (document.parent / target).is_file(), (document, target)

assert not list(directory.glob("FilePorter.AspNetCore.*")), "Unexpected HTTP package"
for suffix in family:
    package_id = f"FilePorter{suffix}"
    assembly = "FilePorter" if not suffix else f"FileManager{suffix}"
    with ZipFile(directory / f"{package_id}.{version}.nupkg") as package:
        members = set(package.namelist())
        assert {"LICENSE", "README.md", "Docs/release-notes.md"}.issubset(members), package_id
        for extension in ("dll", "xml"):
            assert f"lib/net10.0/{assembly}.{extension}" in members, package_id
        for document in (name for name in members if name == "README.md" or name.startswith("Docs/") and name.endswith(".md")):
            for target in relative_links(package.read(document).decode()):
                resolved = posixpath.normpath(str(PurePosixPath(document).parent / target))
                assert resolved in members, (package_id, document, target)

        manifest = ET.fromstring(package.read(f"{package_id}.nuspec")).find("{*}metadata")
        assert manifest is not None, package_id
        assert manifest.findtext("{*}id") == package_id, package_id
        assert manifest.findtext("{*}license") == "MIT", package_id
        assert manifest.findtext("{*}version") == version, package_id
        assert manifest.findtext("{*}description") and manifest.findtext("{*}tags"), package_id
        dependencies = {item.attrib["id"] for item in manifest.findall(".//{*}dependency")}
        assert not any("AspNetCore" in item for item in dependencies), package_id
        assert manifest.find("{*}frameworkReferences") is None, package_id

        if not suffix:
            binary = package.read(f"lib/net10.0/{assembly}.dll")
            assert b"IFileService\0" in binary and b"IFileManager\0" not in binary, package_id
            assert dependencies == {"FluentValidation", "Microsoft.Extensions.DependencyInjection.Abstractions",
                                    "Microsoft.Extensions.Hosting.Abstractions", "Microsoft.Extensions.Logging.Abstractions"}

    with ZipFile(directory / f"{package_id}.{version}.snupkg") as symbols:
        assert symbols.read(f"lib/net10.0/{assembly}.pdb"), package_id

print(f"Verified package and symbol assets, dependency boundaries and Markdown links for {len(family)} packages.")