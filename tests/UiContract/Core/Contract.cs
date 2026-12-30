// Compile-time declarations of the subset used by our adapter. Never deploy.
namespace UnityEngine
{
    public class MonoBehaviour : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase
    {
        protected MonoBehaviour(IntPtr handle) : base(handle) { }
    }
    public enum KeyCode { F1=282, F2, F3, F4, F5, F6, F7, F8, F9, F10, F11 }
    public static class Screen { public static int width => 0; public static int height => 0; }
    public struct Vector2 { public float x,y; }
    public struct Vector3 { public Vector3(float x,float y,float z) { } }
    public struct Rect { public Rect(float x,float y,float w,float h) { } }
    public struct Quaternion { public static Quaternion identity => default; }
    public struct Matrix4x4 { public static Matrix4x4 TRS(Vector3 p,Quaternion q,Vector3 s) => default; }
    public struct Color
    {
        public Color(float r,float g,float b,float a) { }
        public static Color white => default;
    }
    public class Texture { }
    public class Texture2D : Texture { public static Texture2D whiteTexture => throw new NotSupportedException(); }
}
namespace UnityEngine.SceneManagement
{
    public static class SceneManager { public static Scene GetActiveScene() => default; }
    public struct SceneHandle { public static implicit operator int(SceneHandle value) => 0; }
    public struct Scene { public SceneHandle handle => default; public string name => string.Empty; }
}
