using System;

namespace BoscaliSummer.Core.Ui.Pure;

/// <summary>
/// The resolved colours of one panel theme by role (background, ink, frame, ready, caution, danger, friendly, hostile),
/// built from a style sheet or from the custom theme's hues.
/// </summary>
public readonly struct AvPalette
{
    public readonly Rgba Ground;
    public readonly Rgba Surface;
    public readonly Rgba SurfaceRaised;
    public readonly Rgba SurfaceInert;
    public readonly Rgba SurfaceSunken;
    public readonly Rgba Hairline;
    public readonly Rgba Frame;
    public readonly Rgba Ink;
    public readonly Rgba InkDim;
    public readonly Rgba InkMuted;
    public readonly Rgba Key;
    public readonly Rgba Select;
    public readonly Rgba Ready;
    public readonly Rgba Caution;
    public readonly Rgba Effort;
    public readonly Rgba Danger;
    public readonly Rgba Info;
    public readonly Rgba Inert;
    public readonly Rgba RoleFriendly;
    public readonly Rgba RoleHostile;

    public readonly Rgba Accent;
    public readonly Rgba Friendly;
    public readonly Rgba Warning;
    public readonly Rgba Alert;
    public readonly Rgba Hostile;
    public readonly Rgba Neutral;
    public readonly Rgba Selected;

    public AvPalette(
        Rgba ground, Rgba surface, Rgba surfaceRaised, Rgba surfaceInert, Rgba surfaceSunken,
        Rgba hairline, Rgba frame, Rgba ink, Rgba inkDim, Rgba inkMuted,
        Rgba key, Rgba select, Rgba ready, Rgba caution, Rgba effort,
        Rgba danger, Rgba info, Rgba inert, Rgba roleFriendly, Rgba roleHostile,
        Rgba accent, Rgba friendly, Rgba warning, Rgba alert, Rgba hostile, Rgba neutral, Rgba selected)
    {
        Ground = ground;
        Surface = surface;
        SurfaceRaised = surfaceRaised;
        SurfaceInert = surfaceInert;
        SurfaceSunken = surfaceSunken;
        Hairline = hairline;
        Frame = frame;
        Ink = ink;
        InkDim = inkDim;
        InkMuted = inkMuted;
        Key = key;
        Select = select;
        Ready = ready;
        Caution = caution;
        Effort = effort;
        Danger = danger;
        Info = info;
        Inert = inert;
        RoleFriendly = roleFriendly;
        RoleHostile = roleHostile;

        Accent = accent;
        Friendly = friendly;
        Warning = warning;
        Alert = alert;
        Hostile = hostile;
        Neutral = neutral;
        Selected = selected;
    }

    public Rgba Resolve(AvPaint paint, Rgba fallback)
    {
        switch (paint.Kind)
        {
            case AvColorRef.Fixed: return paint.Value;
            case AvColorRef.Accent: return Accent.WithAlpha(paint.Alpha);
            case AvColorRef.Friendly: return Friendly.WithAlpha(paint.Alpha);
            case AvColorRef.Warning: return Warning.WithAlpha(paint.Alpha);
            case AvColorRef.Alert: return Alert.WithAlpha(paint.Alpha);
            case AvColorRef.Hostile: return Hostile.WithAlpha(paint.Alpha);
            case AvColorRef.Neutral: return Neutral.WithAlpha(paint.Alpha);
            case AvColorRef.Selected: return Selected.WithAlpha(paint.Alpha);
            default: return fallback;
        }
    }

    public Rgba State(AvState s)
    {
        switch (s)
        {
            case AvState.Ready: return Ready;
            case AvState.Caution: return Caution;
            case AvState.Danger: return Danger;
            case AvState.Info: return Info;
            default: return Inert.WithAlpha(1f);
        }
    }

    public bool TryRole(string role, out Rgba value)
    {
        switch (role)
        {
            case "ground": value = Ground; return true;
            case "surface": value = Surface; return true;
            case "surface-raised": value = SurfaceRaised; return true;
            case "surface-inert": value = SurfaceInert; return true;
            case "surface-sunken": value = SurfaceSunken; return true;
            case "hairline": value = Hairline; return true;
            case "frame": value = Frame; return true;
            case "ink": value = Ink; return true;
            case "ink-dim": value = InkDim; return true;
            case "ink-muted": value = InkMuted; return true;
            case "key": value = Key; return true;
            case "select": value = Select; return true;
            case "ready": value = Ready; return true;
            case "caution": value = Caution; return true;
            case "effort": value = Effort; return true;
            case "danger": value = Danger; return true;
            case "info": value = Info; return true;
            case "inert": value = Inert; return true;
            case "friendly": value = RoleFriendly; return true;
            case "hostile": value = RoleHostile; return true;
            default: value = default; return false;
        }
    }

    public static AvPalette FromSheet(
        AvStyleSheet sheet,
        Rgba accent, Rgba friendly, Rgba warning, Rgba alert, Rgba hostile, Rgba neutral, Rgba selected)
    {
        Rgba Role(string name, Rgba fallback)
        {
            if (sheet == null) return fallback;
            AvPaint p = sheet.Paint(name, fallback);
            switch (p.Kind)
            {
                case AvColorRef.Fixed: return p.Value;
                case AvColorRef.Accent: return accent.WithAlpha(p.Alpha);
                case AvColorRef.Friendly: return friendly.WithAlpha(p.Alpha);
                case AvColorRef.Warning: return warning.WithAlpha(p.Alpha);
                case AvColorRef.Alert: return alert.WithAlpha(p.Alpha);
                case AvColorRef.Hostile: return hostile.WithAlpha(p.Alpha);
                case AvColorRef.Neutral: return neutral.WithAlpha(p.Alpha);
                case AvColorRef.Selected: return selected.WithAlpha(p.Alpha);
                default: return fallback;
            }
        }

        return new AvPalette(
            ground: Role("ground", AvTokens.Ground),
            surface: Role("surface", AvTokens.Surface),
            surfaceRaised: Role("surface-raised", AvTokens.SurfaceRaised),
            surfaceInert: Role("surface-inert", AvTokens.SurfaceInert),
            surfaceSunken: Role("surface-sunken", AvTokens.Ground),
            hairline: Role("hairline", AvTokens.Hairline),
            frame: Role("frame", AvTokens.Frame),
            ink: Role("ink", AvTokens.TextPrimary),
            inkDim: Role("ink-dim", AvTokens.TextDim),
            inkMuted: Role("ink-muted", AvTokens.TextMuted),
            key: Role("key", AvTokens.RailInfo),
            select: Role("select", accent),
            ready: Role("ready", accent),
            caution: Role("caution", warning),
            effort: Role("effort", warning),
            danger: Role("danger", alert),
            info: Role("info", AvTokens.RailInfo),
            inert: Role("inert", AvTokens.RailInert),
            roleFriendly: Role("friendly", friendly),
            roleHostile: Role("hostile", hostile),
            accent: accent,
            friendly: friendly,
            warning: warning,
            alert: alert,
            hostile: hostile,
            neutral: neutral,
            selected: selected);
    }

    public static AvPalette FromCustom(
        float keyHue, float glassHue, float glassTint,
        Rgba accent, Rgba friendly, Rgba warning, Rgba alert, Rgba hostile, Rgba neutral, Rgba selected)
    {
        float t = glassTint < 0f ? 0f : glassTint > 1f ? 1f : glassTint;
        Rgba ground = AvThemes.Hsv(glassHue, 0.70f * t, 0.060f).WithAlpha(0xfb / 255f);
        Rgba surface = AvThemes.Hsv(glassHue, 0.62f * t, 0.130f).WithAlpha(0xfa / 255f);
        Rgba raisedOpaque = AvThemes.Hsv(glassHue, 0.56f * t, 0.19f);
        Rgba raised = raisedOpaque.WithAlpha(0xfa / 255f);
        Rgba inertSurface = AvThemes.Hsv(glassHue, 0.66f * t, 0.095f).WithAlpha(0xf5 / 255f);
        Rgba sunken = AvThemes.Hsv(glassHue, 0.70f * t, 0.070f).WithAlpha(0xf8 / 255f);
        Rgba hairline = AvThemes.Hsv(glassHue, 0.40f * t, 0.42f).WithAlpha(0x90 / 255f);
        Rgba frame = AvThemes.CustomFrame(glassHue, t, raisedOpaque).WithAlpha(0xe8 / 255f);
        Rgba ink = AvThemes.Lift(AvThemes.Hsv(keyHue, 0.04f, 0.96f), raisedOpaque);
        Rgba inkDim = AvThemes.Lift(AvThemes.Hsv(glassHue, 0.14f * t, 0.78f), raisedOpaque);
        Rgba inkMuted = AvThemes.Lift(AvThemes.Hsv(glassHue, 0.18f * t, 0.66f), raisedOpaque);
        Rgba key = AvThemes.Lift(AvThemes.Hsv(keyHue, 0.62f, 0.95f), raisedOpaque);
        Rgba ready = AvThemes.CustomReady(keyHue, raisedOpaque);
        Rgba info = AvThemes.Lift(AvThemes.Hsv(keyHue, 0.36f, 1f), raisedOpaque);
        Rgba caution = new Rgba(0xF5 / 255f, 0xBA / 255f, 0x56 / 255f, 1f);
        Rgba danger = new Rgba(0xFF / 255f, 0x69 / 255f, 0x5B / 255f, 1f);
        Rgba inertRole = AvThemes.Hsv(glassHue, 0.40f * t, 0.33f).WithAlpha(0xa6 / 255f);

        return new AvPalette(
            ground: ground,
            surface: surface,
            surfaceRaised: raised,
            surfaceInert: inertSurface,
            surfaceSunken: sunken,
            hairline: hairline,
            frame: frame,
            ink: ink,
            inkDim: inkDim,
            inkMuted: inkMuted,
            key: key,
            select: key,
            ready: ready,
            caution: caution,
            effort: caution,
            danger: danger,
            info: info,
            inert: inertRole,
            roleFriendly: friendly,
            roleHostile: hostile,
            accent: accent,
            friendly: friendly,
            warning: warning,
            alert: alert,
            hostile: hostile,
            neutral: neutral,
            selected: selected);
    }
}
