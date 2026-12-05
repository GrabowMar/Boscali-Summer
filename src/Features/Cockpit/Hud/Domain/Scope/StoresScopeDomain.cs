using System;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Hud.Domain;

namespace BoscaliSummer.Features.Cockpit.Hud.Domain.Scope;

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

internal enum CmCellState : byte { Ready, Selected, Firing, Low, Empty, Dispense }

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

    public static bool Empty(int total) => total <= 0;

    public static bool Low(int total, int max) => total > 0 && max > 0 && total <= max * LowShare + 1e-4f;

    public static float Fraction(int total, int max) => max > 0 ? Math.Min(1f, Math.Max(0f, (float)total / max)) : 0f;

    public static StoreState StateOf(in StoresScope d)
    {
        if (d.Selected < 0 || d.Selected >= d.StationCount) return StoreState.Armed;
        StoreStation s = d.Stations[d.Selected];
        if (s.Reloading) return StoreState.Reload;
        Pool(d, d.Selected, out int total, out _);
        if (s.FiredAgeS < FireWordS) return s.Class == StoreClass.Gun ? StoreState.Firing : s.Class == StoreClass.Bomb ? StoreState.Release : StoreState.Launch;
        if (total <= 0) return StoreState.Empty;
        return d.Safe ? StoreState.Safe : StoreState.Armed;
    }

    public static string Word(StoreState s)
    {
        switch (s)
        {
            case StoreState.Safe: return "SAFE";
            case StoreState.Firing: return "FIRING";
            case StoreState.Launch: return "LAUNCH";
            case StoreState.Release: return "RELEASE";
            case StoreState.Reload: return "RELOAD";
            case StoreState.Empty: return "EMPTY";
            default: return "ARMED";
        }
    }

    public static bool Called(in CmStation s, byte call) => !s.Chargeable && (s.Mask & call) != 0;

    public static int Cued(int ammo, int targets, bool salvo) => ammo <= 0 || targets <= 0 ? 0 : salvo ? Math.Min(ammo, targets) : 1;

    public static bool ShowTargets(StoreClass c) => c == StoreClass.Aam || c == StoreClass.Agm || c == StoreClass.Bomb;

    public static bool ShowPips(StoreClass c, int max) => ShowTargets(c) && max > 1 && max <= StoresLayout.PipMax;

    public static bool HasHero(in StoresScope d) => d.Stations != null && d.Selected >= 0 && d.Selected < d.StationCount;

    public static bool HasPwr(in StoresScope d) => d.HasCap;

    public static bool HasExp(in StoresScope d) => d.CmCount > 0;

    public static ScopeTone RoundsTone(bool reloading, bool empty, bool low) => reloading ? ScopeTone.Ink : empty || low ? ScopeTone.Amber : ScopeTone.Hi;

    public static ScopeTone ArtTone(StoreState s, bool low) => low || s == StoreState.Reload || s == StoreState.Empty ? ScopeTone.Amber : s == StoreState.Safe ? ScopeTone.Dim : ScopeTone.Hi;

    public static ScopeTone ClassTone(StoreClass c) => c == StoreClass.Gun ? ScopeTone.Dim : ScopeTone.Ink;

    public static bool Magazine(StoreClass c, int max) => (c == StoreClass.Gun || c == StoreClass.Pod) && max > 1;

    public const float SpentArtAlpha = 0.4f;

    public const float SpentMarkAlpha = 0.8f;

    public static RailMark RailMarkOf(in StoreStation q, bool selected)
    {
        bool spent = q.Ammo <= 0 && !q.Reloading;
        return new RailMark(q.Reloading ? ScopeTone.Amber : selected ? ScopeTone.Hi : ScopeTone.Ink, spent ? SpentMarkAlpha : 1f, spent, selected || q.Reloading, selected);
    }

    public const float CellW = 7f, CellH = 10f, CellPitch = 9f;

    public static int Cells(float width) => Math.Max(1, (int)Math.Floor((width + CellPitch - CellW) / CellPitch));

    public const float ShotMinShare = 0.04f, ShotMinKj = 5f, ShotMinRate = 100f;

    public const float ShotWordS = 1.1f;

    public static bool Shot(float before, float now, float seconds, float maxKj, out float drop)
    {
        drop = before - now;
        return drop >= Math.Max(ShotMinKj, maxKj * ShotMinShare) && drop >= ShotMinRate * Math.Max(seconds, 0.02f);
    }

    public static string StateWord(CmCellState s) =>
        s == CmCellState.Dispense ? "DISPENSE" : s == CmCellState.Firing ? "FIRING" : s == CmCellState.Low ? "LOW" : s == CmCellState.Selected ? "SEL" : null;

    public static ScopeTone CountTone(CmLevel l, bool selected) => l == CmLevel.Empty ? ScopeTone.Red : l == CmLevel.Low ? ScopeTone.Amber : selected ? ScopeTone.Hi : ScopeTone.Ink;

    public static float BarShare(in CmStation c) =>
        c.Chargeable ? Math.Max(0f, Math.Min(1f, c.Charge)) : c.Max > 0 ? Math.Max(0f, Math.Min(1f, c.Ammo / (float)c.Max)) : c.Ammo > 0 ? 1f : 0f;

    public static bool CapLow(float kj, float max) => max > 0f && kj / max <= CapLowShare;
}

internal readonly struct RailMark
{
    public readonly ScopeTone Tone;
    public readonly float Alpha;
    public readonly bool Dashed, Bold, Bracketed;

    public RailMark(ScopeTone tone, float alpha, bool dashed, bool bold, bool bracketed) { Tone = tone; Alpha = alpha; Dashed = dashed; Bold = bold; Bracketed = bracketed; }
}

internal static partial class StoresLayout
{
    private const float Advance = 0.65f;

    public const float NumeralX = 1f, NumeralGap = 8f, MaxSize = 12f, MaxGap = 5f, MaxDy = 4f;

    public const float ArmWordX = 200f;
    public const float NameSize = HudType.Label, WordSize = 12f, WordGap = 10f, TagGap = 10f;
    public const float ArtY = 23f, ArtH = 49f, GlyphMaxW = 220f, GlyphHalf = 8f;

    public static float NumeralSize(int digits, int maxDigits)
    {
        float slash = maxDigits > 0 ? MaxGap + (1 + maxDigits) * Advance * HudType.Label * HudType.BoardBoost : 0f, room = ArmWordX - NumeralX - NumeralGap - slash;
        return Math.Max(1, digits) * Advance * HudType.Emphasis * HudType.BoardBoost <= room ? HudType.Emphasis : HudType.Value;
    }

    public const float RailX = 1f, RailGlyphHalf = 3.2f, RailGlyphLen = 14f, RailGunExtra = 1f;

    public const int RailStations = 8;

    public static float RailPitch(int stations, float width) => (float)Math.Floor(width / Math.Max(RailStations, stations));

    public static float RailGlyph(float pitch, bool twoDigitTags)
    {
        float room = (float)Math.Floor(pitch - 9f - (twoDigitTags ? 2f : 1f) * Advance * WordSize);
        return room >= 6f ? Math.Min(RailGlyphLen, room) : 0f;
    }

    public static float RailTagX(float glyph) => glyph > 0f ? 2f + glyph + 4f : 2f;

    public const float SelRuleW = 2f;

    public const int PipMax = 8;
    public const float PipPitch = 11f, PipSize = 6f, SpentPip = 4f, TgtW = 56f, PipGap = 8f, ArtGap = 10f;
}

internal static partial class StoresLayout
{
    public const float TileIconY = 37f, TileGlyphScale = 1.9f, TileGlyphTight = 1.6f, TileNumY = 63f;

    public const float TileCallPad = 1f, TileCallTop = 20f, TileCallH = 72f, TileSelInset = 6f;
}

internal static partial class StoresLayout
{
    public const float UnitGap = 4f, JamMarkDy = 8f, SpentCellAlpha = 0.6f;
    public const float CapGlyphX = 8f, CapNumX = 22f, CapBarX = 92f, CapBarH = 8f, CapCellGap = 2f;
    public const int CapCells = 12;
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

internal static partial class StoreArtBounds
{
    public static bool TryGet(string sprite, out ArtBounds bounds)
    {
        switch (sprite)
        {
            case "UGV1_SAM_cargoIcon": bounds = new ArtBounds(0.2832f, 0.2148f, 0.7070f, 0.7422f); return true;
            case "UGV1_grenade_cargoIcon": bounds = new ArtBounds(0.2832f, 0.2578f, 0.7070f, 0.7422f); return true;
            case "UGVDozer1_cargoIcon": bounds = new ArtBounds(0.2012f, 0.2305f, 0.8359f, 0.7188f); return true;
            case "icon_bomb_cluster1": bounds = new ArtBounds(0.2109f, 0.3516f, 0.8262f, 0.6484f); return true;
            case "weaponIcon_20mm_rotary_turret": bounds = new ArtBounds(0.1309f, 0.2227f, 0.9121f, 0.7422f); return true;
            case "weaponIcon_27mm": bounds = new ArtBounds(0.0117f, 0.4062f, 0.9863f, 0.6250f); return true;
            case "weaponIcon_30mm_rotary": bounds = new ArtBounds(0.0430f, 0.4141f, 0.9492f, 0.6328f); return true;
            case "weaponIcon_40mmGrenade": bounds = new ArtBounds(0.0547f, 0.1992f, 0.9336f, 0.6758f); return true;
            case "weaponIcon_50cal": bounds = new ArtBounds(0.0020f, 0.3633f, 0.9980f, 0.6445f); return true;
            case "weaponIcon_57mm": bounds = new ArtBounds(0.0156f, 0.2383f, 0.9688f, 0.6914f); return true;
            case "weaponIcon_57mm_pod": bounds = new ArtBounds(0.0332f, 0.4258f, 0.9590f, 0.6289f); return true;
            case "weaponIcon_6x6_1_AA": bounds = new ArtBounds(0.1328f, 0.0547f, 0.8457f, 0.7969f); return true;
            case "weaponIcon_6x6_1_APC": bounds = new ArtBounds(0.1328f, 0.0977f, 0.8457f, 0.7969f); return true;
            case "weaponIcon_6x6_1_AT": bounds = new ArtBounds(0.1328f, 0.1211f, 0.8457f, 0.7969f); return true;
            case "weaponIcon_6x6_1_IFV": bounds = new ArtBounds(0.1328f, 0.1484f, 0.8457f, 0.7969f); return true;
            case "weaponIcon_76mm": bounds = new ArtBounds(0.0156f, 0.2383f, 0.9688f, 0.6914f); return true;
            case "weaponIcon_AAM1": bounds = new ArtBounds(0.1191f, 0.3633f, 0.8848f, 0.6367f); return true;
            case "weaponIcon_AAM2": bounds = new ArtBounds(0.0293f, 0.4102f, 0.9629f, 0.5859f); return true;
            case "weaponIcon_AAM3": bounds = new ArtBounds(0.0469f, 0.4141f, 0.9531f, 0.5859f); return true;
            case "weaponIcon_AAM4": bounds = new ArtBounds(0.0254f, 0.3711f, 0.9648f, 0.6289f); return true;
            case "weaponIcon_AGM1": bounds = new ArtBounds(0.1152f, 0.3477f, 0.8672f, 0.6445f); return true;
            case "weaponIcon_AGM1_scanner": bounds = new ArtBounds(0.1445f, 0.3242f, 0.8633f, 0.6211f); return true;
            case "weaponIcon_AGM2": bounds = new ArtBounds(0.0879f, 0.2852f, 0.9297f, 0.7188f); return true;
            case "weaponIcon_AIR-2_Genie": bounds = new ArtBounds(0.0391f, 0.2773f, 0.9590f, 0.7227f); return true;
            case "weaponIcon_ARH1": bounds = new ArtBounds(0.1016f, 0.3984f, 0.9004f, 0.6094f); return true;
            case "weaponIcon_ARM1": bounds = new ArtBounds(0.0098f, 0.3828f, 0.9824f, 0.6172f); return true;
            case "weaponIcon_AShM1": bounds = new ArtBounds(0.1055f, 0.2930f, 0.9004f, 0.7031f); return true;
            case "weaponIcon_AShM2": bounds = new ArtBounds(0.0664f, 0.3516f, 0.9121f, 0.6602f); return true;
            case "weaponIcon_AShM3": bounds = new ArtBounds(0.0352f, 0.3555f, 0.9648f, 0.6445f); return true;
            case "weaponIcon_ATGM1": bounds = new ArtBounds(0.1934f, 0.3359f, 0.7988f, 0.6719f); return true;
            case "weaponIcon_HLT-R": bounds = new ArtBounds(0.2148f, 0.1719f, 0.8711f, 0.6797f); return true;
            case "weaponIcon_IRMS1": bounds = new ArtBounds(0.1973f, 0.4414f, 0.8320f, 0.5547f); return true;
            case "weaponIcon_LightTruck1": bounds = new ArtBounds(0.1602f, 0.0000f, 0.8730f, 0.8203f); return true;
            case "weaponIcon_agm_heavy": bounds = new ArtBounds(0.0371f, 0.2930f, 0.9688f, 0.6680f); return true;
            case "weaponIcon_arm2": bounds = new ArtBounds(0.1426f, 0.3984f, 0.8828f, 0.6016f); return true;
            case "weaponIcon_ballisticMissile1": bounds = new ArtBounds(0.0566f, 0.3398f, 0.8945f, 0.6641f); return true;
            case "weaponIcon_ballisticMissile1_nuclear": bounds = new ArtBounds(0.0566f, 0.3398f, 0.8945f, 0.6641f); return true;
            case "weaponIcon_bomb_125": bounds = new ArtBounds(0.2207f, 0.4180f, 0.7793f, 0.5703f); return true;
            case "weaponIcon_bomb_250": bounds = new ArtBounds(0.1562f, 0.3984f, 0.8535f, 0.5938f); return true;
            case "weaponIcon_bomb_250_glide": bounds = new ArtBounds(0.1348f, 0.3555f, 0.8594f, 0.5859f); return true;
            case "weaponIcon_bomb_500": bounds = new ArtBounds(0.0957f, 0.2500f, 0.9062f, 0.7500f); return true;
            case "weaponIcon_bomb_500_glide": bounds = new ArtBounds(0.0957f, 0.3867f, 0.9160f, 0.6055f); return true;
            case "weaponIcon_bomb_glide1": bounds = new ArtBounds(0.1504f, 0.3594f, 0.8477f, 0.6406f); return true;
            case "weaponIcon_bomb_penetrator1": bounds = new ArtBounds(0.0371f, 0.2461f, 0.9629f, 0.7539f); return true;
            case "weaponIcon_bomb_ufo": bounds = new ArtBounds(0.0957f, 0.2305f, 0.9395f, 0.7930f); return true;
            case "weaponIcon_cargoHook": bounds = new ArtBounds(0.2832f, 0.1484f, 0.7051f, 0.8242f); return true;
            case "weaponIcon_cruiseMissile": bounds = new ArtBounds(0.0410f, 0.3828f, 0.9590f, 0.6445f); return true;
            case "weaponIcon_cruiseMissileNuclear": bounds = new ArtBounds(0.1816f, 0.1211f, 0.8184f, 0.6797f); return true;
            case "weaponIcon_demolition": bounds = new ArtBounds(0.0039f, 0.3555f, 0.9941f, 0.6484f); return true;
            case "weaponIcon_fuelContainer_10000": bounds = new ArtBounds(0.1973f, 0.2344f, 0.8066f, 0.7617f); return true;
            case "weaponIcon_gatlingGun": bounds = new ArtBounds(0.0098f, 0.3281f, 0.9844f, 0.6445f); return true;
            case "weaponIcon_gunPod_20mm": bounds = new ArtBounds(0.0723f, 0.3945f, 0.9277f, 0.6523f); return true;
            case "weaponIcon_guns_ufo": bounds = new ArtBounds(0.1250f, 0.2305f, 0.9395f, 0.7930f); return true;
            case "weaponIcon_jammingPod1": bounds = new ArtBounds(0.1230f, 0.3320f, 0.9473f, 0.6289f); return true;
            case "weaponIcon_laser1": bounds = new ArtBounds(0.1348f, 0.2344f, 0.8965f, 0.6289f); return true;
            case "weaponIcon_missile_ufo": bounds = new ArtBounds(0.0625f, 0.2070f, 0.9395f, 0.7930f); return true;
            case "weaponIcon_munitionsContainer": bounds = new ArtBounds(0.1660f, 0.2109f, 0.8281f, 0.7891f); return true;
            case "weaponIcon_munitionsPallet1": bounds = new ArtBounds(0.1855f, 0.2656f, 0.8223f, 0.6992f); return true;
            case "weaponIcon_munitionsPallet2": bounds = new ArtBounds(0.3496f, 0.2656f, 0.6484f, 0.6992f); return true;
            case "weaponIcon_nuclearBomb1": bounds = new ArtBounds(0.0098f, 0.4141f, 0.9785f, 0.6211f); return true;
            case "weaponIcon_radarContainer1": bounds = new ArtBounds(0.2285f, 0.1484f, 0.7686f, 0.7871f); return true;
            case "weaponIcon_rocket1": bounds = new ArtBounds(0.0840f, 0.4414f, 0.9453f, 0.5820f); return true;
            case "weaponIcon_rocket2": bounds = new ArtBounds(0.0684f, 0.3672f, 0.8906f, 0.6289f); return true;
            case "weaponIcon_shield_ufo": bounds = new ArtBounds(0.0625f, 0.0000f, 0.9395f, 0.9688f); return true;
            case "weaponIcon_troops1": bounds = new ArtBounds(0.2988f, 0.1953f, 0.7070f, 0.7148f); return true;
            case "weaponicon_flares": bounds = new ArtBounds(0.0086f, 0.0115f, 0.9914f, 0.9885f); return true;
            case "weaponicon_radarJammer": bounds = new ArtBounds(0.1797f, 0.2344f, 0.8516f, 0.8203f); return true;
            default: bounds = default; return false;
        }
    }
}
