using System;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Features.Cockpit.Domain;

internal enum StoreClass : byte { Gun, Aam, Agm, Bomb, Pod, Rail, Kit }

internal struct WeaponFlags
{
    public bool Gun, Energy, Bomb, Missile, Jammer, Cargo, Launcher;

    public float AntiAir, AntiSurface;
}

internal struct StoreStation
{
    public StoreClass Class;

    public string Name;

    public int Ammo, Max;

    public int Slot;
    public bool Reloading;

    public float ReloadElapsed;

    public float ReloadLeftS;

    public float FiredAgeS;

    public int Icon;
}

internal struct StoresScope
{
    public const int MaxStations = 12;

    public StoreStation[] Stations;
    public int StationCount;

    public int Selected;

    public bool Safe;

    public bool Link, TurretAuto;

    public int Targets;
    public bool Salvo, InRange;

    public CmStation[] Cm;
    public int CmCount;

    public byte Call;

    public bool HasCap;
    public float CapKj, CapMaxKj;

    public float CapRate;
}

internal enum StoreState : byte { Armed, Safe, Firing, Launch, Release, Reload, Empty }

internal static class StoresMath
{
    public const float LowShare = 0.2f;

    public const float FireWordS = 0.9f;

    public const float CapLowShare = 0.2f;

    public static StoreClass ClassOf(in WeaponFlags f)
    {
        if (f.Gun) return StoreClass.Gun;
        if (f.Energy) return StoreClass.Rail;
        if (f.Bomb) return StoreClass.Bomb;
        if (f.Jammer || f.Cargo) return StoreClass.Kit;
        if (f.Launcher) return StoreClass.Pod;
        if (f.Missile) return f.AntiSurface > f.AntiAir ? StoreClass.Agm : StoreClass.Aam;
        return StoreClass.Kit;
    }

    public static string ClassWord(StoreClass c)
    {
        switch (c)
        {
            case StoreClass.Gun: return "GUN";
            case StoreClass.Aam: return "AAM";
            case StoreClass.Agm: return "AGM";
            case StoreClass.Bomb: return "BOMB";
            case StoreClass.Pod: return "POD";
            case StoreClass.Rail: return "RAIL";
            default: return "KIT";
        }
    }

    public static void Pool(in StoresScope d, int index, out int total, out int max)
    {
        total = max = 0;
        if (d.Stations == null || index < 0 || index >= d.StationCount) return;
        string name = d.Stations[index].Name;
        for (int i = 0; i < d.StationCount; i++)
        {
            if (!ReferenceEquals(d.Stations[i].Name, name) && d.Stations[i].Name != name) continue;
            total += Math.Max(0, d.Stations[i].Ammo);
            max += Math.Max(0, d.Stations[i].Max);
        }
    }

    /// <summary>Lasers and jammers count no rounds, so they have no full load and are never empty.</summary>
    public static bool Empty(int total, int max) => max > 0 && total <= 0;

    /// <summary>The next station that still has something, counted from one in this direction. The next one of all when none has.</summary>
    public static int Next(ReadOnlySpan<bool> spent, int from, int step)
    {
        int n = spent.Length;
        for (int i = 1; i <= n; i++)
        {
            int at = ((from + i * step) % n + n) % n;
            if (!spent[at]) return at;
        }
        return ((from + step) % n + n) % n;
    }

    public static bool Low(int total, int max) => total > 0 && max > 0 && total <= max * LowShare + 1e-4f;

    public static float Fraction(int total, int max) => max > 0 ? Math.Min(1f, Math.Max(0f, (float)total / max)) : 0f;

    public static StoreState StateOf(in StoresScope d)
    {
        if (d.Selected < 0 || d.Selected >= d.StationCount) return StoreState.Armed;
        StoreStation s = d.Stations[d.Selected];
        if (s.Reloading) return StoreState.Reload;
        Pool(d, d.Selected, out int total, out int max);
        if (s.FiredAgeS < FireWordS) return s.Class == StoreClass.Gun ? StoreState.Firing : s.Class == StoreClass.Bomb ? StoreState.Release : StoreState.Launch;
        if (Empty(total, max)) return StoreState.Empty;
        return d.Safe ? StoreState.Safe : StoreState.Armed;
    }

    public static bool Called(in CmStation s, byte call) => !s.Chargeable && (s.Mask & call) != 0;

    public static int Cued(int ammo, int targets, bool salvo) => ammo <= 0 || targets <= 0 ? 0 : salvo ? Math.Min(ammo, targets) : 1;

    public static bool ShowTargets(StoreClass c) => c == StoreClass.Aam || c == StoreClass.Agm || c == StoreClass.Bomb;

    public static bool ShowPips(StoreClass c, int max) => ShowTargets(c) && max > 1 && max <= 8;

    public static bool HasHero(in StoresScope d) => d.Stations != null && d.Selected >= 0 && d.Selected < d.StationCount;

    public static bool HasPwr(in StoresScope d) => d.HasCap;

    public static bool HasExp(in StoresScope d) => d.CmCount > 0;

    public static ScopeTone RoundsTone(bool reloading, bool empty, bool low) => reloading ? ScopeTone.Ink : empty || low ? ScopeTone.Amber : ScopeTone.Hi;

    public static ScopeTone ArtTone(StoreState s, bool low) => low || s == StoreState.Reload || s == StoreState.Empty ? ScopeTone.Amber : s == StoreState.Safe ? ScopeTone.Dim : ScopeTone.Hi;

    public static bool Magazine(StoreClass c, int max) => (c == StoreClass.Gun || c == StoreClass.Pod) && max > 1;

    public const float SpentArtAlpha = 0.4f;

    public const float SpentMarkAlpha = 0.8f;

    public const float ShotMinShare = 0.04f, ShotMinKj = 5f, ShotMinRate = 100f;

    public const float ShotWordS = 1.1f;

    public static bool Shot(float before, float now, float seconds, float maxKj, out float drop)
    {
        drop = before - now;
        return drop >= Math.Max(ShotMinKj, maxKj * ShotMinShare) && drop >= ShotMinRate * Math.Max(seconds, 0.02f);
    }

    public static ScopeTone CountTone(CmLevel l, bool selected) => l == CmLevel.Empty ? ScopeTone.Red : l == CmLevel.Low ? ScopeTone.Amber : selected ? ScopeTone.Hi : ScopeTone.Ink;

    public static bool CapLow(float kj, float max) => max > 0f && kj / max <= CapLowShare;
}

internal readonly struct ArtBounds
{
    public readonly float X0, Y0, X1, Y1;

    public ArtBounds(float x0, float y0, float x1, float y1) { X0 = x0; Y0 = y0; X1 = x1; Y1 = y1; }

    public static ArtBounds Whole => new ArtBounds(0f, 0f, 1f, 1f);
}

internal readonly struct ArtPlace
{
    public readonly float X, Y, W, H;
    public readonly float U0, V0, U1, V1;

    public ArtPlace(float x, float y, float w, float h, float u0, float v0, float u1, float v1) { X = x; Y = y; W = w; H = h; U0 = u0; V0 = v0; U1 = u1; V1 = v1; }

    public ArtPlace Slice(float from, float to)
    {
        from = from < 0f ? 0f : from > 1f ? 1f : from;
        to = to < from ? from : to > 1f ? 1f : to;
        return new ArtPlace(X + W * from, Y, W * (to - from), H, U0 + (U1 - U0) * from, V0, U0 + (U1 - U0) * to, V1);
    }
}

internal static class StoreArt
{
    public static ArtPlace Fit(in ArtBounds ink, float spriteW, float spriteH, float x, float y, float w, float h)
    {
        float iw = (ink.X1 - ink.X0) * spriteW, ih = (ink.Y1 - ink.Y0) * spriteH;
        if (!(iw > 0f && ih > 0f && w > 0f && h > 0f)) return default;
        float k = Math.Min(w / iw, h / ih), dw = iw * k, dh = ih * k;
        return new ArtPlace(x + (w - dw) / 2f, y + (h - dh) / 2f, dw, dh, ink.X0, ink.Y0, ink.X1, ink.Y1);
    }
}

internal static class StoreMask
{
    public const float InkShare = 0.1f;

    public const int MaxSide = 1024;

    public static byte Alpha(byte r, byte g, byte b, byte a) => (byte)((Math.Max(r, Math.Max(g, b)) * a + 127) / 255);

    public const int Floor = 12;

    public static byte Clean(byte a) => a <= Floor ? (byte)0 : (byte)((a - Floor) * 255 / (255 - Floor));

    public static bool Convert(Span<byte> rgba, int width, int height, out ArtBounds ink)
    {
        int limit = (int)(InkShare * 255f), x0 = width, y0 = height, x1 = -1, y1 = -1;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int i = (y * width + x) * 4;
                byte a = Clean(Alpha(rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]));
                rgba[i] = rgba[i + 1] = rgba[i + 2] = 255;
                rgba[i + 3] = a;
                if (a <= limit) continue;
                if (x < x0) x0 = x;
                if (x > x1) x1 = x;
                if (y < y0) y0 = y;
                if (y > y1) y1 = y;
            }
        if (x1 < 0) { ink = ArtBounds.Whole; return false; }
        ink = new ArtBounds(x0 / (float)width, 1f - (y1 + 1f) / height, (x1 + 1f) / width, 1f - y0 / (float)height);
        return true;
    }
}

internal sealed class StoreMaskCache<T> where T : class
{
    public const int Capacity = 32;

    private readonly int[] keys = new int[Capacity];
    private readonly T[] values = new T[Capacity];
    private readonly long[] used = new long[Capacity];
    private long clock;

    public int Count { get; private set; }

    public bool TryGet(int key, out T value)
    {
        for (int i = 0; i < Count; i++)
            if (keys[i] == key) { used[i] = ++clock; value = values[i]; return true; }
        value = null;
        return false;
    }

    public T Add(int key, T value)
    {
        int at = -1;
        for (int i = 0; i < Count && at < 0; i++) if (keys[i] == key) at = i;
        if (at < 0 && Count < Capacity) at = Count++;
        else if (at < 0)
        {
            at = 0;
            for (int i = 1; i < Count; i++) if (used[i] < used[at]) at = i;
        }
        T pushed = values[at];
        keys[at] = key;
        values[at] = value;
        used[at] = ++clock;
        return pushed;
    }

    public void Clear(Action<T> release)
    {
        for (int i = 0; i < Count; i++)
        {
            release?.Invoke(values[i]);
            values[i] = null;
        }
        Count = 0;
    }
}
