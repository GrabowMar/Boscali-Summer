using System;
using System.Collections.Generic;

namespace UnityEngine
{
    public enum KeyCode
    {
        None = 0,
        Backspace = 8,
        Delete = 127,
        Tab = 9,
        Clear = 12,
        Return = 13,
        Pause = 19,
        Escape = 27,
        Space = 32,
        Keypad0 = 256,
        Keypad1 = 257,
        Keypad2 = 258,
        Keypad3 = 259,
        Keypad4 = 260,
        Keypad5 = 261,
        Keypad6 = 262,
        Keypad7 = 263,
        Keypad8 = 264,
        Keypad9 = 265,
        KeypadPeriod = 266,
        KeypadDivide = 267,
        KeypadMultiply = 268,
        KeypadMinus = 269,
        KeypadPlus = 270,
        KeypadEnter = 271,
        KeypadEquals = 272,
        UpArrow = 273,
        DownArrow = 274,
        RightArrow = 275,
        LeftArrow = 276,
        Insert = 277,
        Home = 278,
        End = 279,
        PageUp = 280,
        PageDown = 281,
        F1 = 282,
        F2 = 283,
        F3 = 284,
        F4 = 285,
        F5 = 286,
        F6 = 287,
        F7 = 288,
        F8 = 289,
        F9 = 290,
        F10 = 291,
        F11 = 292,
        F12 = 293,
        F13 = 294,
        F14 = 295,
        F15 = 296,
        Alpha0 = 48,
        Alpha1 = 49,
        Alpha2 = 50,
        Alpha3 = 51,
        Alpha4 = 52,
        Alpha5 = 53,
        Alpha6 = 54,
        Alpha7 = 55,
        Alpha8 = 56,
        Alpha9 = 57,
        Comma = 44,
        Minus = 45,
        Period = 46,
        Slash = 47,
        Semicolon = 59,
        Equals = 61,
        LeftBracket = 91,
        Backslash = 92,
        RightBracket = 93,
        A = 97,
        B = 98,
        C = 99,
        D = 100,
        E = 101,
        F = 102,
        G = 103,
        H = 104,
        I = 105,
        J = 106,
        K = 107,
        L = 108,
        M = 109,
        N = 110,
        O = 111,
        P = 112,
        Q = 113,
        R = 114,
        S = 115,
        T = 116,
        U = 117,
        V = 118,
        W = 119,
        X = 120,
        Y = 121,
        Z = 122,
        RightShift = 303,
        LeftShift = 304,
        RightControl = 305,
        LeftControl = 306,
        RightAlt = 307,
        LeftAlt = 308,
        Mouse0 = 323,
        Mouse1 = 324,
        Mouse2 = 325,
        Mouse3 = 326,
        Mouse4 = 327,
        Mouse5 = 328,
        Mouse6 = 329,
    }

    public enum HideFlags
    {
        None = 0,
        HideInHierarchy = 1,
        HideInInspector = 2,
        DontSaveInEditor = 4,
        NotEditable = 8,
        DontSaveInBuild = 16,
        DontUnloadUnusedAsset = 32,
        DontSave = 52,
        HideAndDontSave = 61
    }

    public enum LogType
    {
        Error = 0,
        Assert = 1,
        Warning = 2,
        Log = 3,
        Exception = 4
    }

    public static class Mathf
    {
        public const float PI = (float)System.Math.PI;
        public const float Deg2Rad = (float)(System.Math.PI / 180.0);
        public const float Rad2Deg = (float)(180.0 / System.Math.PI);

        public static float Clamp(float value, float min, float max) => value < min ? min : value > max ? max : value;
        public static float Clamp01(float value) => value < 0f ? 0f : value > 1f ? 1f : value;
        public static float Max(float a, float b) => a > b ? a : b;
        public static float Min(float a, float b) => a < b ? a : b;
        public static float Abs(float f) => System.Math.Abs(f);
        public static float Sqrt(float f) => (float)System.Math.Sqrt(f);
        public static float Sin(float f) => (float)System.Math.Sin(f);
        public static float Cos(float f) => (float)System.Math.Cos(f);
        public static float Atan2(float y, float x) => (float)System.Math.Atan2(y, x);
        public static float Floor(float f) => (float)System.Math.Floor(f);
        public static float Ceil(float f) => (float)System.Math.Ceiling(f);
        public static float Round(float f) => (float)System.Math.Round(f);
        public static int RoundToInt(float f) => (int)System.Math.Round(f);
        public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
        public static float Repeat(float t, float length) => Clamp(t - Floor(t / length) * length, 0f, length);
        public static int Clamp(int value, int min, int max) => value < min ? min : value > max ? max : value;
        public static int Max(int a, int b) => a > b ? a : b;
        public static int Min(int a, int b) => a < b ? a : b;
        public static int CeilToInt(float f) => (int)System.Math.Ceiling(f);
        public static int FloorToInt(float f) => (int)System.Math.Floor(f);
        public static float Exp(float f) => (float)System.Math.Exp(f);
        public static float Pow(float f, float p) => (float)System.Math.Pow(f, p);
        public static float Log(float f) => (float)System.Math.Log(f);
        public static float Tan(float f) => (float)System.Math.Tan(f);
        public static float Asin(float f) => (float)System.Math.Asin(f);
        public static float Acos(float f) => (float)System.Math.Acos(f);
        public static float InverseLerp(float a, float b, float value) => a != b ? Clamp01((value - a) / (b - a)) : 0f;
        public static bool Approximately(float a, float b) => Abs(b - a) < Max(1E-06f * Max(Abs(a), Abs(b)), float.Epsilon * 8f);
        public static float Sign(float f) => f >= 0f ? 1f : -1f;
        public static float MoveTowards(float current, float target, float maxDelta) =>
            Abs(target - current) <= maxDelta ? target : current + Sign(target - current) * maxDelta;
        // Unity's SmoothStep interpolates from..to with a Hermite curve over a clamped t.
        public static float SmoothStep(float from, float to, float t)
        {
            t = Clamp01(t);
            t = -2f * t * t * t + 3f * t * t;
            return to * t + from * (1f - t);
        }
        public static float DeltaAngle(float current, float target)
        {
            float delta = Repeat(target - current, 360f);
            return delta > 180f ? delta - 360f : delta;
        }
    }

    public struct Vector2
    {
        public float x, y;
        public Vector2(float x, float y) { this.x = x; this.y = y; }
        public static Vector2 zero => new Vector2(0f, 0f);
        public static Vector2 operator *(Vector2 a, float d) => new Vector2(a.x * d, a.y * d);
        public static Vector2 operator *(float d, Vector2 a) => new Vector2(a.x * d, a.y * d);
        public float magnitude => (float)System.Math.Sqrt(x * x + y * y);
        public float sqrMagnitude => x * x + y * y;
        public void Normalize()
        {
            float m = magnitude;
            this = m > 1e-5f ? new Vector2(x / m, y / m) : zero;
        }
    }

    public struct Vector3
    {
        public float x, y, z;
        public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public static Vector3 zero => new Vector3(0f, 0f, 0f);
        public static Vector3 up => new Vector3(0f, 1f, 0f);
        public static Vector3 down => new Vector3(0f, -1f, 0f);
        public static Vector3 right => new Vector3(1f, 0f, 0f);
        public static Vector3 forward => new Vector3(0f, 0f, 1f);
        public static Vector3 Min(Vector3 a, Vector3 b) => new Vector3(System.Math.Min(a.x, b.x), System.Math.Min(a.y, b.y), System.Math.Min(a.z, b.z));
        public static Vector3 Max(Vector3 a, Vector3 b) => new Vector3(System.Math.Max(a.x, b.x), System.Math.Max(a.y, b.y), System.Math.Max(a.z, b.z));
        public float magnitude => (float)System.Math.Sqrt(x * x + y * y + z * z);
        public float sqrMagnitude => x * x + y * y + z * z;
        public Vector3 normalized
        {
            get
            {
                float m = magnitude;
                return m > 1e-6f ? new Vector3(x / m, y / m, z / m) : zero;
            }
        }
        public static Vector3 operator +(Vector3 a, Vector3 b) => new Vector3(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new Vector3(a.x - b.x, a.y - b.y, a.z - b.z);
        public static Vector3 operator -(Vector3 a) => new Vector3(-a.x, -a.y, -a.z);
        public static Vector3 operator *(Vector3 a, float d) => new Vector3(a.x * d, a.y * d, a.z * d);
        public static Vector3 operator *(float d, Vector3 a) => new Vector3(a.x * d, a.y * d, a.z * d);
        public static Vector3 operator /(Vector3 a, float d) => new Vector3(a.x / d, a.y / d, a.z / d);
        public static bool operator ==(Vector3 lhs, Vector3 rhs) => (lhs - rhs).sqrMagnitude < 1e-10f;
        public static bool operator !=(Vector3 lhs, Vector3 rhs) => !(lhs == rhs);
        public override bool Equals(object obj) => obj is Vector3 v && x == v.x && y == v.y && z == v.z;
        public override int GetHashCode() => HashCode.Combine(x, y, z);
        public static float Dot(Vector3 a, Vector3 b) => a.x * b.x + a.y * b.y + a.z * b.z;
        public static Vector3 Cross(Vector3 a, Vector3 b) => new Vector3(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
        public static float Angle(Vector3 from, Vector3 to)
        {
            float denom = (float)System.Math.Sqrt(from.sqrMagnitude * to.sqrMagnitude);
            if (denom < 1e-6f) return 0f;
            float dot = Mathf.Clamp(Dot(from, to) / denom, -1f, 1f);
            return (float)System.Math.Acos(dot) * Mathf.Rad2Deg;
        }
        public static Vector3 RotateTowards(Vector3 current, Vector3 target, float maxRadiansDelta, float maxMagnitudeDelta) => target;
        public static float Distance(Vector3 a, Vector3 b) => (a - b).magnitude;
        public static Vector3 Lerp(Vector3 a, Vector3 b, float t) => a + (b - a) * Mathf.Clamp01(t);
        public static Vector3 MoveTowards(Vector3 current, Vector3 target, float maxDistanceDelta)
        {
            Vector3 d = target - current;
            float m = d.magnitude;
            return m <= maxDistanceDelta || m < 1e-6f ? target : current + d / m * maxDistanceDelta;
        }
        public static Vector3 ClampMagnitude(Vector3 v, float maxLength)
        {
            float m = v.magnitude;
            return m > maxLength && m > 1e-6f ? v / m * maxLength : v;
        }
        public static float SignedAngle(Vector3 from, Vector3 to, Vector3 axis)
        {
            float angle = Angle(from, to);
            return Dot(axis, Cross(from, to)) < 0f ? -angle : angle;
        }
        public static Vector3 ProjectOnPlane(Vector3 vector, Vector3 planeNormal)
        {
            float square = planeNormal.sqrMagnitude;
            return square < 1e-12f ? vector : vector - planeNormal * (Dot(vector, planeNormal) / square);
        }
    }

    public struct Vector4
    {
        public float x, y, z, w;
        public Vector4(float x, float y, float z, float w) { this.x = x; this.y = y; this.z = z; this.w = w; }
        public static Vector4 zero => new Vector4(0f, 0f, 0f, 0f);
    }

    public struct Quaternion
    {
        public float x, y, z, w;
        public static Quaternion identity => new Quaternion { w = 1f };
        public static Quaternion AngleAxis(float angle, Vector3 axis)
        {
            Vector3 n = axis.normalized;
            if (n.sqrMagnitude < 0.5f) return identity;
            float half = angle * Mathf.Deg2Rad * 0.5f, s = Mathf.Sin(half);
            return new Quaternion { x = n.x * s, y = n.y * s, z = n.z * s, w = Mathf.Cos(half) };
        }
        public static Quaternion operator *(Quaternion a, Quaternion b) => new Quaternion
        {
            x = a.w * b.x + a.x * b.w + a.y * b.z - a.z * b.y,
            y = a.w * b.y + a.y * b.w + a.z * b.x - a.x * b.z,
            z = a.w * b.z + a.z * b.w + a.x * b.y - a.y * b.x,
            w = a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z,
        };
    }

    public struct Color
    {
        public float r, g, b, a;
        public Color(float r, float g, float b, float a = 1f) { this.r = r; this.g = g; this.b = b; this.a = a; }
    }

    public struct Color32
    {
        public byte r, g, b, a;
        public Color32(byte r, byte g, byte b, byte a) { this.r = r; this.g = g; this.b = b; this.a = a; }
    }

    public struct Rect
    {
        public float x, y, width, height;
    }

    public class Object
    {
        public string name { get; set; } = "";
        public HideFlags hideFlags { get; set; }
        public bool Destroyed { get; private set; }
        public static void Destroy(Object obj) { if (obj != null) obj.Destroyed = true; }
        public static void DestroyImmediate(Object obj) { if (obj != null) obj.Destroyed = true; }
        public static void DontDestroyOnLoad(Object target) { }
    }

    public class ScriptableObject : Object
    {
        public static T CreateInstance<T>() where T : ScriptableObject =>
            (T)Activator.CreateInstance(typeof(T), nonPublic: true);
    }

    public class Component : Object
    {
        public Transform transform { get; internal set; }
        public GameObject gameObject { get; internal set; }
    }

    public class Behaviour : Component
    {
        public bool enabled { get; set; } = true;
    }

    public class MonoBehaviour : Behaviour
    {
        public void StopAllCoroutines() { }
    }

    public class Transform : Component
    {
        public Transform() { transform = this; }
        public Vector3 position { get; set; }
        public Vector3 localPosition { get; set; }
        public Vector3 forward { get; set; } = Vector3.forward;
        public Transform parent { get; set; }
        public Quaternion localRotation { get; set; } = Quaternion.identity;
        public void SetLocalPositionAndRotation(Vector3 position, Quaternion rotation) { localPosition = position; localRotation = rotation; }
        // This stand-in keeps no hierarchy of poses, so it refuses instead of answering wrongly.
        private const string NoPoses = "the test stub of Transform cannot convert between spaces";
        public Vector3 TransformDirection(Vector3 direction) => throw new NotSupportedException(NoPoses);
        public Vector3 TransformVector(Vector3 vector) => throw new NotSupportedException(NoPoses);
        public Vector3 InverseTransformDirection(Vector3 direction) => throw new NotSupportedException(NoPoses);
        public Vector3 InverseTransformVector(Vector3 vector) => throw new NotSupportedException(NoPoses);
    }

    public sealed class GameObject : Object
    {
        private readonly List<Component> components = new List<Component>();
        public Transform transform { get; } = new Transform();

        public GameObject() { }
        public GameObject(string name) { this.name = name; }

        public T AddComponent<T>() where T : Component
        {
            var c = (T)Activator.CreateInstance(typeof(T), nonPublic: true);
            c.gameObject = this;
            c.transform = transform;
            components.Add(c);
            return c;
        }

        public T GetComponent<T>() where T : Component
        {
            for (int i = components.Count - 1; i >= 0; i--)
                if (components[i] is T match && !match.Destroyed) return match;
            return null;
        }
    }

    public sealed class Sprite : Object { }
    public sealed class Texture2D : Object { }
    public sealed class Camera : Behaviour { }
    public sealed class MeshRenderer : Component { }
    public sealed class Mesh : Object { }
    public sealed class LODGroup : Component { }

    public static class Time
    {
        public static float fixedDeltaTime = 1f / 60f;
        public static float timeSinceLevelLoad = 0f;
        public static float unscaledTime = 0f;
    }

    public static class Input
    {
        public static bool GetKey(KeyCode key) => false;
        public static bool GetKeyDown(KeyCode key) => false;
    }

    public static class Application
    {
        public static bool isBatchMode { get; set; }
        public static string version => "test";
        public static string unityVersion => "6000.3.28f1";
        public static string dataPath => AppContext.BaseDirectory;
    }

    public static class SystemInfo
    {
        public static string operatingSystem => Environment.OSVersion.ToString();
    }

    public static class ColorUtility
    {
        public static bool TryParseHtmlString(string htmlString, out Color color) { color = default; return false; }
        public static string ToHtmlStringRGBA(Color color) => "FFFFFFFF";
    }

    public static class JsonUtility
    {
        public static string ToJson(object obj) => "{}";
        public static T FromJson<T>(string json) => default;
    }

    public static class Resources
    {
        public static T[] FindObjectsOfTypeAll<T>() where T : Object => Array.Empty<T>();
    }

    public sealed class AudioClip : Object
    {
        public int samples { get; private set; }
        public int channels { get; private set; }
        public int frequency { get; private set; }
        public float[] LastData { get; private set; }

        public static AudioClip Create(string name, int lengthSamples, int channels, int frequency, bool stream)
        {
            _ = stream;
            return new AudioClip
            {
                name = name ?? string.Empty,
                samples = lengthSamples,
                channels = channels,
                frequency = frequency,
            };
        }

        public bool SetData(float[] data, int offsetSamples)
        {
            _ = offsetSamples;
            if (data == null) return false;
            LastData = (float[])data.Clone();
            return true;
        }
    }

    public enum AudioRolloffMode
    {
        Logarithmic = 0,
        Linear = 1,
        Custom = 2,
    }

    public sealed class AudioSource : Behaviour
    {
        public bool playOnAwake { get; set; } = true;
        public bool loop { get; set; }
        public float spatialBlend { get; set; } = 0.5f;
        public float dopplerLevel { get; set; } = 1f;
        public float reverbZoneMix { get; set; } = 1f;
        public AudioRolloffMode rolloffMode { get; set; } = AudioRolloffMode.Linear;
        public float minDistance { get; set; } = 1f;
        public float maxDistance { get; set; } = 500f;
        public float volume { get; set; } = 1f;
        public int priority { get; set; } = 128;
    }
}

namespace UnityEngine.SceneManagement
{
    public struct Scene
    {
        public string name { get; set; }
    }

    public enum LoadSceneMode
    {
        Single = 0,
        Additive = 1
    }

    public static class SceneManager
    {
        public static event Action<Scene, LoadSceneMode> sceneLoaded;
        public static void RaiseSceneLoaded(Scene scene, LoadSceneMode mode) => sceneLoaded?.Invoke(scene, mode);
    }
}
