namespace Sandcastle.Mods.Sdk;

/// <summary>Immutable, read-only scene observation. This is not a scene-loaded
/// notification or a permission to access Unity/game objects.</summary>
public enum SceneObservationOrigin { Synthetic, UnityGui }

public sealed class SceneObservation
{
    public int Sequence { get; }
    public int SceneHandle { get; }
    public string SceneName { get; }
    public SceneObservationOrigin Origin { get; }

    public SceneObservation(int sequence, int sceneHandle, string sceneName, SceneObservationOrigin origin)
    {
        if (sequence <= 0 || string.IsNullOrWhiteSpace(sceneName) || sceneName.Length > 128 ||
            sceneName.Any(char.IsControl) || (origin != SceneObservationOrigin.Synthetic && origin != SceneObservationOrigin.UnityGui))
            throw new ArgumentException("Invalid scene observation.");
        Sequence = sequence;
        SceneHandle = sceneHandle;
        SceneName = sceneName;
        Origin = origin;
    }
}

/// <summary>Optional scene capability. Subscribers register during Initialize
/// or Start, run synchronously in dependency order after startup, and are
/// removed on cleanup. Disposing a token cancels that subscription.</summary>
public interface IModSceneContext : IModContext
{
    IDisposable SubscribeSceneObserved(Action<SceneObservation> handler);
}
