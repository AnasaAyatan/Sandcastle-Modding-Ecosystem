# In-game SCMM development

The first live SCSE diagnostic trial on Steam build 27471280 succeeded.
The UI is the next independently tested capability. Do not copy Sandcastle
art, assets, scenes or menu layouts. Build an original SCMM interface and
use only technically justified integration points. No construction, physics,
input interception, save writes or gameplay hooks are required for the
initial title-menu preview.

## Read-only discovery

Unity has multiple UI frameworks; select a compatible surface only after
examining the actual generated interop metadata rather than assuming that
particular Unity APIs survived stripping. The Windows CLI can inspect local
quarantined generated references without loading the code:

```powershell
dotnet run --project src/SCMM.Cli -c Release --no-build -- inspect-ui-interop "$PWD\local\diagnostic-trial-004\quarantine\BepInEx\interop"
```

The report lists a fixed set of Unity modules and type/method-name checks,
plus up to 60 candidate menu type names from Assembly-CSharp if available.
Method names are not validated signatures; the report cannot prove that an
API is callable or that a scene contains those types. Missing modules or
types are reported, malformed managed metadata is rejected, and game files
are not modified. Keep the full generated assemblies private; do not commit
the interop directory or use it as a redistributable dependency.

A likely first proof is a self-contained Unity UI preview limited to the
confirmed menu context. Test component registration and rendering
independently, with a close control and no game input interception or
persistent changes. Choose a native Unity UI or UI Toolkit approach for
the finished manager if supported; immediate-mode GUI is an optional
developer preview only, not the final design. Verify the exact API and
scene before installing it; unknown game builds must not activate
game-dependent UI features. Retain the separate offline recovery manager.
