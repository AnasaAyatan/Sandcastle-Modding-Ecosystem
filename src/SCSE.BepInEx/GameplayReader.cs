using System.Numerics;
using System.Reflection;
using Sandcastle.Mods.Sdk;

namespace Sandcastle.Mods.BepInExAdapter;

// Only reads public members from the locally generated wrappers. Keep the game
// reference out of the SDK and the distribution. Cache metadata, never objects.
internal sealed class GameplayReader
{
    private readonly Type gameType;
    private readonly Dictionary<(Type, string), MemberInfo> members = new();
    private GameplaySnapshot? last;
    internal GameplaySnapshot? Current => last;
    internal void Reset() => last = null;

    internal GameplayReader(Type gameType) => this.gameType = gameType;

    private object? Read(Type type, object? target, string name)
    {
        if (!members.TryGetValue((type, name), out var member))
        {
            const BindingFlags common = BindingFlags.Public | BindingFlags.FlattenHierarchy;
            var flags = common | (target is null ? BindingFlags.Static : BindingFlags.Instance);
            member = (MemberInfo?)type.GetProperty(name, flags) ?? type.GetField(name, flags)
                ?? throw new MissingMemberException(type.FullName, name);
            members.Add((type, name), member);
        }
        return member is PropertyInfo property ? property.GetValue(target) : ((FieldInfo)member).GetValue(target);
    }

    private object? Read(object target, string name) => Read(target.GetType(), target, name);

    private static string Label(object? value)
    {
        string? text = value?.ToString();
        if (string.IsNullOrWhiteSpace(text) || text.Length > 128 || text.Any(char.IsControl))
            throw new InvalidDataException("Invalid gameplay label.");
        return text;
    }

    private string? ItemType(object? item)
    {
        if (item is null) return null;
        var type = item.GetType();
        const string method = "GetIl2CppType";
        if (!members.TryGetValue((type, method), out var member))
        {
            member = type.GetMethod(method, Type.EmptyTypes)
                ?? throw new MissingMethodException(type.FullName, method);
            members.Add((type, method), member);
        }
        var nativeType = ((MethodInfo)member).Invoke(item, null);
        return nativeType is null ? null : Label(Read(nativeType, "Name"));
    }

    private Vector3? Position(object? point)
    {
        if (point is null) return null;
        if (Read(point, "x") is not float x || Read(point, "y") is not float y ||
            Read(point, "z") is not float z) throw new InvalidDataException("Unexpected cursor type.");
        return float.IsFinite(x) && float.IsFinite(y) && float.IsFinite(z) ? new Vector3(x, y, z) : null;
    }

    internal GameplaySnapshot? ReadChange()
    {
        var game = Read(gameType, null, "Instance");
        if (game is null)
        {
            last = null;
            return null;
        }
        string phase = Label(Read(game, "phase"));
        if (Read(game, "IsPaused") is not bool paused) throw new InvalidDataException("Invalid pause state.");
        var controls = Read(game, "playerControls");
        string? item = null, action = null, drag = null;
        Vector3? cursor = null;
        if (controls is not null)
        {
            item = ItemType(Read(controls, "ActiveItem"));
            action = Label(Read(controls, "actionPhase"));
            drag = Label(Read(controls, "dragPhase"));
            cursor = Position(Read(controls, "cursorPosition"));
        }
        if (last != null && last.Phase == phase && last.IsPaused == paused &&
            last.ActiveItemType == item && last.ActionPhase == action &&
            last.DragPhase == drag && last.CursorPosition == cursor) return null;
        last = new GameplaySnapshot(phase, paused, item, action, drag, cursor);
        return last;
    }
}
