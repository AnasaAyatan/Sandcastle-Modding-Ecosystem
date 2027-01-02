"""Package the two SCSE + SCMM distributions using the verified preview layout."""
from pathlib import Path
from zipfile import ZipFile, ZipInfo, ZIP_DEFLATED
import sys

from package_online import PROJECT, ROOT, digest

VERSION = "v0.12.1"
EXTENSION = "Sandcastle-Vortex-Extension-v0.2.1.zip"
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


ADAPTER_PATHS = {
    "adapter/SCSE.BepInEx.dll", "adapter/SCSE.Runtime.dll", "adapter/SCSE.Sdk.dll",
}
MODULES = ("Runtime", "Desktop", "SDK", "Recovery")


def split_modules(files, channel):
    """Maintain intentionally independent tools; never put archives inside archives."""
    license_text = (PROJECT / "LICENSE").read_bytes()
    notices = files["README.md"][files["README.md"].index(b"# Original project license"):]
    if not ADAPTER_PATHS <= files.keys():
        raise ValueError("Incomplete runtime")
    module_payloads = {
        "Runtime": {n: files[n] for n in ADAPTER_PATHS},
        "Desktop": {n: data for n, data in files.items() if n.startswith("manager/")},
        "SDK": {n: data for n, data in files.items() if n.startswith("sdk/")},
        "Recovery": {n: data for n, data in files.items()
                     if (n.startswith("cli/") and n != "cli/SCMM.Cli.exe")
                     or n in ("Install.ps1", "compatibility/builds.json")},
    }
    # The recovery tool consumes the same adapter from the runtime download.
    module_payloads["Recovery"]["RUNTIME-ADAPTER-SHA256SUMS.txt"] = sums(module_payloads["Runtime"])
    # The native desktop launcher carries all inherited third-party notices.
    module_payloads["Desktop"]["APPHOST-NOTICES.md"] = notices
    for module, payload in module_payloads.items():
        readme = (PROJECT / "docs" / f"PACKAGE-{module.upper()}.md").read_bytes()
        if channel == "Nexus" and module in ("Desktop", "Recovery"):
            readme += b"\nThe Nexus edition excludes remote release checks and catalog downloads.\n"
        elif channel == "GitHub" and module in ("Desktop", "Recovery"):
            readme += b"\nThe GitHub edition provides opt-in release and catalog checks.\n"
        payload.update({"README.md": readme, "LICENSE": license_text})
        payload["SHA256SUMS.txt"] = sums(payload)
    # Coverage: the full bundle retains the convenience CLI apphost; all other
    # original functionality is present in a module. Shared libraries are
    # intentionally retained in independent standalone tools.
    covered = set().union(*(set(p) for p in module_payloads.values()))
    if set(files) - covered != {"cli/SCMM.Cli.exe"}:
        raise ValueError("Modular distribution omitted an unexpected file")
    return module_payloads


def player_payload(modules, channel):
    """Use the exact already-built runtime and standalone desktop payloads."""
    runtime = modules["Runtime"]
    desktop = modules["Desktop"]
    payload = {n: runtime[n] for n in ADAPTER_PATHS}
    payload.update({n: data for n, data in desktop.items() if n.startswith("manager/")})
    payload.update({"LICENSE": desktop["LICENSE"],
                    "APPHOST-NOTICES.md": desktop["APPHOST-NOTICES.md"],
                    "README.md": (PROJECT / "docs/PACKAGE-PLAYER.md").read_bytes()})
    if channel == "Nexus":
        payload["README.md"] += b"\nThis Nexus edition excludes remote release checks and catalog downloads.\n"
    else:
        payload["README.md"] += b"\nThis GitHub edition provides opt-in release and catalog checks.\n"
    payload["SHA256SUMS.txt"] = sums(payload)
    return payload


def write_archive(target, files, verify):
    with ZipFile(target, "x") as archive:
        for name in sorted(files):
            entry = ZipInfo(ROOT + name, (2027, 1, 2, 0, 0, 0))
            entry.create_system = 0
            archive.writestr(entry, files[name], compress_type=ZIP_DEFLATED, compresslevel=9)
    with ZipFile(target) as archive:
        if archive.testzip() or set(archive.namelist()) != {ROOT + k for k in files} or any(
                archive.read(ROOT + k) != v for k, v in files.items()):
            raise ValueError("Archive changed after assembly")
        archive.extractall(verify)


def package(work, channel):
    files = assemble(work, channel)
    output = work / "output" / channel
    output.mkdir(parents=True)
    suffix = "-nexus" if channel == "Nexus" else ""
    target = output / f"Sandcastle-Modding-Ecosystem-{VERSION}{suffix}.zip"
    write_archive(target, files, work / "verify" / channel)
    modules = split_modules(files, channel)
    for module, payload in modules.items():
        target = output / f"Sandcastle-{module}-{VERSION}{suffix}.zip"
        write_archive(target, payload, work / "verify-modules" / channel / module)
    target = output / f"Sandcastle-Player-{VERSION}{suffix}.zip"
    write_archive(target, player_payload(modules, channel), work / "verify-modules" / channel / "Player")
    if channel == "GitHub":
        # New-VortexExtension.ps1 builds this from the exact reviewed loader
        # and the current original extension source. Do not reuse old JS.
        with ZipFile(work / "extension" / EXTENSION) as extension:
            expected = {"index.js", "info.json", "gameart.png", "loader-inventory.json", "LICENSE"}
            if set(extension.namelist()) != expected or extension.testzip() or (
                    extension.read("index.js") != (PROJECT / "vortex/index.js").read_bytes()):
                raise ValueError("Unexpected extension inventory")
        (output / EXTENSION).write_bytes((work / "extension" / EXTENSION).read_bytes())
    else:
        (output / "NEXUS-LISTING.md").write_bytes((PROJECT / "docs/NEXUS-LISTING.md").read_bytes())
    assets = {p.name: p.read_bytes() for p in output.iterdir() if p.suffix == ".zip"}
    (output / "SHA256SUMS.txt").write_bytes(sums(assets))
    print(sums(assets).decode().strip())


if __name__ == "__main__":
    for distribution in ("GitHub", "Nexus"):
        package(Path(sys.argv[1]).resolve(), distribution)
