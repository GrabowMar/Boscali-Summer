using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// Dresses contacts on the big flat map: vehicle silhouettes instead of stock icons, size, heading tick, brackets on
/// selected units and a larger click area; follows the Map symbols setting.
/// </summary>
internal static class MapSymbology
{
    internal const int MaximumSymbols = 2048;

    internal const float PlateRatio = 1.15f;

    internal const float MediumPlate = 22f;
    private const float SelectedGrowth = 1.22f;
    private const float SweepInterval = 1f;

    private sealed class Symbol
    {
        internal Image Plate;
        internal RectTransform PlateRect;
        internal AvFrame Halo;
        internal Image HeadingTick;
        internal RectTransform TickRect;
        internal Sprite Original;
        internal Sprite GlyphSprite;
        internal float Relative = 1f;
        internal bool HasOrient;
        internal bool IsSelected;
        internal Vector2 PlateSize;
        internal Vector3 LastWorldPos;
        internal float LastRotZ;
        internal Color32 LastTickColor;
        internal bool HasCachedSync;
    }

    private static readonly Symbol NotApplicable = new Symbol();
    private static readonly Dictionary<UnitMapIcon, Symbol> symbols = new Dictionary<UnitMapIcon, Symbol>();
    private static readonly List<UnitMapIcon> stale = new List<UnitMapIcon>(64);
    private static RectTransform layer;
    private static float layerScale = 1f;
    private static float nextSweep;

    private static CommandSettings cachedSettings;
    private static bool cachedSymbologyPref;
    private static int prefFrame = -1;
    private static float nextPrefPoll;
    private static bool prefHooked;

    private static void EnsurePrefHook()
    {
        if (prefHooked) return;
        prefHooked = true;
        CommandOverlayState.AppearanceChanged += InvalidatePrefCache;
    }

    private static void InvalidatePrefCache()
    {
        prefFrame = -1;
        nextPrefPoll = 0f;
    }

    private static bool SymbologyPrefEnabled()
    {
        int frame = Time.frameCount;
        if (frame == prefFrame) return cachedSymbologyPref;
        prefFrame = frame;
        EnsurePrefHook();
        CommandSettings cur = CommandSettings.Current;
        float now = Time.unscaledTime;
        if (!ReferenceEquals(cur, cachedSettings) || now >= nextPrefPoll)
        {
            cachedSettings = cur;
            nextPrefPoll = now + 0.5f;
            cachedSymbologyPref = cur != null && cur.MapSymbology != null && cur.MapSymbology.Value;
        }
        return cachedSymbologyPref;
    }

    internal static bool Enabled => DynamicMap.mapMaximized && !MfdTerrainRelief.IsDrawing && SymbologyPrefEnabled();

    internal static void Apply(UnitMapIcon icon, bool relief)
    {
        if (icon == null) return;
        if (relief || !DynamicMap.mapMaximized || !SymbologyPrefEnabled())
        {
            if (symbols.Count > 0) Release(icon);
            return;
        }
        Symbol symbol = Prepare(icon);
        if (symbol == NotApplicable) return;
        Fit(icon, InSelection(icon, SceneSingleton<DynamicMap>.i), out _);
        Sync(icon);
    }

    // The game puts an icon in the list only after flagging it, so an unflagged one need not be searched for.
    private static bool InSelection(UnitMapIcon icon, DynamicMap map) =>
        map != null && icon.isSelected && map.selectedIcons.Contains(icon);

    // unit: the glyph's scale per unit of Overview(), so a zoom can regrow it without measuring (zero if left as is).
    internal static bool Fit(UnitMapIcon icon, bool selected, out Vector3 unit)
    {
        unit = Vector3.zero;
        if (!Enabled || icon == null || icon.iconImage == null) return false;
        if (!symbols.TryGetValue(icon, out Symbol symbol)) symbol = Prepare(icon);
        if (symbol == NotApplicable || symbol.Plate == null) return false;
        symbol.IsSelected = selected;
        Transform transform = icon.iconImage.transform;
        var rect = transform as RectTransform;
        if (rect == null) return false;
        float pixels = Mathf.Max(rect.rect.width, rect.rect.height);
        float lossy = Mathf.Max(Mathf.Abs(transform.lossyScale.x), Mathf.Abs(transform.lossyScale.y));
        if (pixels < .01f || lossy < .0001f) return true;
        float overview = Overview();
        float glyph = MediumPlate * overview * SizeFactor() * symbol.Relative / PlateRatio *
            (selected ? SelectedGrowth : 1f) * layerScale;
        Vector3 scale = transform.localScale * (glyph / (pixels * lossy));
        transform.localScale = scale;
        unit = scale / overview;
        return true;
    }

    // Glyphs sit a little smaller over the whole relief map so a dense theatre stays legible, reaching full size at 2x.
    internal static float Overview() => MfdTerrainRelief.IsDrawing
        ? Mathf.Lerp(.84f, 1f, Mathf.InverseLerp(1f, 2f, MfdTerrainRelief.Zoom)) : 1f;

    // A zoom or pan moves the hit plate with its glyph and regrows it by the glyph's growth since the last Sync.
    internal static void Follow(UnitMapIcon icon, Vector3 position, float growth)
    {
        if (!symbols.TryGetValue(icon, out Symbol symbol) || symbol.PlateRect == null) return;
        symbol.PlateRect.position = position;
        if (symbol.PlateRect.localScale != Vector3.one) symbol.PlateRect.localScale = Vector3.one;
        if (symbol.PlateSize.x > 0.1f)
        {
            float side = Mathf.Clamp(symbol.PlateSize.x * growth, 10f, 64f);
            symbol.PlateRect.sizeDelta = new Vector2(side, side);
        }
    }

    internal static void Sync(UnitMapIcon icon)
    {
        if (icon == null || !symbols.TryGetValue(icon, out Symbol symbol) || symbol == NotApplicable ||
            symbol.Plate == null) return;
        Image image = icon.iconImage;
        bool show = image != null && image.enabled && icon.gameObject.activeInHierarchy && Enabled;
        if (symbol.Plate.enabled != show) symbol.Plate.enabled = show;
        if (symbol.Plate.raycastTarget != show) symbol.Plate.raycastTarget = show;
        if (!show)
        {
            symbol.HasCachedSync = false;
            if (symbol.Halo != null && symbol.Halo.enabled) symbol.Halo.enabled = false;
            if (symbol.HeadingTick != null && symbol.HeadingTick.enabled) symbol.HeadingTick.enabled = false;
            return;
        }
        Transform transform = image.transform;
        var glyphRect = transform as RectTransform;
        RectTransform plate = symbol.PlateRect;
        Vector3 worldPos = transform.position;
        if (!symbol.HasCachedSync || (worldPos - symbol.LastWorldPos).sqrMagnitude >= 0.25f)
        {
            plate.position = worldPos;
            symbol.LastWorldPos = worldPos;
        }
        if (plate.rotation != Quaternion.identity) plate.rotation = Quaternion.identity;
        // Keep PlateRect at unit scale so child Halo brackets and HeadingTick stay exact pixel size
        // instead of blowing up 40-50x when a vanilla icon scales a tiny rect via localScale.
        if (plate.localScale != Vector3.one) plate.localScale = Vector3.one;
        float ratio = Mathf.Abs(transform.lossyScale.x) / Mathf.Max(.0001f, Mathf.Abs(layer.lossyScale.x));
        bool sizeChanged = false;
        if (glyphRect != null)
        {
            float side = Mathf.Clamp(Mathf.Max(glyphRect.rect.width, glyphRect.rect.height) * PlateRatio * ratio, 10f, 64f);
            if (!Mathf.Approximately(symbol.PlateSize.x, side))
            {
                symbol.PlateSize = new Vector2(side, side);
                plate.sizeDelta = symbol.PlateSize;
                sizeChanged = true;
            }
        }
        bool selected = symbol.IsSelected || (icon.isSelected && InSelection(icon, SceneSingleton<DynamicMap>.i));
        if (symbol.Halo != null && symbol.Halo.enabled != selected) symbol.Halo.enabled = selected;
        if (symbol.HeadingTick != null && symbol.TickRect != null)
        {
            if (!symbol.HeadingTick.enabled) symbol.HeadingTick.enabled = true;
            float rotZ = transform.eulerAngles.z;
            if (!symbol.HasCachedSync || sizeChanged || Mathf.Abs(Mathf.DeltaAngle(rotZ, symbol.LastRotZ)) >= 0.5f)
            {
                Vector3 up = transform.rotation * Vector3.up;
                float offset = Mathf.Max(8f, symbol.PlateSize.x * 0.5f + 1.5f);
                symbol.TickRect.anchoredPosition = new Vector2(up.x, up.y) * offset;
                symbol.TickRect.localRotation = transform.rotation;
                symbol.LastRotZ = rotZ;
            }
            Color32 tickColor = image.color;
            if (selected) tickColor = AvTheme.Picked;
            else if (tickColor.a < 220) tickColor.a = 220;
            if (!symbol.HasCachedSync || !SameColor32(tickColor, symbol.LastTickColor))
            {
                symbol.HeadingTick.color = tickColor;
                symbol.LastTickColor = tickColor;
            }
        }
        symbol.HasCachedSync = true;
    }

    private static bool SameColor32(Color32 a, Color32 b) =>
        a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a;

    internal static void Release(UnitMapIcon icon)
    {
        if (icon == null || !symbols.TryGetValue(icon, out Symbol symbol) || symbol == NotApplicable) return;
        symbol.HasCachedSync = false;
        if (symbol.Plate != null)
        {
            if (symbol.Plate.enabled) symbol.Plate.enabled = false;
            if (symbol.Plate.raycastTarget) symbol.Plate.raycastTarget = false;
        }
        if (symbol.Halo != null && symbol.Halo.enabled) symbol.Halo.enabled = false;
        if (symbol.HeadingTick != null && symbol.HeadingTick.enabled) symbol.HeadingTick.enabled = false;
        symbol.IsSelected = false;
        Image image = icon.iconImage;
        if (image != null && symbol.GlyphSprite != null && image.sprite == symbol.GlyphSprite &&
            symbol.Original != null) image.sprite = symbol.Original;
    }

    private static Symbol Prepare(UnitMapIcon icon)
    {
        if (Time.unscaledTime >= nextSweep) Sweep();
        if (!symbols.TryGetValue(icon, out Symbol symbol))
        {
            Unit unit = icon.unit;
            if (unit == null || icon.iconImage == null) return NotApplicable;
            if (symbols.Count >= MaximumSymbols) return NotApplicable;
            symbol = Classify(unit);
            symbols.Add(icon, symbol);
        }
        if (symbol == NotApplicable) return symbol;
        Unit contact = icon.unit;
        if (contact == null || icon.iconImage == null || !EnsurePlate(symbol, icon)) return symbol;
        Image image = icon.iconImage;
        if (!image.preserveAspect) image.preserveAspect = true;
        if (symbol.GlyphSprite != null && image.sprite != symbol.GlyphSprite &&
            (image.sprite == symbol.Original || image.sprite == null)) image.sprite = symbol.GlyphSprite;
        return symbol;
    }

    private static Symbol Classify(Unit unit)
    {
        var symbol = new Symbol
        {
            Original = unit.definition != null ? unit.definition.mapIcon : null,
            HasOrient = unit.definition != null && unit.definition.mapOrient,
        };
        float scale = unit.definition != null ? unit.definition.mapIconSize : 1f;
        symbol.Relative = Mathf.Clamp(scale <= 0f ? 1f : scale, .85f, 1.35f);

        if (unit is Ship || unit is Aircraft) return symbol;

        if (!(unit is GroundVehicle)) return NotApplicable;

        var vehicle = unit.definition as VehicleDefinition;
        GameObject prefab = unit.definition != null ? unit.definition.unitPrefab : null;
        Sprite glyph = MapVehicleIcons.For(prefab != null ? prefab.name : null);
        symbol.GlyphSprite = glyph != null ? glyph :
            MapSymbolAtlas.Glyph(GroundGlyph(vehicle != null ? vehicle.vehicleType : VehicleType.LCV));
        return symbol;
    }

    internal static MapGlyph GroundGlyph(VehicleType type)
    {
        switch (type)
        {
            case VehicleType.MBT:
            case VehicleType.AFV: return MapGlyph.Armor;
            case VehicleType.TRUCK:
            case VehicleType.UGV: return MapGlyph.Supply;
            case VehicleType.ART: return MapGlyph.Artillery;
            case VehicleType.AAA: return MapGlyph.AntiAir;
            case VehicleType.IR_SAM:
            case VehicleType.R_SAM: return MapGlyph.Sam;
            case VehicleType.RDR: return MapGlyph.Radar;
            default: return MapGlyph.Light;
        }
    }

    internal static float SizeFactor()
    {
        MapOptions options = SceneSingleton<MapOptions>.i;
        float size = options != null ? options.iconSize : .8f;
        if (!float.IsFinite(size) || size <= 0f) return 1f;
        return Mathf.Clamp(size / .8f, .75f, 1.3f);
    }

    private static bool EnsurePlate(Symbol symbol, UnitMapIcon icon)
    {
        if (symbol.Plate != null) return true;
        if (!EnsureLayer()) return false;
        var go = new GameObject("NOAvionics.MapPlate", typeof(RectTransform), typeof(Image));
        go.transform.SetParent(layer, false);
        symbol.Plate = go.GetComponent<Image>();
        symbol.Plate.raycastTarget = false;
        symbol.Plate.color = Color.clear;
        go.AddComponent<UnitHitTarget>().Icon = icon;
        symbol.Plate.enabled = false;
        symbol.PlateRect = symbol.Plate.rectTransform;
        symbol.PlateSize = Vector2.zero;

        AvFrame halo = AvFrame.Add(symbol.PlateRect, "NOAvionics.MapHalo", default(AvChamfer));
        halo.Fill = false;
        halo.Stroke = 0f;
        halo.SetBracket(5.5f, AvTheme.Picked);
        RectTransform haloRect = halo.rectTransform;
        haloRect.anchorMin = Vector2.zero;
        haloRect.anchorMax = Vector2.one;
        haloRect.offsetMin = new Vector2(-2f, -2f);
        haloRect.offsetMax = new Vector2(2f, 2f);
        halo.enabled = false;
        symbol.Halo = halo;

        if (symbol.HasOrient)
        {
            var tickGo = new GameObject("NOAvionics.MapTick", typeof(RectTransform), typeof(Image));
            tickGo.transform.SetParent(symbol.PlateRect, false);
            Image tick = tickGo.GetComponent<Image>();
            tick.raycastTarget = false;
            tick.color = Color.clear;
            tick.enabled = false;
            RectTransform tr = tick.rectTransform;
            tr.anchorMin = tr.anchorMax = new Vector2(0.5f, 0.5f);
            tr.pivot = new Vector2(0.5f, 0f);
            tr.sizeDelta = new Vector2(2f, 5.5f);
            symbol.HeadingTick = tick;
            symbol.TickRect = tr;
        }
        return true;
    }

    private static bool EnsureLayer()
    {
        if (layer != null) return true;
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null || map.iconLayer == null) return false;
        var go = new GameObject("NOAvionics.MapSymbols", typeof(RectTransform));
        go.transform.SetParent(map.iconLayer.transform, false);
        go.transform.SetAsFirstSibling();
        layer = go.GetComponent<RectTransform>();
        // Image + AvFrame only (no TMP): avoid AvLay.Nest so TexCoord1|2 is not OR'd onto DynamicMap's iconLayer root canvas.
        if (!layer.TryGetComponent<Canvas>(out Canvas sub)) sub = layer.gameObject.AddComponent<Canvas>();
        sub.overrideSorting = false;
        sub.pixelPerfect = false;
        sub.additionalShaderChannels = AdditionalCanvasShaderChannels.None;
        if (layer.GetComponent<GraphicRaycaster>() == null) layer.gameObject.AddComponent<GraphicRaycaster>();
        layer.anchorMin = layer.anchorMax = new Vector2(.5f, .5f);
        layer.sizeDelta = Vector2.zero;
        layer.localScale = Vector3.one;
        Canvas canvas = layer.GetComponentInParent<Canvas>();
        Canvas root = canvas != null ? canvas.rootCanvas : null;
        layerScale = root != null ? Mathf.Max(.01f, Mathf.Abs(root.transform.lossyScale.x)) : 1f;
        return true;
    }

    private static void Sweep()
    {
        nextSweep = Time.unscaledTime + SweepInterval;
        stale.Clear();
        foreach (KeyValuePair<UnitMapIcon, Symbol> entry in symbols)
            if (entry.Key == null || entry.Key.iconImage == null) stale.Add(entry.Key);
        for (int i = 0; i < stale.Count; i++)
        {
            symbols.TryGetValue(stale[i], out Symbol symbol);
            if (symbol != null && symbol.Plate != null) Object.Destroy(symbol.Plate.gameObject);
            symbols.Remove(stale[i]);
        }
        stale.Clear();
    }

    internal static void Reset()
    {
        foreach (KeyValuePair<UnitMapIcon, Symbol> entry in symbols)
        {
            Symbol symbol = entry.Value;
            if (symbol == null || symbol == NotApplicable) continue;
            if (entry.Key != null)
            {
                Image image = entry.Key.iconImage;
                if (image != null && symbol.GlyphSprite != null && image.sprite == symbol.GlyphSprite &&
                    symbol.Original != null) image.sprite = symbol.Original;
            }
            if (symbol.Plate != null) Object.Destroy(symbol.Plate.gameObject);
        }
        symbols.Clear();
        stale.Clear();
        if (layer != null) Object.Destroy(layer.gameObject);
        layer = null;
        layerScale = 1f;
        nextSweep = 0f;
        CommandOverlayState.AppearanceChanged -= InvalidatePrefCache;
        prefHooked = false;
        cachedSettings = null;
        prefFrame = -1;
        nextPrefPoll = 0f;
    }
}
