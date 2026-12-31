using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>
/// The displays of a cockpit: one component, one clock, one standard. <see cref="Install"/> is all an aircraft calls; what it shows comes
/// from its <see cref="CockpitGlassSpec"/>, its own values from its <see cref="ICockpitGlassFeed"/>. It runs only for the player who sits in it.
/// </summary>
internal sealed class CockpitGlass : MonoBehaviour
{
    private sealed class Screen
    {
        public CockpitGlassScreen Spec;
        public Transform Pane;
        public Canvas Canvas;
        public GlassSurface Surface;
        public Vector2 Size; // in units
        public string[] Codes;
        public int Page;
        public bool Blank, Due = true;
    }

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private UnitPart cockpitPart;
    [SerializeField] private string key;
    [SerializeField] private Transform[] panes;

    private CockpitGlassSpec spec;
    private Screen[] screens;
    private GlassData data;
    private ICockpitGlassFeed[] feeds;
    private BootTimeline clock;
    private readonly List<IEngine> engines = new List<IEngine>(GlassData.MaxEngines);
    private readonly List<UnitPart> parts = new List<UnitPart>(GlassData.MaxParts);
    private readonly List<string> partNames = new List<string>(GlassData.MaxParts);
    private readonly List<Vector2> partPlaces = new List<Vector2>(GlassData.MaxParts);
    private MaterialPropertyBlock dark;
    private int enginesSeen = -1, flightScreen = -1;
    private bool inAir; // the one boot of an aircraft that appeared in the air
    private Transform pilotEye;
    private float nextSlow, flickerUntil, fuelAt, fuelTime, burn, poweredFor;
    private bool seen, mounted, listening;

    /// <summary>Set by the module: the key that turns the page of the display the pilot looks at.</summary>
    internal static Func<KeyCode> PageKey;

    internal bool Operational => clock != null && clock.IsOperational;
    /// <summary>The boot waits for the pilot to take the seat.</summary>
    internal bool Waiting => !seen;
    internal BootFrameState Boot => clock != null ? clock.Current : default;
    internal float Seconds => clock != null ? clock.Seconds : 0f;
    internal GlassData Data => data;

    /// <summary>Set by an aircraft whose displays have lost their current while the ignition is still on.</summary>
    internal bool Cut;

    /// <summary>
    /// Set by an aircraft while somebody on foot can see its displays, without a pilot's view of the cockpit. In an aircraft that somebody else flies
    /// they show their pages at once, without a boot.
    /// </summary>
    internal bool Watched;

    /// <summary>
    /// Call once while the aircraft's prefab is built, after its screens have their place. nodes finds each screen of the spec by its name;
    /// a screen that is missing stays dark and is named in the log. A node without a mesh becomes a screen of the size the spec gives.
    /// </summary>
    internal static CockpitGlass Install(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes, string key)
    {
        CockpitGlassSpec found = CockpitGlassCatalog.Find(key);
        if (aircraft == null || found == null) throw new InvalidOperationException("No displays are described for " + key + " in CockpitGlassCatalog.");
        CockpitGlass glass = aircraft.GetComponent<CockpitGlass>();
        if (glass == null) glass = aircraft.gameObject.AddComponent<CockpitGlass>();
        glass.aircraft = aircraft;
        glass.cockpitPart = cockpitPart;
        glass.key = key;
        glass.panes = new Transform[found.Screens.Length];
        for (int i = 0; i < found.Screens.Length; i++)
        {
            foreach (string name in found.Screens[i].Node.Split('|'))
                if (glass.panes[i] == null && nodes.TryGetValue(name, out Transform pane) && pane != null) glass.panes[i] = pane;
            if (glass.panes[i] == null) Plugin.Logger?.LogWarning("[Displays] " + found.Designation + " has no screen " + found.Screens[i].Node);
        }
        return glass;
    }

    private void Start()
    {
        if (aircraft == null || Application.isBatchMode || GameManager.IsHeadless) { enabled = false; return; }
        spec = CockpitGlassCatalog.Find(key);
        if (spec == null || panes == null) { enabled = false; return; }
        clock = new BootTimeline(BootProfile.Standard);
        pilotEye = aircraft.cockpitViewPoint; // an aircraft may move the view to other places later
        var found = new List<ICockpitGlassFeed>(aircraft.GetComponentsInChildren<ICockpitGlassFeed>(true));
        if (cockpitPart != null)
            foreach (ICockpitGlassFeed feed in cockpitPart.GetComponentsInChildren<ICockpitGlassFeed>(true))
                if (!found.Contains(feed)) found.Add(feed);
        if (aircraft.cockpit != null && !ReferenceEquals(aircraft.cockpit, cockpitPart))
            foreach (ICockpitGlassFeed feed in aircraft.cockpit.GetComponentsInChildren<ICockpitGlassFeed>(true))
                if (!found.Contains(feed)) found.Add(feed);
        feeds = found.ToArray();
        data = new GlassData { Spec = spec, Pages = spec.MakePages() };
        dark = new MaterialPropertyBlock();
        // Whoever appears in the air flies at once, or sees the short boot once.
        inAir = spec.BootInAir;
        if (!inAir && (spec.Battery || aircraft.Ignition) && aircraft.speed > 20f) { clock.SkipToOperational(); seen = true; }
        for (int i = spec.Screens.Length - 1; i >= 0; i--) if (!spec.Screens[i].Tactical && spec.Screens[i].Pages[0] == "FLT") flightScreen = i;
        // The painted preview on the model's screens never shows in the game.
        dark.SetColor(ShaderIds.BaseColor, new Color(0.012f, 0.016f, 0.018f));
        dark.SetColor(ShaderIds.EmissionColor, Color.black);
        for (int i = 0; i < panes.Length && i < spec.Screens.Length; i++)
            if (panes[i] != null && !spec.Screens[i].Tactical && panes[i].TryGetComponent(out Renderer face)) face.SetPropertyBlock(dark);
        if (cockpitPart != null) { cockpitPart.onApplyDamage += OnHit; listening = true; }
    }

    private void OnDestroy()
    {
        if (listening && cockpitPart != null) cockpitPart.onApplyDamage -= OnHit;
    }

    private void OnHit(UnitPart.OnApplyDamage hit) => Disturb(0.4f);

    /// <summary>Makes the pictures blink: a hit, or a jammer that reaches the displays.</summary>
    internal void Disturb(float seconds) => flickerUntil = Mathf.Max(flickerUntil, Time.unscaledTime + seconds);

    private void LateUpdate()
    {
        if (aircraft == null || clock == null) return;
        bool own = GameManager.IsLocalAircraft(aircraft);
        if (!own && !Watched) { Show(false); return; }
        if (!own && !seen) clock.SkipToOperational();
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        bool inside = cam != null && (Watched || (CameraStateManager.cameraMode == CameraMode.cockpit && cam.followingUnit == aircraft));
        bool powered = !Cut && !aircraft.disabled && (spec.Battery || aircraft.Ignition) && (cockpitPart == null || !cockpitPart.IsDetached());

        // On the ground the boot waits for the pilot, so that it is there to be seen.
        if (inside) seen = true;
        float dt = Time.unscaledDeltaTime;
        poweredFor = powered ? poweredFor + dt : 0f;
        if (seen)
        {
            var telemetry = new BootTelemetry(powered, reducedMotion: AvMotion.ReducedMotion);
            BootSoundCue cue = clock.Step(inAir ? dt * (GlassBoot.End / GlassBoot.InAirSeconds) : dt, in telemetry);
            if (clock.IsOperational) inAir = false;
            if (inside && cue != BootSoundCue.None) AircraftBootSequence.PlayCue(cue);
        }
        if (!inside) { Show(false); return; }
        if (!mounted) Mount();
        if (clock.Phase == BootPhase.ColdDark) { Show(false); return; }

        Attitude();
        bool slow = Time.unscaledTime >= nextSlow;
        if (slow)
        {
            nextSlow = Time.unscaledTime + 1f / GlassRules.SlowHz;
            Sample();
        }
        if (clock.IsOperational) TurnPage(cam);
        Draw(slow, cam.mainCamera);
    }

    private void Show(bool on)
    {
        if (screens == null) return;
        for (int i = 0; i < screens.Length; i++)
        {
            Screen s = screens[i];
            // The game's own page needs a cover while the power is off; the other screens are dark glass by themselves.
            if (s != null && s.Canvas.enabled != on) s.Canvas.enabled = on;
        }
    }

    // ---- drawing ----

    private int nextScreen;
    private const int PerFrame = 3; // pages with new values in one frame: a cockpit of many screens spreads its work

    private void Draw(bool slow, Camera view)
    {
        Transform look = view != null ? view.transform : null;
        int drawn = 0;
        float gain = Mathf.Lerp(0.5f, 1f, AircraftCockpitUiKit.Daylight());
        bool flicker = Time.unscaledTime < flickerUntil && !AvMotion.ReducedMotion;
        if (flicker) gain *= 0.35f + 0.65f * BootMath.Hash01((uint)(Time.unscaledTime * 30f) * 2654435761u);
        bool hurt = cockpitPart != null && cockpitPart.hitPoints < 35f;
        bool moving = !clock.IsOperational;

        int start = nextScreen;
        for (int k = 0; k < screens.Length; k++)
        {
            int i = (start + k) % screens.Length;
            Screen s = screens[i];
            if (s == null) continue;
            GlassPainter g = s.Surface.Page, live = s.Surface.Live;
            s.Due |= slow || moving || flicker;
            // What lies behind the viewer keeps its last picture.
            if (look != null && clock.Phase != BootPhase.Shutdown && s.Canvas.enabled &&
                Vector3.Dot(look.forward, (s.Canvas.transform.position - look.position).normalized) < -0.1f) continue;
            if (clock.Phase == BootPhase.Shutdown)
            {
                Enable(s, true);
                g.Begin(s.Size.x, s.Size.y);
                live.Begin(s.Size.x, s.Size.y);
                g.Gain = gain;
                GlassBoot.DrawShutdown(g, clock.ShutdownProgress);
                s.Surface.ShowPage();
                s.Surface.ShowLive();
                continue;
            }

            float t = clock.IsOperational ? GlassBoot.End : clock.Seconds - GlassBoot.Delay(i, screens.Length);
            // The last one starts later but all end together.
            if (moving) t = Mathf.Lerp(t, clock.Seconds, Mathf.InverseLerp(GlassBoot.End - 1f, GlassBoot.End, clock.Seconds));
            if (inAir && i == flightScreen) t = GlassBoot.FlightInAir(clock.Seconds * (GlassBoot.InAirSeconds / GlassBoot.End));
            float page = GlassBoot.PageAlpha(t);
            if (s.Spec.Tactical)
            {
                // The game draws this one: the boot covers it and gives it free.
                bool cover = moving && page <= 0f;
                Enable(s, cover);
                if (!cover) continue;
            }
            else
            {
                // A shot-up panel loses its last display.
                s.Blank = hurt && i == screens.Length - 1 && screens.Length > 2;
                Enable(s, !s.Blank);
                if (s.Blank) continue;
            }

            if (page <= 0f)
            {
                g.Begin(s.Size.x, s.Size.y);
                live.Begin(s.Size.x, s.Size.y);
                g.Gain = live.Gain = gain;
                GlassBoot.Draw(g, data, t, i, s.Spec.Tactical ? "TACTICAL" : data.Find(s.Codes[s.Page]).Title);
                s.Surface.ShowPage();
                s.Surface.ShowLive();
                continue;
            }

            GlassPage show = data.Find(s.Codes[s.Page]);
            GlassRect area = GlassFrame.Area(s.Size.x, s.Size.y, s.Codes.Length);
            if (s.Due && (moving || flicker || drawn < PerFrame))
            {
                if (++drawn == PerFrame) nextScreen = (i + 1) % screens.Length; // the next frame goes on from here
                s.Due = false;
                g.Begin(s.Size.x, s.Size.y);
                g.Gain = gain;
                g.Alpha = page;
                GlassFrame.Draw(g, data, show, s.Codes);
                show.Draw(g, data, area);
                s.Surface.ShowPage();
            }
            live.Begin(s.Size.x, s.Size.y);
            live.Gain = gain;
            live.Alpha = page;
            show.DrawLive(live, data, area);
            s.Surface.ShowLive();
        }
    }

    private static void Enable(Screen s, bool on)
    {
        if (s.Canvas.enabled != on) s.Canvas.enabled = on;
    }

    /// <summary>
    /// Puts a page on a screen, for something the pilot has to see now, and says which one was there, to put it back afterwards. Once, when it
    /// begins: the pilot may turn away from it. Null while there is no such screen or page.
    /// </summary>
    internal string Show(string node, string code)
    {
        for (int i = 0; screens != null && i < screens.Length; i++)
        {
            Screen s = screens[i];
            if (s == null || s.Spec.Tactical || s.Spec.Node != node) continue;
            int page = Array.IndexOf(s.Codes, code);
            if (page < 0) return null;
            string before = s.Codes[s.Page];
            s.Page = page;
            s.Due = true;
            return before;
        }
        return null;
    }

    private void TurnPage(CameraStateManager cam)
    {
        KeyCode turn = PageKey != null ? PageKey() : KeyCode.None;
        if (turn == KeyCode.None || !Input.GetKeyDown(turn) || !AoaLimiterController.CanReadPilotInput(aircraft)) return;
        Camera view = cam.mainCamera;
        if (view == null) return;
        Screen best = null;
        float nearest = 0.80f; // within about 37 degrees of the middle of the view
        for (int i = 0; i < screens.Length; i++)
        {
            Screen s = screens[i];
            if (s == null || s.Spec.Tactical || s.Blank || s.Codes.Length < 2) continue;
            float facing = Vector3.Dot(view.transform.forward, (s.Canvas.transform.position - view.transform.position).normalized);
            if (facing > nearest) { nearest = facing; best = s; }
        }
        if (best == null) return;
        best.Page = (best.Page + 1) % best.Codes.Length;
        best.Due = true;
        nextSlow = 0f;
        AvUiSound.Play(AvUiCue.Press);
    }

    // ---- building ----

    private void Mount()
    {
        mounted = true;
        screens = new Screen[spec.Screens.Length];
        Transform eye = pilotEye;
        for (int i = 0; i < screens.Length; i++)
        {
            if (i >= panes.Length || panes[i] == null) continue;
            screens[i] = Build(spec.Screens[i], panes[i], eye != null ? eye.position : panes[i].position - aircraft.transform.forward);
        }
    }

    private Screen Build(CockpitGlassScreen wanted, Transform pane, Vector3 eye)
    {
        Vector3 centre = pane.position, away = pane.forward, up = pane.up;
        Vector2 size = new Vector2(wanted.WidthCm, wanted.HeightCm) * 0.01f;
        if (pane.TryGetComponent(out MeshFilter filter) && filter.sharedMesh != null && filter.sharedMesh.isReadable)
            Measure(pane, filter.sharedMesh, wanted.Chair, eye, ref centre, ref away, ref up, ref size);
        else if (!wanted.Chair && Vector3.Dot(away, eye - centre) > 0f) away = -away;

        if (wanted.Clear > 0f)
        {
            centre -= up * (size.y * wanted.Clear * 0.5f);
            size.y *= 1f - wanted.Clear;
        }
        float per = GlassRules.UnitsPerMetre(wanted.Chair ? wanted.DistanceCm * 0.01f : Vector3.Distance(eye, centre));
        var units = new Vector2(size.x * per, size.y * per);
        var go = new GameObject("Glass_" + wanted.Node, typeof(RectTransform), typeof(Canvas)) { layer = pane.gameObject.layer };
        var rt = (RectTransform)go.transform;
        rt.SetParent(pane, false);
        rt.sizeDelta = units;
        rt.position = centre - away * 0.0012f;
        rt.rotation = Quaternion.LookRotation(away, up);
        Vector3 k = pane.lossyScale;
        float scale = 1f / per / Mathf.Max(1e-4f, Mathf.Abs(k.x + k.y + k.z) / 3f);
        rt.localScale = new Vector3(scale, scale, scale);
        Canvas canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.pixelPerfect = false;
        canvas.sortingOrder = 2;
        canvas.enabled = false;
        var surface = new GlassSurface(rt, "Surface", go.layer);
        surface.Page.AccentColour = surface.Live.AccentColour = spec.Accent;
        surface.Prepare(wanted.Tactical ? 30 : 60);
        return new Screen { Spec = wanted, Pane = pane, Canvas = canvas, Surface = surface, Size = units, Codes = wanted.Pages };
    }

    /// <summary>The flat rectangle of a screen's mesh: its middle, the way the pilot looks at it, which way is up, its size in metres.</summary>
    private void Measure(Transform pane, Mesh mesh, bool chair, Vector3 eye, ref Vector3 centre, ref Vector3 away, ref Vector3 up, ref Vector2 size)
    {
        Vector3[] points = mesh.vertices;
        int[] faces = mesh.triangles;
        Vector3 normal = Vector3.zero;
        for (int i = 0; i + 2 < faces.Length; i += 3)
        {
            Vector3 a = pane.TransformPoint(points[faces[i]]), b = pane.TransformPoint(points[faces[i + 1]]), c = pane.TransformPoint(points[faces[i + 2]]);
            Vector3 n = Vector3.Cross(b - a, c - a);
            // Its front is where the pilot is, or, away from the pilot, where the model says.
            normal += !chair && Vector3.Dot(n, eye - a) < 0f ? -n : n;
        }
        if (normal.sqrMagnitude < 1e-12f) return;
        away = -normal.normalized;
        up = Vector3.ProjectOnPlane(aircraft.transform.up, away).normalized;
        Vector3 right = Vector3.Cross(up, away);
        Vector3 origin = pane.TransformPoint(points[0]);
        float x0 = 0f, x1 = 0f, y0 = 0f, y1 = 0f, near = 0f;
        for (int i = 1; i < points.Length; i++)
        {
            Vector3 p = pane.TransformPoint(points[i]) - origin;
            float x = Vector3.Dot(p, right), y = Vector3.Dot(p, up), z = Vector3.Dot(p, away);
            x0 = Mathf.Min(x0, x); x1 = Mathf.Max(x1, x);
            y0 = Mathf.Min(y0, y); y1 = Mathf.Max(y1, y);
            near = Mathf.Min(near, z);
        }
        size = new Vector2(x1 - x0, y1 - y0);
        centre = origin + right * ((x0 + x1) * 0.5f) + up * ((y0 + y1) * 0.5f) + away * near;
    }

    // ---- the aircraft's values ----

    private void Attitude()
    {
        Transform t = aircraft.transform;
        Vector3 up = t.InverseTransformDirection(Vector3.up);
        data.Pitch = Mathf.Asin(Mathf.Clamp(up.z, -1f, 1f)) * Mathf.Rad2Deg;
        data.Roll = -Mathf.Atan2(up.x, up.y) * Mathf.Rad2Deg;
        data.Heading = t.eulerAngles.y;
        Vector3 v = aircraft.rb != null ? t.InverseTransformDirection(aircraft.rb.linearVelocity) : Vector3.zero;
        data.PathValid = aircraft.speed > 15f && v.z > 1f;
        if (!data.PathValid) return;
        data.PathUp = Mathf.Atan2(v.y, v.z) * Mathf.Rad2Deg;
        data.PathRight = Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg;
    }

    private void Sample()
    {
        GlassData d = data;
        d.BeginSample();
        d.Imperial = PlayerSettings.unitSystem == PlayerSettings.UnitSystem.Imperial;
        d.Speed = aircraft.speed;
        d.Altitude = aircraft.GlobalPosition().y;
        d.Height = Mathf.Max(0f, aircraft.radarAlt);
        float sound = LevelInfo.GetSpeedOfSound(d.Altitude);
        d.Mach = sound > 1f ? d.Speed / sound : 0f;
        d.Climb = aircraft.rb != null ? aircraft.rb.linearVelocity.y : 0f;
        d.Alpha = AircraftReadout.AngleOfAttack(aircraft);
        d.Load = AircraftReadout.LoadFactor(aircraft);
        d.LoadLimit = AircraftReadout.GLimit(aircraft);
        ControlInputs input = aircraft.GetInputs();
        d.Throttle = input != null ? Mathf.Clamp01(input.throttle) : 0f;
        d.Gear = spec.NoGear ? GlassGear.None : aircraft.gearState == LandingGear.GearState.LockedExtended ? GlassGear.Down
            : aircraft.gearState == LandingGear.GearState.LockedRetracted ? GlassGear.Up : GlassGear.Moving;
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        d.MissionTime = level != null ? Mathf.Repeat(level.NetworktimeOfDay, 24f) * 3600f : float.NaN;
        string side = aircraft.NetworkHQ != null && aircraft.NetworkHQ.faction != null ? aircraft.NetworkHQ.faction.factionName : null;
        d.Faction = side == SideNames.Bdf ? (byte)0 : side == SideNames.Pala ? (byte)1 : (byte)2;

        Fuel(d);
        Engines(d);
        Stores(d);
        Parts(d);

        MissileWarning warning = aircraft.GetMissileWarningSystem();
        List<Missile> known = warning != null ? warning.knownMissiles : null;
        for (int i = 0; known != null && i < known.Count; i++)
        {
            Missile m = known[i];
            if (m == null || m.disabled) continue;
            Vector3 at = aircraft.transform.InverseTransformPoint(m.transform.position);
            Vector3 way = m.transform.position - aircraft.transform.position;
            float closing = m.rb != null && aircraft.rb != null ? Vector3.Dot(aircraft.rb.linearVelocity - m.rb.linearVelocity, way.normalized) : 0f;
            d.Threat(Mathf.Atan2(at.x, at.z) * Mathf.Rad2Deg, at.magnitude, closing > 30f ? at.magnitude / closing : float.NaN);
        }
        if (d.ThreatCount > 0) d.Alert(GlassLevel.Warning, "MISSILE");
        if (d.Fuel < 0.07f) d.Alert(GlassLevel.Warning, "FUEL");
        else if (d.Fuel < 0.15f) d.Alert(GlassLevel.Caution, "FUEL LOW");
        if (d.Load > d.LoadLimit) d.Alert(GlassLevel.Warning, "OVER G");
        if (!spec.Battery && d.Gear == GlassGear.Up && d.Height < 60f && d.Climb < -1.5f && d.Speed < 90f && d.Speed > 5f) d.Alert(GlassLevel.Caution, "GEAR UP");
        for (int i = 0; i < feeds.Length; i++) feeds[i].Feed(d);
    }

    private void Fuel(GlassData d)
    {
        d.Fuel = AircraftReadout.Fuel(aircraft);
        float now = Time.time;
        // How long it lasts at the present rate, measured over spans of four seconds.
        if (d.Fuel > fuelAt + 0.002f || now < fuelTime) { fuelAt = d.Fuel; fuelTime = now; burn = 0f; }
        else if (now - fuelTime >= 4f)
        {
            float rate = (fuelAt - d.Fuel) / (now - fuelTime);
            burn = burn <= 0f ? rate : Mathf.Lerp(burn, rate, 0.4f);
            fuelAt = d.Fuel;
            fuelTime = now;
        }
        d.Endurance = burn > 1e-7f ? d.Fuel / burn : float.NaN;
        if (d.Endurance > 359999f) d.Endurance = float.NaN;
    }

    private void Engines(GlassData d)
    {
        List<IEngine> all = aircraft.engineStates;
        if (all == null || spec.Battery) { d.EngineCount = 0; return; }
        if (all.Count != enginesSeen)
        {
            enginesSeen = all.Count;
            engines.Clear();
            // A rotor shaft counts as an engine in the game; beside the turbines that drive it, it is none.
            bool driven = false;
            for (int i = 0; i < all.Count; i++) driven |= Alive(all[i]) && !(all[i] is RotorShaft);
            // Numbered from left to right, the front one first.
            for (int i = 0; i < all.Count && engines.Count < GlassData.MaxEngines; i++)
            {
                if (driven && all[i] is RotorShaft) continue;
                int at = engines.Count;
                while (at > 0 && Before(all[i], engines[at - 1])) at--;
                engines.Insert(at, all[i]);
            }
        }
        d.EngineCount = engines.Count;
        for (int i = 0; i < engines.Count; i++)
        {
            IEngine e = engines[i];
            bool there = Alive(e);
            float rpm = there ? Mathf.Clamp01(e.GetRPMRatio()) : 0f;
            bool failed = !there || (rpm < 0.08f && poweredFor > 25f);
            d.Engines[i] = new GlassEngine { Rpm = rpm, Thrust = there ? Output(e) : 0f, Failed = failed };
            if (failed) d.Alert(GlassLevel.Warning, EngineOut[i]);
        }
    }

    /// <summary>An engine that was shot off is destroyed, which an interface does not show by itself.</summary>
    private static bool Alive(IEngine e) => e is UnityEngine.Object part && part != null;

    /// <summary>What an engine gives of what it can: power for one that drives a shaft, thrust for the others.</summary>
    private static float Output(IEngine e)
    {
        if (e is IPowerSource shaft && shaft.GetMaxPower() > 0f) return Mathf.Clamp01(shaft.GetPower() / shaft.GetMaxPower());
        float most = e.GetMaxThrust();
        return most > 0f ? Mathf.Clamp01(e.GetThrust() / most) : 0f;
    }

    private static readonly string[] EngineOut = { "ENG 1 OUT", "ENG 2 OUT", "ENG 3 OUT", "ENG 4 OUT", "ENG 5 OUT", "ENG 6 OUT", "ENG 7 OUT", "ENG 8 OUT" };

    private bool Before(IEngine a, IEngine b)
    {
        if (!Alive(a) || !Alive(b)) return false;
        Vector3 p = aircraft.transform.InverseTransformPoint(a.transform.position), q = aircraft.transform.InverseTransformPoint(b.transform.position);
        return Mathf.Abs(p.x - q.x) > 0.3f ? p.x < q.x : p.z > q.z + 0.1f;
    }

    private void Stores(GlassData d)
    {
        d.StoreCount = d.MarkCount = 0;
        float half = Mathf.Max(1f, spec.Outline.HalfSize);
        List<WeaponStation> stations = aircraft.weaponStations;
        WeaponStation current = aircraft.weaponManager != null ? aircraft.weaponManager.currentWeaponStation : null;
        for (int i = 0; stations != null && i < stations.Count && d.StoreCount < GlassData.MaxStores; i++)
        {
            WeaponStation station = stations[i];
            if (station == null || station.WeaponInfo == null) continue;
            CargoStationRead.ReadAmmo(station, out int count, out int full);
            for (int k = 0; station.Weapons != null && k < station.Weapons.Count && d.MarkCount < GlassData.MaxMarks; k++)
            {
                Weapon weapon = station.Weapons[k];
                if (weapon == null) continue;
                Vector3 at = aircraft.transform.InverseTransformPoint(weapon.transform.position);
                d.Marks[d.MarkCount++] = new GlassStorePlace { X = Mathf.Clamp(at.x / half, -1f, 1f), Y = Mathf.Clamp(at.z / half, -1f, 1f), Store = d.StoreCount };
            }
            d.Stores[d.StoreCount++] = new GlassStore { Name = GlassNames.Kept(station.WeaponInfo.shortName), Count = count, Full = full, Selected = station == current };
        }
        Countermeasure active = AircraftReadout.ActiveCountermeasure(aircraft);
        d.Countermeasure = null;
        d.CountermeasureCount = -1;
        CountermeasureManager manager = aircraft.countermeasureManager;
        if (active == null || manager == null) return;
        d.CountermeasureCount = active.ammo;
        if (manager.countermeasureStations != null && manager.activeIndex.HasValue && manager.activeIndex.Value < manager.countermeasureStations.Count)
            d.Countermeasure = GlassNames.Kept(manager.countermeasureStations[manager.activeIndex.Value].displayName);
    }

    private void Parts(GlassData d)
    {
        if (parts.Count == 0)
        {
            var all = aircraft.GetAllParts();
            float half = Mathf.Max(1f, spec.Outline.HalfSize);
            for (int i = 0; all != null && i < all.Count && parts.Count < GlassData.MaxParts; i++)
            {
                UnitPart part = all[i];
                if (part == null) continue;
                Vector3 p = aircraft.transform.InverseTransformPoint(part.transform.position);
                parts.Add(part);
                partNames.Add(PartName(part.name));
                partPlaces.Add(new Vector2(Mathf.Clamp(p.x / half, -1f, 1f), Mathf.Clamp(p.z / half, -1f, 1f)));
            }
        }
        d.PartCount = parts.Count;
        string lost = null;
        for (int i = 0; i < parts.Count; i++)
        {
            UnitPart part = parts[i];
            bool gone = part == null || part.IsDetached();
            d.Parts[i] = new GlassPart
            {
                X = partPlaces[i].x, Y = partPlaces[i].y, Name = partNames[i], Lost = gone, Health = gone ? 0f : Mathf.Clamp01(part.hitPoints / 100f),
            };
            if (gone) lost = partNames[i];
        }
        if (lost != null) d.Alert(GlassLevel.Caution, LostText(lost));
    }

    private static readonly Dictionary<string, string> LostTexts = new Dictionary<string, string>(StringComparer.Ordinal);

    private static string LostText(string part)
    {
        if (!LostTexts.TryGetValue(part, out string text)) LostTexts[part] = text = part + " LOST";
        return text;
    }

    private static string PartName(string node) => GlassNames.Part(node);
}
