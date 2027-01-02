# v1.0 readiness audit — 2027-01-01 (Halifax)

Audited main at `7b223feac02f8d54eb380319d3798c2b5b38341a`. This document describes the audit baseline, not a certification of this development branch.

## Repository baseline

- Public repository, default branch main. Four public prereleases: 0.10.0, 0.10.1, 0.11.0 and [0.12.0](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/releases/tag/v0.12.0-preview). Latest includes combined Windows ZIP, optional Vortex 0.1.0 ZIP and checksum manifest.
- Gameplay observation landed in `605f050f00b824cc4fbba7664014c30d93ab2548`; release commit above follows it. Earlier 0.11 navigation report and restart harness are historical, not proof of 0.12 runtime success.
- 22 branches returned by branch search, including feature/gameplay-0.12 and test/gameplay-0.12. Keep main as release baseline; use a review branch for new work.
- [Main build/test run](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/actions/runs/53232972158): all five jobs succeeded (Windows offline core, exact loader build/rehearsal, PowerShell guards and Vortex tests on Windows/Linux).
- [Main manager preview run](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/actions/runs/53232972201): Windows package build and prerelease publication both succeeded. It compiles against the reviewed BepInEx 794 and a synthetic Unity contract unless local interop is supplied. This is not a live gameplay test.
- [Existing live monitor automation](https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/actions/runs/52877277198) was successful on the older restart-test revision. It tests the monitor, not a real user's save/restart outcome.

## Architecture and findings

SCSE.Sdk (netstandard2.1, assembly 0.10.0.0, API 0.1.0) is independent of Unity. PersistentLifecycle dispatches approved plugin callbacks; ManagedHost enforces exact SDK assembly identity and dependency plans. RuntimeBridge/GameplayReader host read-only sampled game observations on the Unity thread; failures disable an optional binding. SCMM CLI, WinForms desktop and runtime approvals manage selection, verified package digests, settings, recovery and saves. Build compatibility is pinned to Steam 27471280 and BepInEx 794; preserve these contracts.

The 0.12 reader cannot prove successful placement. Unchanged F8 cached state can suppress first delivery when the session starts; cursor movement floods the raw feed; a missing instance provides no explicit legacy invalidation. Development changes introduce additive interaction transitions with boundaries, keep raw callbacks intact, and invalidate baseline on scene changes. They do not provide synchronous hooks or custom building assets.

## Release gates

| Priority | Gate | Evidence required |
| --- | --- | --- |
| P0 | Repeatable approved mod and restart selection | Three-launch monitor, original settings restored; title screen before opening any save |
| P0 | Live gameplay observations | Verify F9/F8 phase/pause/item on title screen and disposable world; record game build, loader build and scse.gameplay.ready/unavailable logs; on a development build also collect scse.gameplay.transition while F8 is open |
| P0 | Construction contract discovery | On a disposable world, obtain local verified method signatures and tool/action/drag transition labels for preview, successful placement, cancellation, undo and removal; identify an authoritative success signal |
| P0 | Construction API | Add read-only placement/removal events against verified signatures; validate thread, world context and build compatibility; no guessed methods or synthetic success claims |
| P0 | Save and physics safety | Back up/check existing save files, test only disposable world first, verify construction and reload, then separately approve testing existing-world compatibility |
| P0 | Packaging and installs | Clean manual or Vortex install, upgrade/removal and rollback; do not mix deployment methods; both distribution package checks pass for exact release SHA |
| P1 | Developer SDK | Document capabilities, limitations, required release and a sample package; preserve SDK v0.10 binding and test earlier plugins |
| P1 | Custom building pieces/materials/tools | Verify supported game registration and persistence contracts before implementing writes; define namespaced IDs, references, uninstall behavior and save migration |
| P1 | Unknown game updates | Confirm build mismatch blocks activation, then review signatures and fingerprints before allowing new builds |
| P1 | Nexus preview | Check current submission policy, permissions and license notices; upload only tested offline Nexus package, accurate read-only feature claims, required AI disclosure/tags, and supported loader dependency |
| P0 | Stable 1.0.0 | All P0 gates passed on release SHA; no version promotion based only on synthetic tests |

Do not publish a new package or change supported build hashes solely from simulation. Use the original loader separately; game assemblies and generated interop files are not distribution inputs. The live monitor should compare saves and preserve a recovery session. Never infer construction success from cursor or action state.

## CI follow-up

`ci.yml` tests core, loader, Vortex and guards; `manager-preview.yml` packages and checks GitHub/Nexus variants and has a release-specific publication guard; `live-test.yml` exercises PowerShell monitor; `online-preview.yml` is pinned to historical 0.10.x and should be reviewed before using for a new release. Branch packaging must remain nonpublishing. Require CI and live evidence before merging/releasing changes.

Nexus policy: https://help.nexusmods.com/article/180-ai-policy-changes-2026 and https://help.nexusmods.com/article/28-file-submission-guidelines — accurately disclose generated code and listing content; verify classification and tags before upload. This audit does not publish to Nexus.
