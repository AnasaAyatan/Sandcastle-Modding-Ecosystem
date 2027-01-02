using System.Text.Json;
using Sandcastle.Mods.Core;
using Sandcastle.Mods.Infrastructure;
using Sandcastle.Mods.ManagedHost;
using Sandcastle.Mods.Runtime;
using Sandcastle.Mods.Sdk;

internal static partial class RuntimeActivationTests
{
    private static readonly string Build=ManagedPreviewContract.Build;
    private static readonly string Core=ManagedPreviewContract.CoreId;
    private static readonly string Extra=ManagedPreviewContract.ExtensionId;
    private static readonly string Hash=new('A',64), Hash2=new('B',64);
    private static byte[] Sample()=>File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"SCSE.Example.Managed.dll"));
    private static ModManifest Manifest(string id,params Dependency[] dependencies)=>new()
    { SchemaVersion=1,Id=id,Name=id,Version="1.0.0",ApiVersion="=0.1.0",GameBuilds=new[]{Build},Dependencies=dependencies };

    private static (UiLibraryView View, RuntimeActivationDocument Document) Fixture()
    {
        var view=new UiLibraryView(2,Build,SdkInfo.ApiVersion,7,"default",
            new[]{new UiLibraryPackage(Hash,Core,"1.0.0",true),new UiLibraryPackage(Hash2,Extra,"1.0.0",true)},
            new[]{new UiLibraryProfile("default",2,true)},true,new[]{Core,Extra},Array.Empty<string>(),false,Hash);
        var sample=Sample();
        RuntimeActivationItem Item(ModManifest m,string hash,string entry)=>new(m,hash,entry,
            ManagedPlugins.Inspect(sample,entry).Sha256,sample,new Dictionary<string,string>());
        var doc=new RuntimeActivationDocument(1,Build,SdkInfo.ApiVersion,SdkInfo.ProductVersion,Hash,"default",7,
            UiLibraryViewReader.Digest(view),Hash,new[]{
                Item(Manifest(Core),Hash,ManagedPreviewContract.CoreEntry),
                Item(Manifest(Extra,new Dependency{Id=Core,Version="*"}),Hash2,ManagedPreviewContract.ExtensionEntry)});
        return(view,doc);
    }
    private static ActivatedManagedPlan Parse(RuntimeActivationDocument doc,UiLibraryView view)=>
        RuntimeActivation.Parse(JsonSerializer.SerializeToUtf8Bytes(doc),view);
    private static void Check(bool result) { if(!result) throw new InvalidOperationException("Runtime assertion failed."); }
    private static void Reject(Action action)
    {
        try { action(); }
        catch(Exception e) when(e is InvalidDataException or ArgumentException or InvalidOperationException) { return; }
        throw new InvalidOperationException("Invalid runtime activation accepted.");
    }
    public static void Run(Action<string,Action> test)
    {
        LaunchTests(test);
        test("approved activation binds exact view and recomputes dependency order",()=>
        {
            var (view,doc)=Fixture(); var parsed=Parse(doc,view);
            Check(parsed.Plan.IsValid && parsed.Plan.Order.SequenceEqual(new[]{Core,Extra}) && parsed.Code.Length==2);
        });
        test("activation rejects stale revision, unknown build and wrong package digest",()=>
        {
            var (view,doc)=Fixture();
            Reject(()=>Parse(doc,view with {Revision=8}));
            Reject(()=>Parse(doc with {BuildId="123"},view));
            Reject(()=>Parse(doc with { Plugins=new[]{doc.Plugins[0] with { ArchiveSha256=Hash2 },doc.Plugins[1]} },view));
        });
        test("activation rejects changed assembly and reversed dependency order",()=>
        {
            var (view,doc)=Fixture();
            Reject(()=>Parse(doc with {Plugins=new[]{doc.Plugins[0] with {AssemblySha256=Hash},doc.Plugins[1]}},view));
            Reject(()=>Parse(doc with {Plugins=doc.Plugins.Reverse().ToArray()},view));
        });
        test("actual managed runtime retains two plugins, dispatches repeated observations and stops in reverse",()=>
        {
            var (view,doc)=Fixture(); var parsed=Parse(doc,view);
            var log=new List<string>();
            using var session=ManagedPlugins.Start(parsed.Plan,parsed.Code,(id,phase,message)=>log.Add(id+"|"+phase+"|"+message));
            Check(session.Running && session.Count==2 && !log.Any(l=>l.Contains("|stop|")));
            session.Frame(TimeSpan.Zero);
            session.Frame(TimeSpan.FromMilliseconds(16));
            Check(log.Count(l=>l.Contains("Extension received first update."))==1);
            Check(session.WantsGameplay);
            var snapshot = new GameplaySnapshot("Playing", false, "Shovel", "Idle", "Idle", null);
            session.ObserveGameplay(snapshot);
            session.ObserveGameplay(snapshot);
            Check(log.Count(l => l == Extra + "|log:Information|Active item: Shovel") == 1);
            session.Observe(1,"Beach"); session.Observe(2,"Second");
            Check(log.Count(l=>l.Contains("observed scene:",StringComparison.Ordinal))==4);
            session.Dispose();
            Check(!session.Running && log.Where(l=>l.EndsWith("|stop|complete",StringComparison.Ordinal))
                .SequenceEqual(new[]{Extra+"|stop|complete",Core+"|stop|complete"}));
            session.Dispose();
        });
        test("runtime startup failure cleans up all attempted plugin lifecycles",()=>
        {
            var (view,doc)=Fixture(); var parsed=Parse(doc,view);
            var code=parsed.Code.ToArray(); code[1]=code[1] with {EntryType="Sandcastle.Mods.Example.Managed.FailingPlugin"};
            var log=new List<string>();
            Reject(()=>ManagedPlugins.Start(parsed.Plan,code,(id,phase,message)=>log.Add(id+"|"+phase+"|"+message)));
            Check(log.Where(l=>l.EndsWith("|stop|complete",StringComparison.Ordinal))
                .SequenceEqual(new[]{Extra+"|stop|complete",Core+"|stop|complete"}));
        });
    }
}
