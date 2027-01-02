"""Package the two SCSE + SCMM distributions using the verified preview layout."""
from pathlib import Path
from zipfile import ZipFile, ZipInfo, ZIP_DEFLATED
import sys

from package_online import PROJECT, ROOT, SOURCES, digest

VERSION = "v0.12.0-preview"
EXTENSION = "Sandcastle-Vortex-Extension-v0.1.0.zip"
PREVIOUS = "8e9f463eeaa4de31c593776d115775de202a073e32d8bfec5eaaa8825a45da45"
DOCUMENTS = {
    "Install.ps1": "scripts/Install-ReleaseCandidate.ps1",
    "sdk/ExamplePlugins.cs": "examples/managed/ExamplePlugins.cs",
    "sdk/SDK.md": "docs/SDK.md",
    "sdk/MANAGED-MODS.md": "docs/MANAGED-MODS.md",
    "manager/compatibility/builds.json": "compatibility/builds.json",
    "compatibility/builds.json": "compatibility/builds.json",
}


def sums(files):
    return "".join(f"{digest(files[n]).upper()}  {n}\r\n" for n in sorted(files)).encode()


def assemble(work, channel):
    previous = work / "previous.zip"
    if digest(previous.read_bytes()) != PREVIOUS:
        raise ValueError("Previous distribution changed")
    files = {}
    with ZipFile(previous) as archive:
        for entry in archive.namelist():
            name = entry.removeprefix(ROOT)
            if name == entry or name in files or name.endswith(".pdb"):
                raise ValueError(entry)
            if name in DOCUMENTS:
                data = (PROJECT / DOCUMENTS[name]).read_bytes()
            elif name == "SHA256SUMS.txt":
                continue
            elif name == "README.md":
                original = archive.read(entry)
                notices = original[original.index(b"# Original project license"):]
                if notices.count(b"## Microsoft .NET apphost:") != 2:
                    raise ValueError("Incomplete license notices")
                data = (PROJECT / "docs/RELEASE-CANDIDATE.md").read_bytes()
                if channel == "Nexus":
                    data = (PROJECT / "docs/NEXUS-INSTALL.md").read_bytes()
                data += b"\n\n" + notices
            elif name in ("cli/SCMM.Cli.exe", "manager/SCMM.Desktop.exe"):
                # The native hosts locate the same framework-dependent DLLs.
                data = archive.read(entry)
            elif name.startswith("adapter/") and name.endswith(".dll"):
                data = (work / name).read_bytes()
            elif name == "sdk/SCSE.Sdk.dll":
                data = (work / "adapter/SCSE.Sdk.dll").read_bytes()
            elif name.startswith(("manager/", "cli/")) and name.endswith((".dll", ".json")):
                data = (work / channel / name).read_bytes()
            else:
                raise ValueError(f"Unexpected file {name}")
            if not data:
                raise ValueError(name)
            if name.endswith(".dll"):
                if not data.startswith(b"MZ") or not Path(name).name.startswith(("SCSE.", "SCMM.")):
                    raise ValueError(name)
                if channel == "Nexus" and any(marker in data for marker in
                                               [b"System.Net.Http", b"CatalogDownloader", b"HttpClient"]):
                    raise ValueError(f"Network dependency in {name}")
            files[name] = data
    if not DOCUMENTS.keys() <= files.keys():
        raise ValueError("Incomplete documentation or compatibility catalog")
    cli = files["cli/SCMM.Infrastructure.dll"]
    if cli != files["manager/SCMM.Infrastructure.dll"]:
        raise ValueError("CLI and desktop infrastructure must match")
    if channel == "GitHub" and (b"CatalogDownloader" not in cli or b"CheckAsync" not in cli):
        raise ValueError("Missing release or catalog checks")
    files["SHA256SUMS.txt"] = sums(files)
    return files


def package(work, channel):
    files = assemble(work, channel)
    output = work / "output" / channel
    output.mkdir(parents=True)
    suffix = "-nexus" if channel == "Nexus" else ""
    target = output / f"Sandcastle-Modding-Ecosystem-{VERSION}{suffix}.zip"
    with ZipFile(target, "x") as archive:
        for name in sorted(files):
            entry = ZipInfo(ROOT + name, (2026, 12, 30, 0, 0, 0))
            entry.create_system = 0
            archive.writestr(entry, files[name], compress_type=ZIP_DEFLATED, compresslevel=9)
    with ZipFile(target) as archive:
        if archive.testzip() or any(archive.read(ROOT + k) != v for k, v in files.items()):
            raise ValueError("Archive changed after assembly")
        archive.extractall(work / "verify" / channel)
    assets = {target.name: target.read_bytes()}
    if channel == "GitHub":
        extension = (work / EXTENSION).read_bytes()
        if digest(extension) != SOURCES[EXTENSION]:
            raise ValueError("Vortex add-on changed")
        (output / EXTENSION).write_bytes(extension)
        assets[EXTENSION] = extension
    else:
        (output / "NEXUS-LISTING.md").write_bytes((PROJECT / "docs/NEXUS-LISTING.md").read_bytes())
    (output / "SHA256SUMS.txt").write_bytes(sums(assets))
    print(sums(assets).decode().strip())


if __name__ == "__main__":
    for distribution in ("GitHub", "Nexus"):
        package(Path(sys.argv[1]).resolve(), distribution)
