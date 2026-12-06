using System;
using System.IO;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public static class AvStyleHost
{
    private static string configDir;
    private static Action<string> log;
    private static Action<string> warn;
    private static AvStyleSheet fui;

    public static AvThemeId Theme { get; private set; } = AvThemeId.Portal;
    public static int FuiGeneration { get; private set; }

    public static AvStyleSheet Fui
    {
        get
        {
            if (fui == null) SetTheme(Theme);
            return fui;
        }
    }

    public static string CustomPalette = AvThemes.CustomPalette(190f, 200f, 0.6f);

    public static void Configure(string bepInExConfigDir, Action<string> info, Action<string> warning)
    {
        log = info;
        warn = warning;
        configDir = string.IsNullOrEmpty(bepInExConfigDir) ? null : bepInExConfigDir;
    }

    private static void Info(string message) => log?.Invoke(message);

    private static void Warn(string message)
    {
        if (warn != null) warn(message);
        else log?.Invoke(message);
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
        ReadFile(AvThemes.OverrideFile(id)) ?? (id == AvThemeId.Custom ? CustomPalette : AssetStore.Text(AvThemes.PaletteResource(id)));

    public static void SetTheme(AvThemeId id)
    {
        try
        {
            string palette = PaletteText(id);
            string baseSheet = ReadFile(AvThemes.BaseOverrideFile) ?? AssetStore.Text(AvThemes.BaseResource);
            AvStyleSheet parsed = AvStyleSheet.Parse(AvThemes.Compose(palette, baseSheet));
            foreach (string e in parsed.Errors) Warn("avionics.fui (" + id + ") " + e);
            if (parsed.RuleCount == 0 && fui != null) { Warn("keeping the previous v2 sheet"); return; }
            fui = parsed;
            Theme = id;
            FuiGeneration++;
            Info("avionics v2 sheet: theme " + id + " (" + parsed.RuleCount + " rules)");
        }
        catch (Exception e)
        {
            Warn("avionics v2 sheet failed: " + e.Message);
            if (fui == null) fui = AvStyleSheet.Parse("");
        }
    }

    public static AvStyle FuiStyle(string classes, string state = null) => Fui.Resolve(classes, state);

    public static Color FuiInk(string classes, Color fallback, string state = null) =>
        Resolve(FuiStyle(classes, state).Color, fallback);

    public static Color FuiFill(string classes, Color fallback, string state = null) =>
        Resolve(FuiStyle(classes, state).Background, fallback);

    public static Color FuiBorder(string classes, Color fallback, string state = null) =>
        Resolve(FuiStyle(classes, state).Border, fallback);

    public static Color FuiColor(string role, Color fallback)
    {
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
