// Reference only. The Windows gate compares compiled calls to the tested adapter.
namespace UnityEngine;

public enum EventType { MouseDown = 0, MouseUp = 1, KeyUp = 5 }
public class Event
{
    public static Event current => throw new NotSupportedException();
    public EventType type => default;
    public EventType rawType => default;
    public int button => 0;
    public Vector2 mousePosition => default;
    public KeyCode keyCode => default;
    public void Use() { }
}
public static class GUI
{
    public static Matrix4x4 matrix { get; set; }
    public static Color color { get; set; }
    public static int depth { get; set; }
    public static bool Button(Rect r,string caption) => false;
    public static void Label(Rect r,string caption) { }
    public static void DrawTexture(Rect r,Texture t) { }
}
