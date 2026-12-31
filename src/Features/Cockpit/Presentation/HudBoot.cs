using System;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
using NuclearOption.PhysicalHUD;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>Empty helmet app that the game's start-up grows in place of a mod HUD block, so the block unfolds in the game's own clockwise order.</summary>
internal sealed class HudBootProxy : PhysicalHUDApp
{
    public override Type LegacyAppType => null;

    public override void Refresh() { }
}

/// <summary>
/// The mod HUD's start-up. On a cold start the blocks stay dark while the game holds its HUD for the throttle, then each one
/// unfolds when the game's loading screen reaches its proxy. Air starts and EMP recovery play the same unfold on their own.
/// </summary>
internal sealed class HudBoot
{
    // The loading screen captions each app "[NN/MM]" + its name, like the game's own.
    private static readonly string[] Names = { "TacCues", "TacStores", "TacSystems", "TacScope", "TacAirframe" };

    private readonly HudBootTimeline timeline = new HudBootTimeline();
    private readonly HudBootProxy[] proxies = new HudBootProxy[HudBootRules.Parts];
    private readonly float[] gameReveal = new float[HudBootRules.Parts];
    private PhysicalHUDAppManager manager;
    private PhysicalLoadingScreen loading;
    private Aircraft joinedFor;
    private float clock, joinedAt;
    private int steps;

    public bool SymbologyUp => timeline.SymbologyUp;

    public void Frame(in BoardOptions options)
    {
        // A spawn hitch must not run out the sweep's lead before the game's hold shows up.
        clock += Mathf.Min(Time.unscaledDeltaTime, 0.05f);
        CombatHUD combat = SceneSingleton<CombatHUD>.i;
        Aircraft aircraft = combat != null ? combat.aircraft : null;
        // Game time, like the game's own unfold, so a pause does not cut it short.
        bool running = loading != null && loading.gameObject.activeSelf && joinedFor == aircraft && Time.time - joinedAt < HudBootRules.GameLimitS;
        if (!running && loading != null) Release();
        for (int i = 0; i < gameReveal.Length; i++)
            gameReveal[i] = running && proxies[i] != null ? HudBootRules.RevealOfScale(proxies[i].transform.localScale.x) : -1f;
        timeline.Update(clock, options.Boot, aircraft != null ? aircraft.GetInstanceID() : 0, Present(options),
            !running && GameHoldsHud(), running, Time.time < VisorEvents.EmpUntil, gameReveal);
        Sound(aircraft);
    }

    // Each block that lands is one step up the scale, the last one the chord they make.
    private void Sound(Aircraft aircraft)
    {
        if (aircraft == null || timeline.Mode == HudBootMode.Dark) steps = 0;
        else if (timeline.Landed != 0) VisorSound.Play(VisorClip.Boot, Mathf.Min(steps++, HudBootRules.Parts - 1));
        // The chord's own clip waits for the last step.
        if (steps == 0 || timeline.Mode != HudBootMode.Live) return;
        steps = 0;
        VisorSound.Play(VisorClip.Online);
    }

    public BoardLook Look()
    {
        BoardLook look = BoardLook.Rest;
        look.Cue = timeline.Alpha(HudBootPart.Cues, clock);
        look.Stores = timeline.Alpha(HudBootPart.Stores, clock);
        look.Shell = timeline.Alpha(HudBootPart.Systems, clock);
        look.Page = look.Wing = timeline.Alpha(HudBootPart.Scope, clock);
        look.Airframe = timeline.Alpha(HudBootPart.Airframe, clock);
        look.CueFly = timeline.Reveal(HudBootPart.Cues);
        if (AvMotion.ReducedMotion) return look;
        look.CueDraw = timeline.Drawn(HudBootPart.Cues, clock);
        look.StoresDraw = timeline.Drawn(HudBootPart.Stores, clock);
        look.ShellDraw = timeline.Drawn(HudBootPart.Systems, clock);
        look.PageDraw = timeline.Drawn(HudBootPart.Scope, clock);
        look.AirframeDraw = timeline.Drawn(HudBootPart.Airframe, clock);
        return look;
    }

    public float LampAge() => timeline.LampAge(clock);

    /// <summary>Called as the game's loading screen starts its app unfold: adds one proxy per mod block to the game's app list.</summary>
    public void Join(PhysicalLoadingScreen screen, in BoardOptions options)
    {
        Release();
        int present = Present(options);
        PhysicalHUDAppManager appManager = SceneSingleton<PhysicalHUDAppManager>.i;
        PhysicalHUDRoot hud = SceneSingleton<PhysicalHUDRoot>.i;
        CameraStateManager cams = SceneSingleton<CameraStateManager>.i;
        CombatHUD combat = SceneSingleton<CombatHUD>.i;
        if (!options.Boot || present == 0 || screen == null || appManager == null || appManager.apps == null || hud == null ||
            hud.HMDCenter == null || cams == null || cams.mainCamera == null || combat == null) return;

        // The game orders apps by their clockwise angle around the helmet centre, so each proxy stands where its block shows on screen.
        Camera cam = cams.mainCamera;
        float depth = Mathf.Max(cam.WorldToScreenPoint(hud.HMDCenter.position).z, 1f);
        PhysicalHUDApp[] apps = appManager.apps;
        int count = 0;
        for (int i = 0; i < proxies.Length; i++) count += present >> i & 1;
        var grown = new PhysicalHUDApp[apps.Length + count];
        Array.Copy(apps, grown, apps.Length);
        int next = apps.Length;
        for (int i = 0; i < proxies.Length; i++)
        {
            if ((present >> i & 1) == 0) continue;
            var go = new GameObject(Names[i]);
            go.transform.SetParent(appManager.transform, false);
            go.transform.position = cam.ScreenToWorldPoint(ScreenPoint((HudBootPart)i, depth));
            grown[next++] = proxies[i] = go.AddComponent<HudBootProxy>();
        }
        appManager.apps = grown;
        manager = appManager;
        loading = screen;
        joinedFor = combat.aircraft;
        joinedAt = Time.time;
    }

    /// <summary>
    /// Takes the proxies back out of the game's app list. Their objects stay, inert, under the app manager and go with it
    /// (one manager per aircraft): an unfold still running holds them, and destroying one would break it.
    /// </summary>
    public void Release()
    {
        PhysicalHUDApp[] apps = manager != null ? manager.apps : null;
        if (apps != null)
        {
            int keep = 0;
            for (int i = 0; i < apps.Length; i++) if (!(apps[i] is HudBootProxy)) keep++;
            if (keep != apps.Length)
            {
                var kept = new PhysicalHUDApp[keep];
                for (int i = 0, k = 0; i < apps.Length; i++) if (!(apps[i] is HudBootProxy)) kept[k++] = apps[i];
                manager.apps = kept;
            }
        }
        Array.Clear(proxies, 0, proxies.Length);
        manager = null;
        loading = null;
        joinedFor = null;
    }

    public void Reset()
    {
        Release();
        timeline.Reset();
    }

    // BootHandler hides the helmet HUD until the first throttle input, but only in the physical HUD with a loading screen to play.
    private static bool GameHoldsHud()
    {
        if (!BootHandler.IsBooting) return false;
        HUDModeManager mode = SceneSingleton<HUDModeManager>.i;
        PhysicalHUDRoot hud = SceneSingleton<PhysicalHUDRoot>.i;
        PhysicalLoadingScreen screen = hud != null ? hud.LoadingScreen : null;
        return mode != null && mode.IsPhysical3D && screen != null && screen.gameObject.activeSelf;
    }

    private static int Present(in BoardOptions o)
    {
        int mask = 0;
        if (o.Corners) mask |= 1 << (int)HudBootPart.Cues;
        if (!o.Enabled) return mask;
        mask |= 1 << (int)HudBootPart.Systems;
        if (o.ShowStores) mask |= 1 << (int)HudBootPart.Stores;
        if (o.ScopeMode != BoardScopeMode.Off) mask |= 1 << (int)HudBootPart.Scope;
        if (o.ShowSystems) mask |= 1 << (int)HudBootPart.Airframe;
        return mask;
    }

    private static Vector3 ScreenPoint(HudBootPart part, float depth)
    {
        HudPlan plan = HudGlass.Plan;
        ZoneRect r = part switch
        {
            HudBootPart.Cues => plan.Log,
            HudBootPart.Stores => new ZoneRect(plan.Bar.X, plan.Bar.Y, plan.Bar.W * 0.5f, plan.Bar.H),
            HudBootPart.Systems => new ZoneRect(plan.Bar.MidX, plan.Bar.Y, plan.Bar.W * 0.5f, plan.Bar.H),
            HudBootPart.Airframe => plan.Airframe(false),
            _ => new ZoneRect(plan.Column.X, plan.Column.Y, plan.Column.W, HudZones.ThreatH * plan.ColumnK),
        };
        float px = Screen.height / HudGlass.Height;
        return new Vector3(r.MidX * px, Screen.height - r.MidY * px, depth);
    }
}

/// <summary>Brightness of the blocks while the instruments start up, and how far each group has unfolded.</summary>
internal struct BoardLook
{
    public float Stores, Shell, Page, Wing, Airframe, Cue, All;

    /// <summary>How far the start-up of the left column and the compass marks has come (1 = done).</summary>
    public float CueFly;

    /// <summary>How much of its lines and words each group has drawn (1 = all).</summary>
    public float CueDraw, StoresDraw, ShellDraw, PageDraw, AirframeDraw;

    public bool Drawing => CueDraw < 1f || StoresDraw < 1f || ShellDraw < 1f || PageDraw < 1f || AirframeDraw < 1f;

    public static BoardLook Rest => new BoardLook { Stores = 1f, Shell = 1f, Page = 1f, Wing = 1f, Airframe = 1f, Cue = 1f, All = 1f, CueFly = 1f, CueDraw = 1f, StoresDraw = 1f, ShellDraw = 1f, PageDraw = 1f, AirframeDraw = 1f };
}
