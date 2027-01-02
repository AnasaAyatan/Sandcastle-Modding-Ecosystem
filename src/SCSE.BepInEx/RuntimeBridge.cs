#if SCSE_RELEASE_RUNTIME
using BepInEx.Logging;
using Sandcastle.Mods.Infrastructure;
using Sandcastle.Mods.ManagedHost;
using Sandcastle.Mods.Runtime;
using Sandcastle.Mods.Sdk;

namespace Sandcastle.Mods.BepInExAdapter;

// Owner-thread bridge. No Harmony patches, game writes, or proprietary references
// beyond the scene snapshot provided by the existing Unity UI component.
internal static class RuntimeBridge
{
    private static ManualLogSource? log;
    private static string? build;
    private static ManagedPlugins.RuntimeSession? session;
    private static bool attempted, stopped;
    private static readonly HashSet<string> activeHashes=new(StringComparer.Ordinal);
    internal static bool IsActive(string hash)=>session is { Running:true } && activeHashes.Contains(hash);
    internal static LaunchOptions? Options { get; private set; }
    private static int? lastHandle;
    private static string? lastName;
    internal static string Status { get; private set; }="Runtime unavailable.";
    internal static void Arm(string buildId, ManualLogSource source)
    {
        if(buildId!=ManagedPreviewContract.Build || Environment.Version.Major!=6) return;
        build=buildId; log=source; Status="Approved profile loads on the first scene.";
    }
    internal static void Tick(int handle,string name)
    {
        var sink=log;
        var target=build;
        if(target is null || sink is null || stopped || string.IsNullOrWhiteSpace(name)) return;
        try
        {
            if(!attempted)
            {
                attempted=true;
                var source = RuntimeActivation.ReadUser(target);
                var options = LaunchOptions.Load(UiLibraryViewReader.UserRoot(), source);
                var activation = options.Effective();
                Options = options;
                if (activation.Code.Length == 0)
                {
                    Status = "All approved mods are off. Select mods for the next launch.";
                    sink.LogInfo("scse.runtime.empty");
                    return;
                }
                reader?.Reset(); // F8 may have sampled before the managed session started.
                nextSample = 0;
                session=ManagedPlugins.Start(activation.Plan,activation.Code,(id,phase,message)=>
                    sink.LogInfo($"scse.runtime.mod: {id} | {phase} | {message}"));
                foreach (var item in activation.Document.Plugins)
                    if (options.Enabled(item.ArchiveSha256)) activeHashes.Add(item.ArchiveSha256);
                Status=$"{session.Count} SCSE mods active | F2: Stop session";
                sink.LogInfo($"scse.runtime.started: profile={activation.Document.Profile} count={session.Count} review={activation.Document.ReviewSha256}");
            }
            if(session is { Running:true } && (lastHandle!=handle || lastName!=name))
            {
                if (lastHandle.HasValue)
                {
                    reader?.Reset();
                    nextSample = 0;
                    visibleBaseline = null;
                    if (!unavailable) GameplayStatus = "Game state pending";
                    session.ObserveGameplayUnavailable();
                }
                lastHandle=handle; lastName=name;
                session.Observe(handle,name);
                sink.LogInfo("scse.runtime.scene: "+name);
            }
        }
        catch(Exception error)
        {
            sink.LogWarning("scse.runtime.blocked-or-failed: "+error.GetType().Name);
            Stop();
            Status = error switch
            {
                DirectoryNotFoundException or FileNotFoundException => "No launch plan. Approve a profile in the desktop manager.",
                InvalidDataException => "Profile changed or invalid. Review and approve it again on the desktop.",
                _ => "Runtime stopped. See the BepInEx log for details."
            };
        }
    }
    private static GameplayReader? reader;
    private static bool unavailable, reportedGameState;
    private static long nextSample;
    private static GameplaySnapshot? visibleBaseline;
    private static int visibleLogCount;
    internal static string GameplayStatus { get; private set; } = "Game state pending";

    // Sample from Update on Unity's thread. A changed game binding disables only
    // this optional feed. Subscriber exceptions follow the normal session cleanup.
    private static void SampleGameplay(long now, bool showStatus)
    {
        if (unavailable || build is null || now < nextSample ||
            (!showStatus && session?.WantsGameplay != true)) return;
        nextSample = now + System.Diagnostics.Stopwatch.Frequency / 10;
        Sandcastle.Mods.Sdk.GameplaySnapshot? change;
        try
        {
            if (reader == null)
            {
                var type = Type.GetType("Game, Assembly-CSharp", throwOnError: true)!;
                reader = new GameplayReader(type);
            }
            change = reader.ReadChange();
            if (reader.Current is null) GameplayStatus = "Waiting for Sandcastle";
            if (change is not null && !reportedGameState)
            {
                reportedGameState = true;
                log?.LogInfo("scse.gameplay.ready");
            }
            if (change is not null)
            {
                var item = change.ActiveItemType ?? "none";
                var mode = change.IsPaused ? "paused" : "active";
                var summary = $"{change.Phase}  |  {mode}  |  Item: {item}";
                GameplayStatus = summary.Length <= 75 ? summary : summary.Substring(0, 72) + "...";
            }
        }
        catch (Exception error)
        {
            unavailable = true;
            reader?.Reset();
            GameplayStatus = "Gameplay data unavailable. Check the BepInEx log.";
            log?.LogWarning("scse.gameplay.unavailable: " + error.GetBaseException().GetType().Name);
            change = null;
        }
        if (showStatus) LogVisibleGameplay(reader?.Current);
        // Outside the binding catch: plugin callback failures remain session failures.
        if (change is not null) session?.ObserveGameplay(change);
        else if (reader?.Current is null) session?.ObserveGameplayUnavailable();
    }

    // Opt-in diagnostic while F8 is open. No coordinates, game objects, save data,
    // or file paths. Cap messages so an interactive session cannot flood the log.
    private static void LogVisibleGameplay(GameplaySnapshot? current)
    {
        var transition = GameplayTransition.Between(visibleBaseline, current);
        visibleBaseline = current;
        if (transition is null || visibleLogCount >= 100) return;
        ++visibleLogCount;
        log?.LogInfo($"scse.gameplay.transition: {transition.Changes} | phase={current?.Phase ?? "none"}" +
            $" | paused={current?.IsPaused} | item={current?.ActiveItemType ?? "none"}" +
            $" | action={current?.ActionPhase ?? "none"} | drag={current?.DragPhase ?? "none"}");
    }

    private static long previousTimestamp;
    internal static void Frame(bool showStatus)
    {
        if (!showStatus) visibleBaseline = null;
        if (!showStatus && session is not { Running: true }) return;
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        var elapsed = previousTimestamp == 0 ? TimeSpan.Zero :
            TimeSpan.FromSeconds((now - previousTimestamp) / (double)System.Diagnostics.Stopwatch.Frequency);
        previousTimestamp = now;
        try
        {
            session?.Frame(elapsed);
            SampleGameplay(now, showStatus);
        }
        catch (Exception error)
        {
            log?.LogWarning("scse.runtime.frame-failed: " + error.GetType().Name);
            Stop();
            Status = "Plugin update failed. Session stopped. See BepInEx log.";
        }
    }

    internal static void Stop()
    {
        if(stopped) return;
        stopped=true;
        if(session is not null)
        {
            session.Dispose();
            session=null;
            log?.LogInfo("scse.runtime.stopped");
        }
        activeHashes.Clear();
        Status="Runtime stopped for this launch.";
    }
}
#endif
