using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Holds the chosen colour theme of the cockpit pages, custom hues and override files from the config folder included, and
/// resolves style classes to colours.
/// </summary>
public static class AvStyleHost
{
    private const int MaxWarnKeys = 128;
    private static readonly HashSet<string> warnedKeys = new HashSet<string>(StringComparer.Ordinal);

    private static string configDir;
    private static Action<string> log;
    private static Action<string> warn;
    private static AvStyleSheet fui;
    private static AvPalette palette;
    private static int paletteGen = -1;
    private static int paletteLiveRev = -1;

    private static readonly AvPalette[] staticPreviews = new AvPalette[AvThemes.Names.Length];
    private static readonly bool[] staticPreviewReady = new bool[AvThemes.Names.Length];
    private static int staticPreviewLiveRev = -1;

    private static readonly Dictionary<string, string[]> stateClasses =
        new Dictionary<string, string[]>(16, StringComparer.Ordinal);

    private static float customKeyHue = 190f;
    private static float customGlassHue = 200f;
    private static float customGlassTint = 0.6f;
    private static string customPaletteText;
    private static bool customTextOverridden;

    public static Func<string, string> TextAssetProvider { get; set; }
    public static Func<string, string> TabCaptionResolver { get; set; }
    public static Func<bool, string> SectionToggleTipResolver { get; set; }
    public static Func<string> OnWordResolver { get; set; }
    public static Func<string> OffWordResolver { get; set; }
    public static Func<string, string> NavPromptResolver { get; set; }
    public static Func<AvInputDevice, string> DeviceLabelResolver { get; set; }

    /// <summary>Turns a text into the player's language where the kit shows it; null while that is English.</summary>
    public static Func<string, string> WordingResolver { get; set; }

    public static string Wording(string text) => WordingResolver == null ? text : WordingResolver(text);

    /// <summary>Back from a shown wording to its English, for rules that go by the English word.</summary>
    public static Func<string, string> WordingSourceResolver { get; set; }

    public static string WordingSource(string text) => WordingSourceResolver == null ? text : WordingSourceResolver(text);

    public static string NavPrompt(string key, string fallback) =>
        NavPromptResolver != null ? (NavPromptResolver(key) ?? fallback) : fallback;

    public static string DeviceLabel(AvInputDevice device) =>
        DeviceLabelResolver != null ? DeviceLabelResolver(device) : device switch
        {
            AvInputDevice.Gamepad => "GAMEPAD",
            AvInputDevice.Hotas => "HOTAS",
            _ => "KB/M",
        };

    public static string TabCaption(string id) =>
        TabCaptionResolver != null ? TabCaptionResolver(id) : (id ?? string.Empty);

    public static string SectionToggleTip(bool collapsed) =>
        SectionToggleTipResolver != null
            ? SectionToggleTipResolver(collapsed)
            : (collapsed ? "Click to expand section." : "Click to collapse section.");

    public static string OnWord => OnWordResolver != null ? OnWordResolver() : "ON";
    public static string OffWord => OffWordResolver != null ? OffWordResolver() : "Off";

    internal static class ConsoleText
    {
        public const string More = "More\u2026";
        public const string Next = "Next";
        public const string None = "None";
        public const string Prev = "Prev";
        public const string Value0Of0 = "0 OF 0";
        public static string PageOf(int value1, int pages) => "PAGE " + value1 + " OF " + pages;
    }

    public static AvThemeId Theme { get; private set; } = AvThemeId.Tactical;
    public static int FuiGeneration { get; private set; }
    public static int CustomGeneration { get; private set; }
    public static Action<AvThemeId> ThemeChangeRequested { get; set; }

    public static void RequestTheme(AvThemeId id)
    {
        Action<AvThemeId> handler = ThemeChangeRequested;
        if (handler != null) handler(id);
        else SetTheme(id);
    }

    public static AvStyleSheet Fui
    {
        get
        {
            if (fui == null) SetTheme(Theme);
            return fui;
        }
    }

    public static AvPalette Palette
    {
        get
        {
            if (fui == null) SetTheme(Theme);
            int liveRev = AvTheme.LiveRevision;
            if (paletteGen != FuiGeneration || paletteLiveRev != liveRev)
            {
                palette = BuildPalette(Theme, fui);
                paletteGen = FuiGeneration;
                paletteLiveRev = liveRev;
            }
            return palette;
        }
    }

    public static string CustomPalette
    {
        get => customPaletteText ??= AvThemes.CustomPalette(customKeyHue, customGlassHue, customGlassTint);
        set
        {
            customPaletteText = value;
            customTextOverridden = true;
            CustomGeneration++;
        }
    }

    public static void SetCustom(float keyHue, float glassHue, float glassTint)
    {
        if (!customTextOverridden &&
            Mathf.Approximately(customKeyHue, keyHue) &&
            Mathf.Approximately(customGlassHue, glassHue) &&
            Mathf.Approximately(customGlassTint, glassTint))
            return;
        customKeyHue = keyHue;
        customGlassHue = glassHue;
        customGlassTint = glassTint;
        customPaletteText = null;
        customTextOverridden = false;
        CustomGeneration++;
    }

    public static void Configure(string bepInExConfigDir, Action<string> info, Action<string> warning)
    {
        log = info;
        warn = warning;
        string nextDir = string.IsNullOrEmpty(bepInExConfigDir) ? null : bepInExConfigDir;
        if (configDir != nextDir)
        {
            configDir = nextDir;
            Array.Clear(staticPreviewReady, 0, staticPreviewReady.Length);
        }
    }

    private static void Info(string message) => log?.Invoke(message);

    private static void Warn(string message)
    {
        if (warn != null) warn(message);
        else if (log != null) log(message);
        else Debug.LogWarning("[AvionicsLib] " + message);
    }

    internal static void WarnOnce(string key, string message)
    {
        if (string.IsNullOrEmpty(key)) return;
        if (warnedKeys.Count >= MaxWarnKeys && !warnedKeys.Contains(key)) return;
        if (warnedKeys.Add(key)) Warn("[" + key + "] " + message);
    }

    internal static void WarnOnce(string key, Exception ex)
    {
        WarnOnce(key, ex != null ? ex.Message : "unknown error");
    }

    public static Color Resolve(AvPaint paint, Color fallback)
    {
        switch (paint.Kind)
        {
            case AvColorRef.Fixed: return AvTheme.Unity(paint.Value);
            case AvColorRef.Accent: return WithAlpha(AvTheme.Accent, paint.Alpha);
            case AvColorRef.Friendly: return WithAlpha(AvTheme.Friendly, paint.Alpha);
            case AvColorRef.Warning: return WithAlpha(AvTheme.Warning, paint.Alpha);
            case AvColorRef.Alert: return WithAlpha(AvTheme.Alert, paint.Alpha);
            case AvColorRef.Hostile: return WithAlpha(AvTheme.Hostile, paint.Alpha);
            case AvColorRef.Neutral: return WithAlpha(AvTheme.Neutral, paint.Alpha);
            case AvColorRef.Selected: return WithAlpha(AvTheme.Selected, paint.Alpha);
            default: return fallback;
        }
    }

    public static string PaletteText(AvThemeId id) =>
        ReadFile(AvThemes.OverrideFile(id)) ?? (id == AvThemeId.Custom ? CustomPalette : PackedPalette(id));

    private static string PackedPalette(AvThemeId id) =>
        id == AvThemeId.Tactical ? AvThemes.TacticalPalette : LoadPackedText(AvThemes.PaletteResource(id));

    private static string LoadPackedText(string resource) =>
        TextAssetProvider != null && !string.IsNullOrEmpty(resource) ? TextAssetProvider(resource) : null;

    public static AvPalette PreviewPalette(AvThemeId id)
    {
        int liveRev = AvTheme.LiveRevision;
        if (id == AvThemeId.Custom)
        {
            string disk = ReadFile(AvThemes.OverrideFile(AvThemeId.Custom));
            if (disk != null) return FromSheetWithLive(AvStyleSheet.Parse(disk));
            if (customTextOverridden && customPaletteText != null)
                return FromSheetWithLive(AvStyleSheet.Parse(customPaletteText));
            return AvPalette.FromCustom(
                customKeyHue, customGlassHue, customGlassTint,
                AvTheme.Accent.ToRgba(), AvTheme.Friendly.ToRgba(), AvTheme.Warning.ToRgba(),
                AvTheme.Alert.ToRgba(), AvTheme.Hostile.ToRgba(), AvTheme.Neutral.ToRgba(), AvTheme.Selected.ToRgba());
        }

        int idx = (int)id;
        if (idx < 0 || idx >= staticPreviews.Length) idx = 0;
        if (staticPreviewLiveRev != liveRev)
        {
            Array.Clear(staticPreviewReady, 0, staticPreviewReady.Length);
            staticPreviewLiveRev = liveRev;
        }
        if (!staticPreviewReady[idx])
        {
            string text = ReadFile(AvThemes.OverrideFile((AvThemeId)idx)) ?? PackedPalette((AvThemeId)idx);
            staticPreviews[idx] = FromSheetWithLive(AvStyleSheet.Parse(text ?? ""));
            staticPreviewReady[idx] = true;
        }
        return staticPreviews[idx];
    }

    public static void SetTheme(AvThemeId id)
    {
        try
        {
            string paletteText = PaletteText(id);
            string baseSheet = ReadFile(AvThemes.BaseOverrideFile) ?? LoadPackedText(AvThemes.BaseResource);
            AvStyleSheet parsed = AvStyleSheet.Parse(AvThemes.Compose(paletteText, baseSheet));
            foreach (string e in parsed.Errors) Warn("avionics.fui (" + id + ") " + e);
            if (parsed.RuleCount == 0 && fui != null) { Warn("keeping the previous v2 sheet"); return; }
            fui = parsed;
            Theme = id;
            FuiGeneration++;
            palette = BuildPalette(id, parsed);
            paletteGen = FuiGeneration;
            paletteLiveRev = AvTheme.LiveRevision;
            Info("avionics v2 sheet: theme " + id + " (" + parsed.RuleCount + " rules)");
        }
        catch (Exception e)
        {
            Warn("avionics v2 sheet failed: " + e.Message);
            if (fui == null)
            {
                fui = AvStyleSheet.Parse("");
                palette = BuildPalette(id, fui);
                paletteGen = FuiGeneration;
                paletteLiveRev = AvTheme.LiveRevision;
            }
        }
    }

    private static AvPalette BuildPalette(AvThemeId id, AvStyleSheet sheet)
    {
        if (id == AvThemeId.Custom && !customTextOverridden && ReadFile(AvThemes.OverrideFile(AvThemeId.Custom)) == null)
        {
            return AvPalette.FromCustom(
                customKeyHue, customGlassHue, customGlassTint,
                AvTheme.Accent.ToRgba(), AvTheme.Friendly.ToRgba(), AvTheme.Warning.ToRgba(),
                AvTheme.Alert.ToRgba(), AvTheme.Hostile.ToRgba(), AvTheme.Neutral.ToRgba(), AvTheme.Selected.ToRgba());
        }
        return FromSheetWithLive(sheet);
    }

    private static AvPalette FromSheetWithLive(AvStyleSheet sheet) =>
        AvPalette.FromSheet(
            sheet,
            AvTheme.Accent.ToRgba(), AvTheme.Friendly.ToRgba(), AvTheme.Warning.ToRgba(),
            AvTheme.Alert.ToRgba(), AvTheme.Hostile.ToRgba(), AvTheme.Neutral.ToRgba(), AvTheme.Selected.ToRgba());

    private static string StateClasses(string baseClass, AvState state)
    {
        if (string.IsNullOrEmpty(baseClass)) return AvStates.Class(state);
        if (!stateClasses.TryGetValue(baseClass, out string[] row))
        {
            row = new[]
            {
                baseClass + " inert",
                baseClass + " ready",
                baseClass + " caution",
                baseClass + " danger",
                baseClass + " info",
            };
            stateClasses[baseClass] = row;
        }
        int idx = (int)state;
        return idx >= 0 && idx < row.Length ? row[idx] : row[0];
    }

    public static AvStyle FuiStyle(string classes, string state = null) => Fui.Resolve(classes, state);

    public static AvStyle FuiStyle(string baseClass, AvState state, string subState = null) =>
        Fui.Resolve(StateClasses(baseClass, state), subState);

    public static Color FuiInk(string classes, Color fallback, string state = null) =>
        Resolve(FuiStyle(classes, state).Color, fallback);

    public static Color FuiInk(string baseClass, AvState state, Color fallback, string subState = null) =>
        Resolve(FuiStyle(baseClass, state, subState).Color, fallback);

    public static Color FuiFill(string classes, Color fallback, string state = null) =>
        Resolve(FuiStyle(classes, state).Background, fallback);

    public static Color FuiFill(string baseClass, AvState state, Color fallback, string subState = null) =>
        Resolve(FuiStyle(baseClass, state, subState).Background, fallback);

    public static Color FuiColor(string role, Color fallback)
    {
        if (Palette.TryRole(role, out Rgba resolved)) return AvTheme.Unity(resolved);
        AvPaint p = Fui.Paint(role, fallback.ToRgba());
        return Resolve(p, fallback);
    }

    private static string ReadFile(string relative)
    {
        if (configDir == null) return null;
        string path = Path.Combine(configDir, relative);
        try { return File.Exists(path) ? File.ReadAllText(path) : null; }
        catch (Exception e) { Warn("could not read " + path + ": " + e.Message); return null; }
    }

    private static Color WithAlpha(Color c, float a) => new Color(c.r, c.g, c.b, a);
}
