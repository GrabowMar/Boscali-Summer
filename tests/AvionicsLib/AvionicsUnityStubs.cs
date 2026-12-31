using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Collections;

namespace Unity.Collections
{
    public unsafe struct NativeArray<T> : IDisposable, IEnumerable<T> where T : unmanaged
    {
        private readonly T[] array;

        public NativeArray(T[] backing) => array = backing;

        public int Length => array != null ? array.Length : 0;

        public T this[int index]
        {
            get => array[index];
            set => array[index] = value;
        }

        public void Dispose() { }
        public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)(array ?? Array.Empty<T>())).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}

namespace Unity.Profiling
{
    public readonly struct ProfilerMarker
    {
        public readonly struct AutoScope : IDisposable
        {
            public void Dispose() { }
        }

        public ProfilerMarker(string name) { _ = name; }
        public AutoScope Auto() => default;
    }
}

namespace UnityEngine.TextCore
{
    public enum OTL_FeatureTag : uint
    {
        kern = 0x6B65726Eu,
    }
}

namespace UnityEngine
{
    [AttributeUsage(AttributeTargets.Class, Inherited = true, AllowMultiple = false)]
    public sealed class DisallowMultipleComponent : Attribute
    {
    }

    [Flags]
    public enum HideFlags
    {
        None = 0,
        HideAndDontSave = 61,
    }

    public enum ColorSpace
    {
        Uninitialized = -1,
        Gamma = 0,
        Linear = 1,
    }

    public enum RenderMode
    {
        ScreenSpaceOverlay = 0,
        ScreenSpaceCamera = 1,
        WorldSpace = 2,
    }

    [Flags]
    public enum AdditionalCanvasShaderChannels
    {
        None = 0,
        TexCoord1 = 1,
        TexCoord2 = 2,
        TexCoord3 = 4,
        Normal = 8,
        Tangent = 16,
    }

    public enum TextureFormat
    {
        RGBA32 = 4,
        DXT5 = 12,
    }

    public enum TextureWrapMode
    {
        Repeat = 0,
        Clamp = 1,
    }

    public enum FilterMode
    {
        Point = 0,
        Bilinear = 1,
        Trilinear = 2,
    }

    public enum SpriteMeshType
    {
        FullRect = 0,
        Tight = 1,
    }

    public enum KeyCode
    {
        None = 0,
        Return = 13,
        Escape = 27,
        KeypadEnter = 271,
        UpArrow = 273,
        DownArrow = 274,
        RightArrow = 275,
        LeftArrow = 276,
        PageUp = 280,
        PageDown = 281,
    }

    public struct Vector2 : IEquatable<Vector2>
    {
        public float x;
        public float y;

        public Vector2(float x, float y) { this.x = x; this.y = y; }

        public static Vector2 zero => new Vector2(0f, 0f);
        public static Vector2 one => new Vector2(1f, 1f);
        public static Vector2 up => new Vector2(0f, 1f);
        public static Vector2 right => new Vector2(1f, 0f);

        public float sqrMagnitude => x * x + y * y;
        public float magnitude => (float)Math.Sqrt(sqrMagnitude);

        public static Vector2 Lerp(Vector2 a, Vector2 b, float t)
        {
            t = Mathf.Clamp01(t);
            return new Vector2(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t);
        }

        public static Vector2 operator +(Vector2 a, Vector2 b) => new Vector2(a.x + b.x, a.y + b.y);
        public static Vector2 operator -(Vector2 a, Vector2 b) => new Vector2(a.x - b.x, a.y - b.y);
        public static Vector2 operator -(Vector2 a) => new Vector2(-a.x, -a.y);
        public static Vector2 operator *(Vector2 a, float d) => new Vector2(a.x * d, a.y * d);
        public static Vector2 operator *(float d, Vector2 a) => new Vector2(a.x * d, a.y * d);
        public static Vector2 operator /(Vector2 a, float d) => new Vector2(a.x / d, a.y / d);
        public static bool operator ==(Vector2 lhs, Vector2 rhs) =>
            Mathf.Abs(lhs.x - rhs.x) < 1e-5f && Mathf.Abs(lhs.y - rhs.y) < 1e-5f;
        public static bool operator !=(Vector2 lhs, Vector2 rhs) => !(lhs == rhs);

        public static implicit operator Vector3(Vector2 v) => new Vector3(v.x, v.y, 0f);
        public static implicit operator Vector2(Vector3 v) => new Vector2(v.x, v.y);

        public bool Equals(Vector2 other) => this == other;
        public override bool Equals(object obj) => obj is Vector2 other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(x, y);
    }

    public struct Vector3 : IEquatable<Vector3>
    {
        public float x;
        public float y;
        public float z;

        public Vector3(float x, float y, float z = 0f) { this.x = x; this.y = y; this.z = z; }

        public static Vector3 zero => new Vector3(0f, 0f, 0f);
        public static Vector3 one => new Vector3(1f, 1f, 1f);
        public static Vector3 up => new Vector3(0f, 1f, 0f);
        public static Vector3 down => new Vector3(0f, -1f, 0f);
        public static Vector3 right => new Vector3(1f, 0f, 0f);
        public static Vector3 left => new Vector3(-1f, 0f, 0f);
        public static Vector3 forward => new Vector3(0f, 0f, 1f);

        public float sqrMagnitude => x * x + y * y + z * z;
        public float magnitude => (float)Math.Sqrt(sqrMagnitude);

        public static Vector3 Lerp(Vector3 a, Vector3 b, float t)
        {
            t = Mathf.Clamp01(t);
            return new Vector3(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t, a.z + (b.z - a.z) * t);
        }

        public static Vector3 operator +(Vector3 a, Vector3 b) => new Vector3(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new Vector3(a.x - b.x, a.y - b.y, a.z - b.z);
        public static Vector3 operator -(Vector3 a) => new Vector3(-a.x, -a.y, -a.z);
        public static Vector3 operator *(Vector3 a, float d) => new Vector3(a.x * d, a.y * d, a.z * d);
        public static Vector3 operator *(float d, Vector3 a) => new Vector3(a.x * d, a.y * d, a.z * d);
        public static Vector3 operator /(Vector3 a, float d) => new Vector3(a.x / d, a.y / d, a.z / d);
        public static bool operator ==(Vector3 lhs, Vector3 rhs) =>
            Mathf.Abs(lhs.x - rhs.x) < 1e-5f && Mathf.Abs(lhs.y - rhs.y) < 1e-5f && Mathf.Abs(lhs.z - rhs.z) < 1e-5f;
        public static bool operator !=(Vector3 lhs, Vector3 rhs) => !(lhs == rhs);

        public bool Equals(Vector3 other) => this == other;
        public override bool Equals(object obj) => obj is Vector3 other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(x, y, z);
    }

    public struct Vector4 : IEquatable<Vector4>
    {
        public float x;
        public float y;
        public float z;
        public float w;

        public Vector4(float x, float y, float z = 0f, float w = 0f)
        {
            this.x = x; this.y = y; this.z = z; this.w = w;
        }

        public static Vector4 zero => new Vector4(0f, 0f, 0f, 0f);

        public static Vector4 Lerp(Vector4 a, Vector4 b, float t)
        {
            t = Mathf.Clamp01(t);
            return new Vector4(
                a.x + (b.x - a.x) * t,
                a.y + (b.y - a.y) * t,
                a.z + (b.z - a.z) * t,
                a.w + (b.w - a.w) * t);
        }

        public static implicit operator Vector4(Vector2 v) => new Vector4(v.x, v.y, 0f, 0f);
        public static implicit operator Vector2(Vector4 v) => new Vector2(v.x, v.y);

        public bool Equals(Vector4 other) => x == other.x && y == other.y && z == other.z && w == other.w;
        public override bool Equals(object obj) => obj is Vector4 other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(x, y, z, w);
        public static bool operator ==(Vector4 a, Vector4 b) => a.Equals(b);
        public static bool operator !=(Vector4 a, Vector4 b) => !a.Equals(b);
    }

    public struct Quaternion : IEquatable<Quaternion>
    {
        public float x;
        public float y;
        public float z;
        public float w;

        public Quaternion(float x, float y, float z, float w)
        {
            this.x = x; this.y = y; this.z = z; this.w = w;
        }

        public static Quaternion identity => new Quaternion(0f, 0f, 0f, 1f);
        public static Quaternion Euler(float x, float y, float z) => new Quaternion(x, y, z, 1f);

        public bool Equals(Quaternion other) => x == other.x && y == other.y && z == other.z && w == other.w;
        public override bool Equals(object obj) => obj is Quaternion other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(x, y, z, w);
        public static bool operator ==(Quaternion a, Quaternion b) => a.Equals(b);
        public static bool operator !=(Quaternion a, Quaternion b) => !a.Equals(b);
    }

    public struct Matrix4x4
    {
        public static Matrix4x4 identity => default;
        public static Matrix4x4 operator *(Matrix4x4 lhs, Matrix4x4 rhs) { _ = lhs; return rhs; }
        public static Vector4 operator *(Matrix4x4 lhs, Vector4 vector) { _ = lhs; return vector; }
        public Vector3 MultiplyPoint3x4(Vector3 point) => point;
    }

    public struct Rect : IEquatable<Rect>
    {
        public float x;
        public float y;
        public float width;
        public float height;

        public Rect(float x, float y, float width, float height)
        {
            this.x = x; this.y = y; this.width = width; this.height = height;
        }

        public float xMin => x;
        public float yMin => y;
        public float xMax => x + width;
        public float yMax => y + height;
        public Vector2 size => new Vector2(width, height);
        public Vector2 center => new Vector2(x + width * 0.5f, y + height * 0.5f);
        public bool Contains(Vector2 point) =>
            point.x >= xMin && point.x < xMax && point.y >= yMin && point.y < yMax;

        public bool Equals(Rect other) => x == other.x && y == other.y && width == other.width && height == other.height;
        public override bool Equals(object obj) => obj is Rect other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(x, y, width, height);
        public static bool operator ==(Rect lhs, Rect rhs) => lhs.Equals(rhs);
        public static bool operator !=(Rect lhs, Rect rhs) => !lhs.Equals(rhs);
    }

    public struct Color : IEquatable<Color>
    {
        public float r;
        public float g;
        public float b;
        public float a;

        public Color(float r, float g, float b, float a = 1f)
        {
            this.r = r; this.g = g; this.b = b; this.a = a;
        }

        public static Color white => new Color(1f, 1f, 1f, 1f);
        public static Color black => new Color(0f, 0f, 0f, 1f);
        public static Color clear => new Color(0f, 0f, 0f, 0f);

        public static Color Lerp(Color a, Color b, float t)
        {
            t = Mathf.Clamp01(t);
            return LerpUnclamped(a, b, t);
        }

        public static Color LerpUnclamped(Color a, Color b, float t) =>
            new Color(
                a.r + (b.r - a.r) * t,
                a.g + (b.g - a.g) * t,
                a.b + (b.b - a.b) * t,
                a.a + (b.a - a.a) * t);

        public static Color operator +(Color a, Color b) => new Color(a.r + b.r, a.g + b.g, a.b + b.b, a.a + b.a);
        public static Color operator -(Color a, Color b) => new Color(a.r - b.r, a.g - b.g, a.b - b.b, a.a - b.a);
        public static Color operator *(Color a, Color b) => new Color(a.r * b.r, a.g * b.g, a.b * b.b, a.a * b.a);
        public static Color operator *(Color a, float b) => new Color(a.r * b, a.g * b, a.b * b, a.a * b);
        public static Color operator *(float b, Color a) => new Color(a.r * b, a.g * b, a.b * b, a.a * b);

        public static implicit operator Color32(Color c) => new Color32(
            (byte)(Mathf.Clamp01(c.r) * 255f),
            (byte)(Mathf.Clamp01(c.g) * 255f),
            (byte)(Mathf.Clamp01(c.b) * 255f),
            (byte)(Mathf.Clamp01(c.a) * 255f));

        public static implicit operator Color(Color32 c) =>
            new Color(c.r / 255f, c.g / 255f, c.b / 255f, c.a / 255f);

        public bool Equals(Color other) => r == other.r && g == other.g && b == other.b && a == other.a;
        public override bool Equals(object obj) => obj is Color other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(r, g, b, a);
        public static bool operator ==(Color lhs, Color rhs) => lhs.Equals(rhs);
        public static bool operator !=(Color lhs, Color rhs) => !lhs.Equals(rhs);
    }

    public struct Color32
    {
        public byte r;
        public byte g;
        public byte b;
        public byte a;

        public Color32(byte r, byte g, byte b, byte a)
        {
            this.r = r; this.g = g; this.b = b; this.a = a;
        }
    }

    public struct UIVertex
    {
        public static UIVertex simpleVert => default;
        public Vector3 position;
        public Color32 color;
        public Vector4 uv0;
    }

    public static class Mathf
    {
        public const float PI = 3.14159274f;
        public const float Deg2Rad = PI / 180f;
        public const float Rad2Deg = 180f / PI;

        public static float Abs(float f) => Math.Abs(f);
        public static int Abs(int value) => Math.Abs(value);
        public static float Min(float a, float b) => a < b ? a : b;
        public static int Min(int a, int b) => a < b ? a : b;
        public static float Max(float a, float b) => a > b ? a : b;
        public static int Max(int a, int b) => a > b ? a : b;
        public static float Clamp(float value, float min, float max) => value < min ? min : value > max ? max : value;
        public static int Clamp(int value, int min, int max) => value < min ? min : value > max ? max : value;
        public static float Clamp01(float value) => value < 0f ? 0f : value > 1f ? 1f : value;
        public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
        public static float InverseLerp(float a, float b, float value) =>
            Math.Abs(b - a) > 1e-6f ? Clamp01((value - a) / (b - a)) : 0f;
        public static float Sin(float f) => (float)Math.Sin(f);
        public static float Cos(float f) => (float)Math.Cos(f);
        public static float Sqrt(float f) => (float)Math.Sqrt(f);
        public static float Pow(float f, float p) => (float)Math.Pow(f, p);
        public static float Exp(float power) => (float)Math.Exp(power);
        public static float Floor(float f) => (float)Math.Floor(f);
        public static float Ceil(float f) => (float)Math.Ceiling(f);
        public static float Round(float f) => (float)Math.Round(f);
        public static int FloorToInt(float f) => (int)Math.Floor(f);
        public static int CeilToInt(float f) => (int)Math.Ceiling(f);
        public static int RoundToInt(float f) => (int)Math.Round(f);
        public static float Atan2(float y, float x) => (float)Math.Atan2(y, x);
        public static bool Approximately(float a, float b) =>
            Math.Abs(b - a) < Math.Max(1e-6f * Math.Max(Math.Abs(a), Math.Abs(b)), 1e-6f * 8f);
    }

    public static class Debug
    {
        public static void Log(object message) { _ = message; }
        public static void LogWarning(object message) { _ = message; }
        public static void LogError(object message) { _ = message; }
    }

    public static class Application
    {
        public static bool isPlaying => true;
        public static bool isBatchMode => false;
    }

    public static class Time
    {
        public static int frameCount => 0;
        public static float time => 0f;
        public static float unscaledTime => 0f;
        public static float deltaTime => 0.016f;
        public static float unscaledDeltaTime => 0.016f;
    }

    public static class Screen
    {
        public static int width => 1920;
        public static int height => 1080;
        public static Rect safeArea => new Rect(0f, 0f, 1920f, 1080f);
    }

    public static class QualitySettings
    {
        public static ColorSpace activeColorSpace => ColorSpace.Linear;
    }

    public static class Input
    {
        public static Vector3 mousePosition => Vector3.zero;
        public static bool GetKey(KeyCode key) { _ = key; return false; }
        public static bool GetKeyDown(KeyCode key) { _ = key; return false; }
        public static bool GetMouseButton(int button) { _ = button; return false; }
        public static bool GetMouseButtonDown(int button) { _ = button; return false; }
        public static bool GetMouseButtonUp(int button) { _ = button; return false; }
    }

    public class Object
    {
        public string name { get; set; } = string.Empty;
        public HideFlags hideFlags { get; set; }

        public static void Destroy(Object obj) { _ = obj; }
        public static void DestroyImmediate(Object obj) { _ = obj; }
        public static void DontDestroyOnLoad(Object target) { _ = target; }
        public static T Instantiate<T>(T original) where T : Object => original;
    }

    public class Component : Object
    {
        public GameObject gameObject { get; internal set; }
        public Transform transform => gameObject != null ? gameObject.transform : null;

        public T GetComponent<T>() where T : class => gameObject != null ? gameObject.GetComponent<T>() : null;
        public bool TryGetComponent<T>(out T component) where T : class
        {
            component = GetComponent<T>();
            return component != null;
        }
        public T GetComponentInParent<T>() where T : class => GetComponent<T>();
        public T GetComponentInChildren<T>(bool includeInactive = false) where T : class
        {
            _ = includeInactive;
            return GetComponent<T>();
        }
        public T[] GetComponentsInChildren<T>(bool includeInactive = false) where T : class
        {
            _ = includeInactive;
            return Array.Empty<T>();
        }
        public void GetComponentsInChildren<T>(bool includeInactive, List<T> results)
        {
            _ = includeInactive;
            results?.Clear();
        }
        public void GetComponentsInChildren<T>(List<T> results) => GetComponentsInChildren(false, results);
    }

    public class Behaviour : Component
    {
        public bool enabled { get; set; } = true;
        public bool isActiveAndEnabled => enabled && gameObject != null && gameObject.activeInHierarchy;
    }

    public class Coroutine { }

    public class WaitForSecondsRealtime
    {
        public WaitForSecondsRealtime(float seconds) { }
    }

    public class MonoBehaviour : Behaviour
    {
        public Coroutine StartCoroutine(System.Collections.IEnumerator routine) => null;
    }

    public class Transform : Component, IEnumerable<Transform>
    {
        public Transform parent { get; private set; }
        public Vector3 position { get; set; }
        public Vector3 localPosition { get; set; }
        public Quaternion localRotation { get; set; } = Quaternion.identity;
        public Vector3 localScale { get; set; } = Vector3.one;
        public Vector3 lossyScale => localScale;
        public Matrix4x4 localToWorldMatrix => Matrix4x4.identity;
        public Matrix4x4 worldToLocalMatrix => Matrix4x4.identity;
        public int childCount => 0;

        public void SetParent(Transform p, bool worldPositionStays = true)
        {
            _ = worldPositionStays;
            parent = p;
        }

        public bool IsChildOf(Transform p)
        {
            for (Transform cur = this; cur != null; cur = cur.parent)
                if (ReferenceEquals(cur, p)) return true;
            return false;
        }

        public Transform Find(string n) { _ = n; return null; }
        public Transform GetChild(int index) { _ = index; return null; }
        public int GetSiblingIndex() => 0;
        public void SetSiblingIndex(int index) { _ = index; }
        public void SetAsFirstSibling() { }
        public void SetAsLastSibling() { }
        public Vector3 TransformPoint(Vector3 pos) => pos;
        public Vector3 TransformPoint(float x, float y, float z) => new Vector3(x, y, z);
        public Vector3 InverseTransformPoint(Vector3 pos) => pos;
        public Vector3 TransformVector(Vector3 vec) => vec;
        public Vector3 InverseTransformVector(Vector3 vec) => vec;

        public IEnumerator<Transform> GetEnumerator() { yield break; }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public class RectTransform : Transform
    {
        public enum Axis { Horizontal = 0, Vertical = 1 }

        public Vector2 anchorMin { get; set; }
        public Vector2 anchorMax { get; set; }
        public Vector2 anchoredPosition { get; set; }
        public Vector2 sizeDelta { get; set; }
        public Vector2 pivot { get; set; } = new Vector2(0.5f, 0.5f);
        public Vector2 offsetMin { get; set; }
        public Vector2 offsetMax { get; set; }
        public Rect rect => new Rect(0f, 0f, sizeDelta.x, sizeDelta.y);

        public void SetSizeWithCurrentAnchors(Axis axis, float size)
        {
            sizeDelta = axis == Axis.Horizontal
                ? new Vector2(size, sizeDelta.y)
                : new Vector2(sizeDelta.x, size);
        }

        public void GetWorldCorners(Vector3[] fourCornersArray)
        {
            if (fourCornersArray == null || fourCornersArray.Length < 4) return;
            fourCornersArray[0] = Vector3.zero;
            fourCornersArray[1] = new Vector3(0f, sizeDelta.y, 0f);
            fourCornersArray[2] = new Vector3(sizeDelta.x, sizeDelta.y, 0f);
            fourCornersArray[3] = new Vector3(sizeDelta.x, 0f, 0f);
        }
    }

    public static class RectTransformUtility
    {
        public static bool RectangleContainsScreenPoint(RectTransform rect, Vector2 screenPoint, Camera cam = null)
        {
            _ = rect; _ = screenPoint; _ = cam;
            return false;
        }

        public static bool ScreenPointToLocalPointInRectangle(
            RectTransform rect, Vector2 screenPoint, Camera cam, out Vector2 localPoint)
        {
            _ = rect; _ = cam;
            localPoint = screenPoint;
            return true;
        }
    }

    public sealed class GameObject : Object
    {
        private readonly List<Component> components = new List<Component>(4);
        public Transform transform { get; private set; }
        public bool activeSelf { get; private set; } = true;
        public bool activeInHierarchy => activeSelf;
        public int layer { get; set; }

        public GameObject() : this(string.Empty) { }

        public GameObject(string name)
        {
            this.name = name ?? string.Empty;
            transform = new RectTransform { gameObject = this };
            components.Add(transform);
        }

        public GameObject(string name, params Type[] types) : this(name)
        {
            if (types == null) return;
            for (int i = 0; i < types.Length; i++)
            {
                Type t = types[i];
                if (t == null || t == typeof(Transform) || t == typeof(RectTransform)) continue;
                if (Activator.CreateInstance(t, true) is Component c)
                {
                    c.gameObject = this;
                    components.Add(c);
                }
            }
        }

        public void SetActive(bool value) => activeSelf = value;

        public T AddComponent<T>() where T : Component
        {
            var c = (T)Activator.CreateInstance(typeof(T), true);
            c.gameObject = this;
            components.Add(c);
            return c;
        }

        public T GetComponent<T>() where T : class
        {
            for (int i = 0; i < components.Count; i++)
                if (components[i] is T match) return match;
            return null;
        }

        public bool TryGetComponent<T>(out T component) where T : class
        {
            component = GetComponent<T>();
            return component != null;
        }
    }

    public class Camera : Behaviour
    {
        public Matrix4x4 projectionMatrix => Matrix4x4.identity;
        public Matrix4x4 worldToCameraMatrix => Matrix4x4.identity;
        public Rect pixelRect => new Rect(0f, 0f, 1920f, 1080f);
        public Vector3 WorldToScreenPoint(Vector3 position) => position;
    }

    public sealed class Canvas : Behaviour
    {
        public delegate void WillRenderCanvases();
        public static event WillRenderCanvases preWillRenderCanvases;

        public RenderMode renderMode { get; set; }
        public bool overrideSorting { get; set; }
        public int sortingOrder { get; set; }
        public bool pixelPerfect { get; set; }
        public float scaleFactor { get; set; } = 1f;
        public Camera worldCamera { get; set; }
        public Canvas rootCanvas => this;
        public AdditionalCanvasShaderChannels additionalShaderChannels { get; set; }

        public static void InvokePreWillRender() => preWillRenderCanvases?.Invoke();
    }

    public sealed class CanvasGroup : Behaviour
    {
        public float alpha { get; set; } = 1f;
        public bool interactable { get; set; } = true;
        public bool blocksRaycasts { get; set; } = true;
        public bool ignoreParentGroups { get; set; }
    }

    public sealed class CanvasRenderer : Component
    {
        public bool cullTransparentMesh { get; set; }
        public void SetMesh(Mesh mesh) { _ = mesh; }
        public void SetMaterial(Material material, Texture texture) { _ = material; _ = texture; }
    }

    public class Shader : Object
    {
        public bool isSupported => true;
        public static Shader Find(string name) => new Shader { name = name ?? string.Empty };
        public static int PropertyToID(string name) => name != null ? name.GetHashCode() : 0;
    }

    public class Material : Object
    {
        public Shader shader { get; set; }
        public Material(Shader shader) => this.shader = shader;
        public Material(Material source) => shader = source != null ? source.shader : null;
        public void SetTexture(int nameID, Texture value) { _ = nameID; _ = value; }
        public void SetTexture(string name, Texture value) { _ = name; _ = value; }
        public void SetFloat(int nameID, float value) { _ = nameID; _ = value; }
        public void SetFloat(string name, float value) { _ = name; _ = value; }
        public void SetColor(int nameID, Color value) { _ = nameID; _ = value; }
        public void SetColor(string name, Color value) { _ = name; _ = value; }
    }

    public class Texture : Object
    {
        public int width { get; protected set; }
        public int height { get; protected set; }
        public FilterMode filterMode { get; set; }
        public TextureWrapMode wrapMode { get; set; }
    }

    public class Texture2D : Texture
    {
        public static Texture2D whiteTexture { get; } = new Texture2D(4, 4);

        public Texture2D(int width, int height) : this(width, height, TextureFormat.RGBA32, false) { }

        public Texture2D(int width, int height, TextureFormat textureFormat, bool mipChain, bool linear = false)
        {
            _ = textureFormat; _ = mipChain; _ = linear;
            this.width = width;
            this.height = height;
        }

        public void SetPixel(int x, int y, Color color) { _ = x; _ = y; _ = color; }
        public NativeArray<T> GetRawTextureData<T>() where T : unmanaged =>
            new NativeArray<T>(new T[Math.Max(1, width * height)]);
        public void Compress(bool highQuality) { _ = highQuality; }
        public void Apply(bool updateMipmaps = true, bool makeNoLongerReadable = false)
        {
            _ = updateMipmaps; _ = makeNoLongerReadable;
        }
    }

    public static class ImageConversion
    {
        public static bool LoadImage(Texture2D tex, byte[] data, bool markNonReadable = false)
        {
            _ = tex; _ = markNonReadable;
            return data != null && data.Length > 0;
        }
    }

    public sealed class Sprite : Object
    {
        public Texture2D texture { get; private set; }
        public Rect rect { get; private set; }
        public Vector4 border { get; private set; }

        public static Sprite Create(
            Texture2D texture,
            Rect rect,
            Vector2 pivot,
            float pixelsPerUnit = 100f,
            uint extrude = 0,
            SpriteMeshType meshType = SpriteMeshType.Tight,
            Vector4 border = default)
        {
            _ = pivot; _ = pixelsPerUnit; _ = extrude; _ = meshType;
            return new Sprite { texture = texture, rect = rect, border = border };
        }
    }

    public sealed class Mesh : Object
    {
        public void MarkDynamic() { }
        public void Clear() { }
        public void SetVertices(Vector3[] inVertices, int start, int length) { _ = inVertices; _ = start; _ = length; }
        public void SetColors(Color32[] inColors, int start, int length) { _ = inColors; _ = start; _ = length; }
        public void SetUVs(int channel, Vector2[] uvs, int start, int length) { _ = channel; _ = uvs; _ = start; _ = length; }
        public void SetTriangles(int[] triangles, int trianglesStart, int trianglesLength, int submesh)
        {
            _ = triangles; _ = trianglesStart; _ = trianglesLength; _ = submesh;
        }
    }

    public sealed class AssetBundle : Object
    {
        public static IEnumerable<AssetBundle> GetAllLoadedAssetBundles() => Array.Empty<AssetBundle>();
        public T LoadAsset<T>(string name) where T : Object { _ = name; return null; }
        public T[] LoadAllAssets<T>() where T : Object => Array.Empty<T>();
        public void Unload(bool unloadAllLoadedObjects) { _ = unloadAllLoadedObjects; }
    }

    public sealed class AudioClip : Object
    {
        public static AudioClip Create(string name, int lengthSamples, int channels, int frequency, bool stream)
        {
            _ = lengthSamples; _ = channels; _ = frequency; _ = stream;
            return new AudioClip { name = name ?? string.Empty };
        }

        public bool SetData(float[] data, int offsetSamples) { _ = data; _ = offsetSamples; return true; }
    }

    public enum AudioRolloffMode
    {
        Logarithmic = 0,
        Linear = 1,
        Custom = 2,
    }

    public sealed class AudioSource : Behaviour
    {
        public bool playOnAwake { get; set; }
        public bool loop { get; set; }
        public float spatialBlend { get; set; }
        public float dopplerLevel { get; set; } = 1f;
        public float reverbZoneMix { get; set; } = 1f;
        public AudioRolloffMode rolloffMode { get; set; }
        public float minDistance { get; set; } = 1f;
        public float maxDistance { get; set; } = 500f;
        public float volume { get; set; } = 1f;
        public int priority { get; set; } = 128;
        public void PlayOneShot(AudioClip clip, float volumeScale = 1f) { _ = clip; _ = volumeScale; }
    }
}

namespace UnityEngine.Events
{
    public class UnityEvent
    {
        public void AddListener(Action call) { _ = call; }
        public void RemoveAllListeners() { }
        public void Invoke() { }
    }

    public class UnityEvent<T0>
    {
        public void AddListener(Action<T0> call) { _ = call; }
        public void RemoveAllListeners() { }
        public void Invoke(T0 arg0) { _ = arg0; }
    }
}

namespace UnityEngine.EventSystems
{
    public abstract class UIBehaviour : MonoBehaviour
    {
        protected virtual void Awake() { }
        protected virtual void OnEnable() { }
        protected virtual void Start() { }
        protected virtual void OnDisable() { }
        protected virtual void OnDestroy() { }
        protected virtual void OnRectTransformDimensionsChange() { }
        public virtual bool IsActive() => isActiveAndEnabled;
    }

    public sealed class EventSystem : UIBehaviour
    {
        public static EventSystem current { get; set; }
        public GameObject currentSelectedGameObject { get; private set; }
        public void SetSelectedGameObject(GameObject selected) => currentSelectedGameObject = selected;
    }

    public class PointerEventData
    {
        public enum InputButton { Left = 0, Right = 1, Middle = 2 }

        public PointerEventData(EventSystem eventSystem) { _ = eventSystem; }
        public InputButton button { get; set; }
        public Vector2 position { get; set; }
        public Vector2 delta { get; set; }
        public Vector2 scrollDelta { get; set; }
        public bool dragging { get; set; }
        public bool eligibleForClick { get; set; }
        public GameObject pointerPress { get; set; }
        public Camera pressEventCamera { get; set; }
        public Camera enterEventCamera { get; set; }
    }

    public interface IEventSystemHandler { }
    public interface IPointerEnterHandler : IEventSystemHandler { void OnPointerEnter(PointerEventData eventData); }
    public interface IPointerExitHandler : IEventSystemHandler { void OnPointerExit(PointerEventData eventData); }
    public interface IPointerDownHandler : IEventSystemHandler { void OnPointerDown(PointerEventData eventData); }
    public interface IPointerUpHandler : IEventSystemHandler { void OnPointerUp(PointerEventData eventData); }
    public interface IPointerClickHandler : IEventSystemHandler { void OnPointerClick(PointerEventData eventData); }
    public interface IBeginDragHandler : IEventSystemHandler { void OnBeginDrag(PointerEventData eventData); }
    public interface IDragHandler : IEventSystemHandler { void OnDrag(PointerEventData eventData); }
    public interface IEndDragHandler : IEventSystemHandler { void OnEndDrag(PointerEventData eventData); }
    public interface IScrollHandler : IEventSystemHandler { void OnScroll(PointerEventData eventData); }
}

namespace UnityEngine.UI
{
    using UnityEngine.Events;
    using UnityEngine.EventSystems;

    public interface IClippable
    {
        void RecalculateClipping();
    }

    public struct Navigation
    {
        public enum Mode { None = 0, Horizontal = 1, Vertical = 2, Automatic = 3, Explicit = 4 }
        public Mode mode { get; set; }
    }

    public sealed class VertexHelper
    {
        private readonly List<UIVertex> vertices = new List<UIVertex>(16);
        public int currentVertCount => vertices.Count;
        public void Clear() => vertices.Clear();
        public void AddVert(Vector3 position, Color32 color, Vector4 uv0) =>
            vertices.Add(new UIVertex { position = position, color = color, uv0 = uv0 });
        public void AddVert(UIVertex v) => vertices.Add(v);
        public void PopulateUIVertex(ref UIVertex vertex, int i)
        {
            vertex = i >= 0 && i < vertices.Count ? vertices[i] : default;
        }
        public void SetUIVertex(UIVertex vertex, int i)
        {
            if (i >= 0 && i < vertices.Count) vertices[i] = vertex;
        }
        public void AddTriangle(int idx0, int idx1, int idx2) { _ = idx0; _ = idx1; _ = idx2; }
    }

    public abstract class Graphic : UIBehaviour
    {
        public virtual Color color { get; set; } = Color.white;
        public virtual bool raycastTarget { get; set; } = true;
        public Material material { get; set; }
        public RectTransform rectTransform => transform as RectTransform;
        public Canvas canvas => GetComponentInParent<Canvas>();
        public CanvasRenderer canvasRenderer => GetComponent<CanvasRenderer>();

        public Rect GetPixelAdjustedRect() => rectTransform != null ? rectTransform.rect : default;
        public virtual void SetAllDirty() { }
        public virtual void SetLayoutDirty() { }
        public virtual void SetVerticesDirty() { }
        public virtual void SetMaterialDirty() { }
        protected virtual void UpdateGeometry() { }
        protected virtual void OnPopulateMesh(VertexHelper vh) { vh?.Clear(); }
    }

    public abstract class MaskableGraphic : Graphic, IClippable
    {
        public bool maskable { get; set; } = true;
        public bool isMaskingGraphic { get; set; }
        public virtual void RecalculateClipping() { }
    }

    public class Image : MaskableGraphic
    {
        public enum Type { Simple = 0, Sliced = 1, Tiled = 2, Filled = 3 }
        public Sprite sprite { get; set; }
        public Type type { get; set; }
        public float pixelsPerUnitMultiplier { get; set; } = 1f;
        public bool preserveAspect { get; set; }
    }

    public class RawImage : MaskableGraphic
    {
        public Texture texture { get; set; }
        public Rect uvRect { get; set; } = new Rect(0f, 0f, 1f, 1f);
    }

    public class Selectable : UIBehaviour
    {
        public bool interactable { get; set; } = true;
        public Graphic targetGraphic { get; set; }
        public Navigation navigation { get; set; }
    }

    public class Button : Selectable
    {
        public UnityEvent onClick { get; } = new UnityEvent();
    }

    public class RectMask2D : UIBehaviour
    {
        public Vector4 padding { get; set; }
        public Vector2Int softness { get; set; }
        public void AddClippable(IClippable clippable) { _ = clippable; }
        public void RemoveClippable(IClippable clippable) { _ = clippable; }
    }

    public struct Vector2Int
    {
        public int x;
        public int y;
        public Vector2Int(int x, int y) { this.x = x; this.y = y; }
    }

    public class LayoutElement : UIBehaviour
    {
        public bool ignoreLayout { get; set; }
        public float minWidth { get; set; } = -1f;
        public float minHeight { get; set; } = -1f;
        public float preferredWidth { get; set; } = -1f;
        public float preferredHeight { get; set; } = -1f;
        public float flexibleWidth { get; set; } = -1f;
        public float flexibleHeight { get; set; } = -1f;
    }

    public class Scrollbar : Selectable
    {
        public enum Direction { LeftToRight = 0, RightToLeft = 1, BottomToTop = 2, TopToBottom = 3 }
        public Direction direction { get; set; }
        public RectTransform handleRect { get; set; }
        public float value { get; set; }
        public float size { get; set; } = 0.2f;
    }

    public class ScrollRect : UIBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler, IScrollHandler
    {
        public enum MovementType { Unrestricted = 0, Elastic = 1, Clamped = 2 }
        public enum ScrollbarVisibility { Permanent = 0, AutoHide = 1, AutoHideAndExpandViewport = 2 }
        public RectTransform content { get; set; }
        public RectTransform viewport { get; set; }
        public bool horizontal { get; set; } = true;
        public bool vertical { get; set; } = true;
        public MovementType movementType { get; set; } = MovementType.Elastic;
        public float elasticity { get; set; } = 0.1f;
        public bool inertia { get; set; } = true;
        public float decelerationRate { get; set; } = 0.135f;
        public float scrollSensitivity { get; set; } = 1f;
        public Scrollbar horizontalScrollbar { get; set; }
        public Scrollbar verticalScrollbar { get; set; }
        public ScrollbarVisibility horizontalScrollbarVisibility { get; set; }
        public ScrollbarVisibility verticalScrollbarVisibility { get; set; }
        public Vector2 velocity { get; set; }
        public Vector2 normalizedPosition { get; set; }
        public float verticalNormalizedPosition { get; set; } = 1f;
        public float horizontalNormalizedPosition { get; set; }
        public UnityEvent<Vector2> onValueChanged { get; } = new UnityEvent<Vector2>();

        public virtual void StopMovement() => velocity = Vector2.zero;
        public virtual void OnScroll(PointerEventData data) { _ = data; }
        public virtual void OnBeginDrag(PointerEventData eventData) { _ = eventData; }
        public virtual void OnDrag(PointerEventData eventData) { _ = eventData; }
        public virtual void OnEndDrag(PointerEventData eventData) { _ = eventData; }
        protected virtual void LateUpdate() { }
        protected void UpdateBounds() { }
        protected virtual void SetContentAnchoredPosition(Vector2 position)
        {
            if (content != null) content.anchoredPosition = position;
        }
    }

    public class CanvasScaler : UIBehaviour
    {
        public enum ScaleMode { ConstantPixelSize = 0, ScaleWithScreenSize = 1, ConstantPhysicalSize = 2 }
        public enum ScreenMatchMode { MatchWidthOrHeight = 0, Expand = 1, Shrink = 2 }
        public ScaleMode uiScaleMode { get; set; }
        public Vector2 referenceResolution { get; set; } = new Vector2(800f, 600f);
        public ScreenMatchMode screenMatchMode { get; set; }
        public float matchWidthOrHeight { get; set; }
        public float scaleFactor { get; set; } = 1f;
    }

    public class GraphicRaycaster : UIBehaviour
    {
    }

    public interface IMeshModifier
    {
        void ModifyMesh(VertexHelper verts);
    }

    public abstract class BaseMeshEffect : UIBehaviour, IMeshModifier
    {
        public Graphic graphic => GetComponent<Graphic>();
        public abstract void ModifyMesh(VertexHelper vh);
    }
}

namespace TMPro
{
    using UnityEngine;
    using UnityEngine.Events;
    using UnityEngine.TextCore;
    using UnityEngine.UI;

    [Flags]
    public enum FontStyles
    {
        Normal = 0,
        Bold = 1,
        Italic = 2,
        Underline = 4,
        LowerCase = 8,
        UpperCase = 16,
        SmallCaps = 32,
    }

    public enum TextAlignmentOptions
    {
        CaplineLeft = 8193,
        Capline = 8194,
        CaplineRight = 8196,
        TopLeft = 257,
        Top = 258,
        TopRight = 260,
        Left = 513,
        Center = 514,
        Right = 516,
        BottomLeft = 1025,
        Bottom = 1026,
        BottomRight = 1028,
        BaselineLeft = 2049,
        Baseline = 2050,
        BaselineRight = 2052,
        MidlineLeft = 4097,
        Midline = 4098,
        MidlineRight = 4100,
    }

    public enum TextWrappingModes
    {
        NoWrap = 0,
        Normal = 1,
        PreserveWhitespace = 2,
        PreserveWhitespaceNoWrap = 3,
    }

    public enum TextOverflowModes
    {
        Overflow = 0,
        Ellipsis = 1,
        Masking = 2,
        Truncate = 3,
    }

    public static class ShaderUtilities
    {
        public static readonly int ID_MainTex = 1;
        public static readonly int ID_TextureWidth = 2;
        public static readonly int ID_TextureHeight = 3;
        public static readonly int ID_GradientScale = 4;
        public static readonly int ID_WeightNormal = 5;
        public static readonly int ID_WeightBold = 6;
    }

    public static class TMP_Settings
    {
        public static TMP_FontAsset defaultFontAsset { get; set; }
        public static List<TMP_FontAsset> fallbackFontAssets { get; set; } = new List<TMP_FontAsset>();
    }

    public sealed class TMP_FontAsset : UnityEngine.Object
    {
        public Material material { get; set; }
        public Texture2D[] atlasTextures { get; set; }
        public int atlasWidth { get; set; }
        public int atlasHeight { get; set; }
        public int atlasPadding { get; set; }
        public float normalStyle { get; set; }
        public float boldStyle { get; set; }
        public List<TMP_FontAsset> fallbackFontAssetTable { get; set; }

        public static TMP_FontAsset CreateFontAsset(string familyName, string styleName)
        {
            _ = familyName; _ = styleName;
            return null;
        }

        public bool TryAddCharacters(string characters) { _ = characters; return false; }
    }

    public abstract class TMP_Text : MaskableGraphic
    {
        public virtual string text { get; set; } = string.Empty;
        public TMP_FontAsset font { get; set; }
        public Material fontSharedMaterial { get; set; }
        public float fontSize { get; set; } = 14f;
        public float fontSizeMin { get; set; } = 10f;
        public float fontSizeMax { get; set; } = 32f;
        public bool enableAutoSizing { get; set; }
        public FontStyles fontStyle { get; set; }
        public TextAlignmentOptions alignment { get; set; } = TextAlignmentOptions.TopLeft;
        public TextWrappingModes textWrappingMode { get; set; } = TextWrappingModes.Normal;
        public TextOverflowModes overflowMode { get; set; } = TextOverflowModes.Overflow;
        public float characterSpacing { get; set; }
        public float lineSpacing { get; set; }
        public bool richText { get; set; } = true;
        public bool isTextObjectScaleStatic { get; set; }
        public Vector4 margin { get; set; }
        public float preferredWidth => (text != null ? text.Length : 0) * fontSize * 0.55f;
        public float preferredHeight => fontSize * 1.2f;
        public List<OTL_FeatureTag> fontFeatures { get; } = new List<OTL_FeatureTag>();

        public void SetCharArray(char[] sourceText, int start, int length)
        {
            text = sourceText != null && length > 0 ? new string(sourceText, start, length) : string.Empty;
        }

        public Vector2 GetPreferredValues() => new Vector2(preferredWidth, preferredHeight);
        public Vector2 GetPreferredValues(float width, float height) { _ = width; _ = height; return GetPreferredValues(); }
        public Vector2 GetPreferredValues(string str, float width, float height)
        {
            _ = width; _ = height;
            return new Vector2((str != null ? str.Length : 0) * fontSize * 0.6f, fontSize * 1.2f);
        }
    }

    public class TextMeshProUGUI : TMP_Text
    {
    }

    public class TMP_InputField : Selectable
    {
        public enum ContentType { Standard = 0 }
        public enum LineType { SingleLine = 0, MultiLineSubmit = 1, MultiLineNewline = 2 }

        public RectTransform textViewport { get; set; }
        public TMP_Text textComponent { get; set; }
        public Graphic placeholder { get; set; }
        public string text { get; set; } = string.Empty;
        public int characterLimit { get; set; }
        public ContentType contentType { get; set; }
        public LineType lineType { get; set; }
        public Color selectionColor { get; set; }
        public Color caretColor { get; set; }
        public bool customCaretColor { get; set; }
        public int caretWidth { get; set; } = 1;
        public float caretBlinkRate { get; set; } = 0.85f;
        public bool isFocused { get; private set; }
        public UnityEvent<string> onValueChanged { get; } = new UnityEvent<string>();
        public UnityEvent<string> onEndEdit { get; } = new UnityEvent<string>();
        public UnityEvent<string> onSubmit { get; } = new UnityEvent<string>();
        public UnityEvent<string> onSelect { get; } = new UnityEvent<string>();
        public UnityEvent<string> onDeselect { get; } = new UnityEvent<string>();

        public void SetTextWithoutNotify(string input) => text = input ?? string.Empty;
        public void ActivateInputField() => isFocused = true;
        public void DeactivateInputField(bool clearSelection = false) { _ = clearSelection; isFocused = false; }
    }
}
