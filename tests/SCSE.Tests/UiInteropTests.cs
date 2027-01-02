using System.Security.Cryptography;
using System.Text.Json;
using Sandcastle.Mods.Sdk;
using Sandcastle.Mods.Infrastructure;
using Sandcastle.Mods.Runtime;

internal static class UiInteropTests
{
    public static void Run(Action<string, Action> test)
    {
        void Check(bool result)
        {
            if (!result) throw new InvalidDataException("Assertion failed.");
        }
        void Fixture(Action<string> inspect)
        {
            var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "scmm-ui-test-" + Guid.NewGuid().ToString("N"))).FullName;
            try { inspect(root); }
            finally { Directory.Delete(root, true); }
        }
        void Reject(Action action)
        {
            try { action(); }
            catch (InvalidDataException) { return; }
            throw new Exception("Invalid UI interop accepted.");
        }

        test("UI preview opens, navigates, closes and reopens", () =>
        {
            var state = new UiPreviewState();
            state.ObserveScene(10);
            Check(!state.Visible && !state.Dismissed);
            state.Open();
            state.ShowCompatibility(true);
            Check(state.Visible && state.CompatibilityPage);
            state.Close();
            Check(!state.Visible && !state.CompatibilityPage);
            state.Open();
            Check(state.Visible && !state.CompatibilityPage);
        });
        test("F9 remains available across active scene changes", () =>
        {
            var state = new UiPreviewState();
            state.ObserveScene(1);
            state.ObserveScene(2); // initial splash transition
            Check(!state.Dismissed);
            state.Open();
            state.ObserveScene(3);
            Check(!state.Visible && !state.Dismissed);
            state.Toggle();
            Check(state.Visible && state.Page == UiPreviewPage.Library);
        });
        test("UI preview manual dismissal is permanent for the launch", () =>
        {
            var state = new UiPreviewState();
            state.Open();
            state.Dismiss();
            state.Open();
            Check(state.Dismissed && !state.Visible);
        });
        UiLibraryView Sample() => new(1, "27471280", SdkInfo.ApiVersion, 1, "default",
            new[] { new UiLibraryPackage(new string('A', 64), "example.core", "1.0.0", true) },
            new[] { new UiLibraryProfile("default", 1, true), new UiLibraryProfile("vanilla", 0, false) },
            true, new[] { "example.core" }, Array.Empty<string>(), false);

        test("UI preview navigation bounds pages and resets tabs", () =>
        {
            var state = new UiPreviewState();
            state.Open();
            state.MovePage(-1, 13, 6);
            Check(state.Offset == 0);
            state.MovePage(1, 13, 6);
            state.MovePage(1, 13, 6);
            state.MovePage(1, 13, 6);
            Check(state.Offset == 12);
            state.SelectPage(UiPreviewPage.Profiles);
            Check(state.Offset == 0 && state.Page == UiPreviewPage.Profiles);
        });
        test("reselecting a tab preserves row and page selection", () =>
        {
            var state = new UiPreviewState();
            state.Open();
            state.SelectPage(UiPreviewPage.Profiles);
            state.MovePage(1, 12, 6);
            state.FocusRow(2, 12);
            state.SelectPage(UiPreviewPage.Profiles);
            Check(state.Offset == 6 && state.FocusIndex == 8);
            state.SelectPage(UiPreviewPage.Library);
            Check(state.Offset == 0 && state.FocusIndex == 0);
        });
        test("UI navigation hit targets match scaled render bounds", () =>
        {
            foreach (var screen in new[] { (640,360), (3840,2160), (960, 540), (1920, 1080), (2560, 1080), (1280, 720) })
            {
                var layout = new UiPreviewLayout(screen.Item1, screen.Item2);
                foreach (var control in UiPreviewLayout.Targets.Where(c => c != UiPreviewControl.None))
                {
                    var rect = layout.Bounds(control);
                    float x = (rect.X + rect.Width / 2) * layout.Scale;
                    float y = (rect.Y + rect.Height / 2) * layout.Scale;
                    Check(layout.Hit(x, y) == control && layout.InPanel(x, y));
                }
                Check(layout.Hit(0, 0) == UiPreviewControl.None);
                Check(layout.Hit((layout.X + 190) * layout.Scale, (layout.Y + 97) * layout.Scale)
                    == UiPreviewControl.None);
            }
        });
        test("clicking rows uses the current offset and ignores empty slots", () =>
        {
            var state = new UiPreviewState();
            state.Open();
            state.SelectPage(UiPreviewPage.Launch);
            state.MovePage(1,8,6);
            state.FocusRow(1,8);
            Check(state.FocusIndex==7);
            state.FocusRow(2,8);
            Check(state.FocusIndex==7);
        });
        test("UI pointer navigation requires matched press and release", () =>
        {
            var pointer = new UiPreviewPointer();
            Check(pointer.Release(UiPreviewControl.Profiles) == UiPreviewControl.None);
            Check(pointer.Press(UiPreviewControl.Profiles));
            Check(pointer.Release(UiPreviewControl.Profiles) == UiPreviewControl.Profiles);
            Check(pointer.Release(UiPreviewControl.Profiles) == UiPreviewControl.None);
            Check(pointer.Press(UiPreviewControl.Library));
            Check(pointer.Release(UiPreviewControl.Compatibility) == UiPreviewControl.None);
            Check(!pointer.Press(UiPreviewControl.None));
            Check(pointer.Release(UiPreviewControl.Refresh) == UiPreviewControl.None);
            Check(pointer.Press(UiPreviewControl.Refresh));
            pointer.Cancel();
            Check(pointer.Release(UiPreviewControl.Refresh) == UiPreviewControl.None);
        });
        test("UI keyboard shortcuts toggle and select tabs only in allowed preview state", () =>
        {
            Check(UiPreviewHotkeys.Resolve(9, false, false) == UiPreviewHotkey.Toggle);
            Check(UiPreviewHotkeys.Resolve(9, true, false) == UiPreviewHotkey.Toggle);
            Check(UiPreviewHotkeys.Resolve(6, true, false) == UiPreviewHotkey.Library);
            Check(UiPreviewHotkeys.Resolve(7, true, false) == UiPreviewHotkey.Profiles);
            Check(UiPreviewHotkeys.Resolve(8, true, false) == UiPreviewHotkey.Compatibility);
            foreach (int key in new[] { 6, 7, 8 })
                Check(UiPreviewHotkeys.Resolve(key, false, false) == UiPreviewHotkey.None);
            foreach (int key in new[] { 6, 7, 8, 9 })
                Check(UiPreviewHotkeys.Resolve(key, true, true) == UiPreviewHotkey.None);
            Check(UiPreviewHotkeys.Resolve(1,true,false) == UiPreviewHotkey.Launch);
            Check(UiPreviewHotkeys.Resolve(1,false,false) == UiPreviewHotkey.None);
            Check(UiPreviewHotkeys.Resolve(12, true, false) == UiPreviewHotkey.None);
            Check(UiPreviewHotkeys.Resolve(10, true, false) == UiPreviewHotkey.EditRow);
            Check(UiPreviewHotkeys.Resolve(11, true, false) == UiPreviewHotkey.StageDraft);
            Check(UiPreviewHotkeys.Resolve(11, false, false) == UiPreviewHotkey.None);
        });
        test("UI preview toggle reopens and respects permanent dismissal", () =>
        {
            var state = new UiPreviewState();
            state.Toggle();
            Check(state.Visible);
            state.SelectPage(UiPreviewPage.Profiles);
            state.Toggle();
            Check(!state.Visible);
            state.Toggle();
            Check(state.Visible && state.Page == UiPreviewPage.Library);
            state.Dismiss();
            state.Toggle();
            Check(state.Dismissed && !state.Visible);
        });
        test("UI draft row focus follows paging and resets when changing tabs", () =>
        {
            var state = new UiPreviewState();
            state.Open();
            for (int i=0;i<7;i++) state.MoveFocus(1, 9, 6);
            Check(state.FocusIndex == 7 && state.Offset == 6);
            state.SelectPage(UiPreviewPage.Profiles);
            Check(state.FocusIndex == 0 && state.Offset == 0);
        });
        test("UI editor keeps draft selection separate from profile switching", () =>
        {
            var view = Sample() with { SchemaVersion = 2, VaultKey = new string('B', 64) };
            var editor = new UiLibraryEditor(view);
            editor.Toggle(0);
            Check(editor.Dirty && !editor.Selected(view.Packages[0].Hash) && view.Packages[0].Selected);
            Reject(() => editor.ChooseProfile(1));
            Check(editor.Draft().SelectedHashes.Length == 0);
            editor.Reset();
            editor.ChooseProfile(1);
            Check(editor.Draft().Kind == "switch-profile" && editor.Target == "vanilla");
            Reject(() => editor.Toggle(0));
            editor.Reset();
            Check(!editor.Dirty);
        });
        test("UI draft store verifies source view, unique IDs and bounded schema", () => Fixture(root =>
        {
            var folder = Path.Combine(root,"view");
            var view = Sample() with { SchemaVersion = 2, VaultKey = new string('B',64) };
            UiLibraryExporter.Publish(folder,view);
            var editor = new UiLibraryEditor(view);
            editor.Toggle(0);
            var draft = editor.Draft();
            var file = UiLibraryDraftStore.Publish(folder,draft,view.BuildId);
            Check(UiLibraryDraftStore.Read(folder,file.Id).Sha256 == file.Sha256);
            var next = UiLibraryDraftStore.Publish(folder,draft,view.BuildId);
            Check(next.Id != file.Id);
            Reject(() => UiLibraryDraftStore.Read(folder,"../x"));
            Reject(() => UiLibraryDraftStore.Validate(draft with { SelectedHashes = new[] { "not-a-hash" } }));
            UiLibraryExporter.Publish(folder,view with { Revision = 2 });
            Reject(() => UiLibraryDraftStore.Publish(folder,draft,view.BuildId));
        }));
        test("UI view parses bounded offline package and profile metadata", () =>
        {
            var result = UiLibraryViewReader.Parse(JsonSerializer.SerializeToUtf8Bytes(Sample()), "27471280");
            Check(result.Packages.Single().Selected && result.Profiles.Length == 2 &&
                result.LoadOrder.SequenceEqual(new[] { "example.core" }) && !result.RuntimeEnabled);
        });
        test("UI view refuses a mismatched game build or runtime authorization", () =>
        {
            Reject(() => UiLibraryViewReader.Parse(JsonSerializer.SerializeToUtf8Bytes(Sample()), "12345"));
            Reject(() => UiLibraryViewReader.Parse(JsonSerializer.SerializeToUtf8Bytes(Sample() with { RuntimeEnabled = true }), "27471280"));
        });
        test("UI view rejects inconsistent plans and duplicate profiles", () =>
        {
            Reject(() => UiLibraryViewReader.Parse(JsonSerializer.SerializeToUtf8Bytes(Sample() with { LoadOrder = Array.Empty<string>() }), "27471280"));
            var sample = Sample();
            Reject(() => UiLibraryViewReader.Parse(JsonSerializer.SerializeToUtf8Bytes(sample with { Profiles = new[] { sample.Profiles[0], sample.Profiles[0] } }), "27471280"));
        });
        test("UI view rejects duplicate JSON fields", () =>
        {
            var json = JsonSerializer.Serialize(Sample()).Replace("\"SchemaVersion\":1", "\"SchemaVersion\":1,\"SchemaVersion\":1", StringComparison.Ordinal);
            Reject(() => UiLibraryViewReader.Parse(System.Text.Encoding.UTF8.GetBytes(json), "27471280"));
        });
        test("UI view publication uses its recognized folder and supports refresh", () => Fixture(root =>
        {
            var folder = Path.Combine(root, "view");
            var path = UiLibraryExporter.Publish(folder, Sample());
            Check(File.Exists(path) && UiLibraryViewReader.Read(folder, "27471280").Revision == 1);
            UiLibraryExporter.Publish(folder, Sample() with { Revision = 2 });
            Check(UiLibraryViewReader.Read(folder, "27471280").Revision == 2);
            Check(Directory.GetFiles(folder).Length == 2);
        }));
        test("UI view publication refuses an unrecognized folder", () => Fixture(root =>
        {
            File.WriteAllText(Path.Combine(root, UiLibraryViewReader.MarkerName), "not-owner");
            Reject(() => UiLibraryExporter.Publish(root, Sample()));
            Check(Directory.GetFiles(root).Length == 1);
        }));
        test("UI metadata audit reports missing modules without enabling runtime", () => Fixture(root =>
        {
            var result = UiInteropAudit.Inspect(root);
            Check(result.Modules.Length > 0 && result.Modules.All(m => !m.Present));
            Check(!result.GameAssemblyPresent && !result.RuntimeEnabled && !result.InstallAuthorized);
            Check(!Directory.EnumerateFileSystemEntries(root).Any());
        }));

        test("UI metadata audit inspects actual managed metadata without modifying file", () => Fixture(root =>
        {
            var assembly = typeof(UiInteropTests).Assembly;
            string name = assembly.GetName().Name!;
            var path = Path.Combine(root, name + ".dll");
            File.Copy(assembly.Location, path);
            var before = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
            var report = UiInteropAudit.InspectModule(root, name, new[] {
                ("UiInteropTests", new[] {"Run", "MissingMethod"}),
                ("MissingType", Array.Empty<string>())
            });
            Check(report.Present && report.Types[0].Present && !report.Types[1].Present);
            Check(report.Types[0].PublicMethods.SequenceEqual(new[] {"Run"}));
            Check(report.Types[0].MissingMethods.SequenceEqual(new[] {"MissingMethod"}));
            Check(before == Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))));
        }));

        test("menu signature audit identifies inheritance and overloaded lifecycle without executing code", () => Fixture(root =>
        {
            var assembly = typeof(UiInteropTests).Assembly;
            string name = assembly.GetName().Name!;
            var path = Path.Combine(root, name + ".dll");
            File.Copy(assembly.Location, path);
            var before = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
            var report = UiInteropAudit.InspectMenuTypes(root, name, new[] {"MenuAuditFixture", "MissingMenu"});
            Check(report[0].Present && !report[1].Present);
            Check(report[0].BaseChain.Contains("MenuAuditBase"));
            Check(report[0].LifecycleMethods.Any(m => m.Contains("MenuAuditFixture.Open(Int32)", StringComparison.Ordinal)));
            Check(report[0].LifecycleMethods.Any(m => m.Contains("MenuAuditFixture.Open(String)", StringComparison.Ordinal)));
            Check(report[0].LifecycleMethods.Any(m => m.Contains("MenuAuditBase.Close()", StringComparison.Ordinal)));
            Check(report[0].UiFields.Any(f => f.Contains("MenuButton", StringComparison.Ordinal)));
            Check(before == Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))));
        }));
        test("menu signature audit reports missing game metadata without enabling runtime", () => Fixture(root =>
        {
            var report = UiInteropAudit.InspectMenu(root);
            Check(report.Candidates.Select(c => c.Type).SequenceEqual(new[] { "LayoutMainMenu", "MainMenuTools", "Game", "GameMenu" }) && report.Candidates.All(c => !c.Present));
            Check(!report.RuntimeEnabled && !report.InstallAuthorized);
        }));
        test("UI metadata audit refuses malformed PE metadata", () => Fixture(root =>
        {
            File.WriteAllText(Path.Combine(root, "UnityEngine.CoreModule.dll"), "not a managed assembly");
            Reject(() => UiInteropAudit.Inspect(root));
        }));

        test("UI metadata audit refuses wrong assembly identity", () => Fixture(root =>
        {
            File.Copy(typeof(UiInteropTests).Assembly.Location, Path.Combine(root, "UnityEngine.CoreModule.dll"));
            Reject(() => UiInteropAudit.Inspect(root));
        }));
    }
}

internal class MenuAuditBase
{
    public void Close() { }
}
internal sealed class MenuAuditFixture : MenuAuditBase
{
    public string MenuButton = "synthetic";
    public void Open(int index) => _ = index;
    public void Open(string name) => _ = name;
}
