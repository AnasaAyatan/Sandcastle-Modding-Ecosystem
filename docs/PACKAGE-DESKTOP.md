# SCMM Desktop — v0.12.1 review build

Optional standalone Windows manager for the matching SCSE runtime. Required
for the graphical first-time plugin approval workflow; command-line users may
instead use the Recovery package. This package does not deploy any game DLL.

Install Microsoft .NET 10 Desktop Runtime (Windows x64). Verify the ZIP and
its contents against the supplied SHA-256 lists, then extract outside Steam.
Open `manager/SCMM.Desktop.exe`. Probe the Steam installation, create or open
a vault, import trusted plugins and approve the runtime profile. Close
Sandcastle before making changes to the approval. A new approval resets
in-game overrides. Back up worlds and record custom settings first.

The native launcher and accompanying managed libraries are retained for the
independent desktop tool. Microsoft apphost notices are in APPHOST-NOTICES.md.

Source and guides:
https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem
