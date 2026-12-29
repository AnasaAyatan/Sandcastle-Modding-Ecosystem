"""Assemble the online preview from a pinned adapter and local SCMM builds."""
import hashlib
from pathlib import Path
import sys
from zipfile import ZipFile, ZipInfo, ZIP_DEFLATED

PROJECT = Path(__file__).resolve().parents[1]
ROOT = "Sandcastle-Modding-Ecosystem/"
NAME = "Sandcastle-Modding-Ecosystem-v0.10.1-preview.zip"
SOURCES = {
    "Sandcastle-Modding-Ecosystem-v0.10.0-preview.zip": "52b257dc0696b3ee3a12c93ad06f494f7c89649bf63c818cb828a8e5b04af5e3",
    "Sandcastle-Vortex-Extension-v0.1.0.zip": "fecf4706fd141f6adc9037bcfd610a13732c705371928fc0d3ee7fc643efda27",
    "SHA256SUMS.txt": "36b8f4d72f9e59b0675fe4587fb62e2310f86cb9b71084f6bc8e30ab499f0ff7",
}


def digest(data):
    return hashlib.sha256(data).hexdigest()


def read_pinned(folder):
    for name, expected in SOURCES.items():
        if digest((folder / name).read_bytes()) != expected:
            raise ValueError(f"Unexpected public release file {name}")
    print("Verified the three GitHub release downloads")
    with ZipFile(folder / next(iter(SOURCES))) as archive:
        contents = {}
        for item in archive.infolist():
            name = item.filename.replace("\\", "/")
            if not name.startswith(ROOT) or item.is_dir():
                raise ValueError(name)
            name = name[len(ROOT):]
            if set(name.split("/")) & {"", ".", ".."} or ":" in name or name in contents:
                raise ValueError(name)
            contents[name] = archive.read(item)
    if len(contents) != 42:
        raise ValueError("Unexpected package layout")
    return contents


def assemble(source, build):
    # Preserve tested adapter, SDK, executable hosts and license notices.
    files = {name: data for name, data in source.items()
             if not name.endswith(".pdb") and name != "SHA256SUMS.txt"}
    for name in ("cli/SCMM.Cli.dll", "manager/SCMM.Desktop.dll",
                 "cli/SCMM.Infrastructure.dll", "manager/SCMM.Infrastructure.dll"):
        value = (build / name).read_bytes()
        if not value.startswith(b"MZ"):
            raise ValueError(f"Missing PE header in {name}")
        files[name] = value
    if files["cli/SCMM.Infrastructure.dll"] != files["manager/SCMM.Infrastructure.dll"]:
        raise ValueError("Offline infrastructure copies differ")
    for name in ("cli/SCMM.Infrastructure.dll", "manager/SCMM.Infrastructure.dll"):
        if b"ReleaseUpdates" not in files[name] or b"CatalogDownloader" not in files[name]:
            raise ValueError("Missing online update or catalog service")
    license_start = source["README.md"].index(b"# Original project license")
    notices = source["README.md"][license_start:]
    if notices.count(b"## Microsoft .NET apphost:") != 2:
        raise ValueError("Missing Microsoft notices")
    title = (b"# SCMM 0.10.1 preview with SCSE 0.10.0\n\n"
             b"Choose Compatibility > Check for updates in the desktop manager or "
             b"run dotnet .\\cli\\SCMM.Cli.dll check-updates. "
             b"This reads public GitHub release metadata on request. "
             b"Review the download manually. The check cannot change the game, "
             b"approve plugins or mark a new Steam build as compatible.\n\n")
    guide = (PROJECT / "docs/RELEASE-CANDIDATE.md").read_text(encoding="utf-8")
    guide = guide.replace("v0.10.0-preview", "v0.10.1-preview")
    files["README.md"] = title + guide.encode() + b"\n\n" + notices
    for name in ("SDK.md", "MANAGED-MODS.md"):
        files["sdk/" + name] = (PROJECT / "docs" / name).read_bytes()
    files["SHA256SUMS.txt"] = "".join(
        f"{digest(files[name]).upper()}  {name}\r\n" for name in sorted(files)
    ).encode()
    return files


def package(folder):
    files = assemble(read_pinned(folder), folder / "build")
    out = folder / "output"
    out.mkdir()
    target = out / NAME
    with ZipFile(target, "x") as archive:
        for name in sorted(files):
            entry = ZipInfo(ROOT + name, (2026, 12, 28, 0, 0, 0))
            entry.create_system = 0
            archive.writestr(entry, files[name], compress_type=ZIP_DEFLATED, compresslevel=9)
    with ZipFile(target) as archive:
        if archive.testzip() or any(archive.read(ROOT + k) != v for k, v in files.items()):
            raise ValueError("ZIP verification failed")
        archive.extractall(folder / "verify")
    checksum = digest(target.read_bytes()).upper()
    extension = "Sandcastle-Vortex-Extension-v0.1.0.zip"
    original = (folder / extension).read_bytes()
    if digest(original) != SOURCES[extension]:
        raise ValueError("Extension changed during packaging")
    (out / extension).write_bytes(original)
    sums = f"{checksum}  {NAME}\r\n{digest(original).upper()}  {extension}\r\n"
    (out / "SHA256SUMS.txt").write_bytes(sums.encode())
    print(f"{checksum}  {NAME} ({len(files)} files)")


if __name__ == "__main__":
    package(Path(sys.argv[1]).resolve())
