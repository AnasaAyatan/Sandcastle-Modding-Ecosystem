using System.Text.Json;
using Sandcastle.Mods.Infrastructure;
using Sandcastle.Mods.Runtime;

internal static partial class RuntimeActivationTests
{
    private static void LaunchTests(Action<string, Action> test)
    {
        static ActivatedManagedPlan Approved()
        {
            var (view,doc) = Fixture();
            doc.Plugins[0] = doc.Plugins[0] with {
                Settings = new() { ["particles"]="true", ["size"]="1", ["mode"]="dry", ["caption"]="Mine" },
                Declaration = """
                {"schemaVersion":1,"settings":[
                  {"key":"particles","label":"Particles","kind":"boolean","default":"true"},
                  {"key":"size","label":"Size","kind":"integer","default":"1","min":1,"max":2},
                  {"key":"mode","label":"Mode","kind":"choice","default":"dry","choices":["dry","wet"]},
                  {"key":"caption","label":"Caption","kind":"text","default":"Default","maxLength":12}
                ]}
                """
            };
            return Parse(doc,view);
        }
        static void WithOptions(Action<string,ActivatedManagedPlan,LaunchOptions> action)
        {
            string dir = Directory.CreateTempSubdirectory("scmm-launch-").FullName;
            try
            {
                var approved = Approved();
                LaunchOptions.Create(dir, approved);
                action(dir, approved, LaunchOptions.Load(dir, approved));
            }
            finally { Directory.Delete(dir,true); }
        }
        test("save fingerprints include effective launch settings and selected dependency order", () =>
            WithOptions((dir, source, options) =>
            {
                var full = SaveProtection.CaptureLaunch(source);
                SavePlanContext Next() => SaveProtection.CaptureLaunch(options.Effective());
                Check(SaveProtection.Compare(full, Next()).Status == "same-offline-plan");
                Check(!JsonSerializer.Serialize(full).Contains("Mine",StringComparison.Ordinal));
                options.Set(Hash,"size","2");
                Check(SaveProtection.Compare(full, Next()).Warnings.Single().Contains("settings",StringComparison.Ordinal));
                options.Toggle(Hash2);
                options.SaveTo(dir,source.Document.ApprovalId);
                var selected = SaveProtection.CaptureLaunch(LaunchOptions.Load(dir,source).Effective());
                Check(selected.Mods.Single().Id == Core);
                Check(SaveProtection.Compare(full,selected).Warnings.Any(s => s.Contains(Extra,StringComparison.Ordinal)));
                options.Toggle(Hash);
                Check(Next().Mods.Length == 0);
                options.Defaults();
                Check(SaveProtection.Compare(full, Next()).Status == "same-offline-plan");
            }));
        test("next launch rejects broken dependency before writing and allows zero active mods", () =>
            WithOptions((dir, source, options) =>
            {
                var id = source.Document.ApprovalId;
                options.Toggle(Hash);
                Reject(() => options.SaveTo(dir,id));
                Check(LaunchOptions.Load(dir,source).Effective().Code.Length == 2);
                options.Toggle(Hash2);
                options.SaveTo(dir,id);
                var copy = LaunchOptions.Load(dir,source);
                Check(copy.Count == 0 && copy.Effective().Code.Length == 0);
                copy.Toggle(Hash);
                copy.SaveTo(dir,id);
                Check(LaunchOptions.Load(dir,source).Effective().Code.Single().Id == Core);
                copy.Toggle(Hash2);
                Check(copy.Effective().Plan.Order.SequenceEqual(new[] {Core,Extra}));
            }));
        test("next launch rejects unknown packages and out-of-range settings", () =>
            WithOptions((dir, source, options) =>
            {
                Reject(() => options.Toggle(new string('F',64)));
                Reject(() => options.Set(Hash,"size","100"));
                Reject(() => options.Set(Hash,"particles","1"));
                Reject(() => options.Set(Hash,"mode","bad"));
                Reject(() => options.Set(Hash,"caption",new string('x',13)));
                Reject(() => options.Set(Hash2,"size","1"));
                Reject(() => options.Set(Hash,"arbitrary","1"));
                Check(!options.Dirty);
            }));
        test("F9 settings round trip independently of the original approved settings", () =>
            WithOptions((dir, source, options) =>
            {
                options.Step(Hash,0,1);
                options.Step(Hash,1,1);
                options.Step(Hash,1,1);
                options.Step(Hash,2,-1);
                options.Step(Hash,3,-1);
                options.SaveTo(dir,source.Document.ApprovalId);
                var copy = LaunchOptions.Load(dir,source);
                var values = copy.Effective().Code[0].Settings;
                Check(values["particles"]=="false" && values["size"]=="2" &&
                    values["mode"]=="wet" && values["caption"]=="Default");
                Check(!copy.Dirty && source.Code[0].Settings["particles"]=="true");
                copy.Defaults();
                copy.Undo();
                Check(!copy.Dirty && copy.Value(Hash,"mode")=="wet");
                copy.Defaults();
                Check(copy.Value(Hash,"caption")=="Mine" && copy.Value(Hash,"particles")=="true");
            }));
        test("next launch stale approval and simultaneous edits cannot overwrite newer selections", () =>
            WithOptions((dir, source, options) =>
            {
                var other = LaunchOptions.Load(dir,source);
                options.Toggle(Hash2);
                Reject(() => options.SaveTo(dir,Guid.NewGuid()));
                options.SaveTo(dir,source.Document.ApprovalId);
                Reject(() => other.SaveTo(dir,source.Document.ApprovalId));
                Check(!LaunchOptions.Load(dir,source).Enabled(Hash2));
            }));
        test("next launch rejects injected fields, stale identifiers, duplicate and unknown hashes", () =>
        {
            var a = Approved();
            var id = a.Document.ApprovalId;
            void Invalid(object value) => Reject(() => LaunchOptions.Parse(a,JsonSerializer.SerializeToUtf8Bytes(value)));
            var empty = Array.Empty<string>();
            Invalid(new { ApprovalId=id, Enabled=empty, Settings=empty, Code="x" });
            Invalid(new { ApprovalId=Guid.NewGuid(), Enabled=empty, Settings=empty });
            Invalid(new { ApprovalId=id, Enabled=new[]{Hash,Hash}, Settings=empty });
            Invalid(new { ApprovalId=id, Enabled=new[]{new string('D',64)}, Settings=empty });
            var setting = new { Hash, Key="particles", Value="false" };
            Invalid(new { ApprovalId=id, Enabled=empty, Settings=new[]{setting,setting} });
        });
        test("loader preflight pins both reviewed assemblies", () =>
        {
            const string core="8C3FF9591881426EB4A271CDD1969EEC5B7E3F29F164EE070FBDDAED18A465AF";
            const string bridge="E46B8D51D34F09317897AD0797302055E193C5FDAD7DD2CAC8710C41C28A76B7";
            Check(DiagnosticContract.MatchesLoader(core,bridge) && !DiagnosticContract.MatchesLoader(Hash,bridge)
                && !DiagnosticContract.MatchesLoader(core,Hash));
        });
    }
}
