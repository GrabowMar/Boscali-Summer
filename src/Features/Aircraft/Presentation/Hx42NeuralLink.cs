using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>
/// The pilot's link to the HX-42 (nomodkit aircraft/hx42/art/COFFIN.md). Steps the link sequence, feeds the cockpit shaders
/// (Boscali/HX42/Coffin*) their globals once a frame, wears the link cuffs on the body's wrists, keeps the hologram of the
/// aircraft over the projector, and shows the airframe's hairlines and nerve to the main camera while the pilot sits inside
/// (the cockpit camera only reaches 5 m).
/// </summary>
[DefaultExecutionOrder(210)]
internal sealed class Hx42NeuralLink : MonoBehaviour
{
    private const float HoloScale = 1f / 140f, HoloLift = .052f, ScanSeconds = .1f;

    private static readonly int LinkId = Shader.PropertyToID("_HxLink"), LossId = Shader.PropertyToID("_HxLoss"),
        ThreatId = Shader.PropertyToID("_HxThreat"), UpId = Shader.PropertyToID("_HxUp"), SideId = Shader.PropertyToID("_HxSide"),
        DownId = Shader.PropertyToID("_HxDown"), SunId = Shader.PropertyToID("_HxSunEye"), StripId = Shader.PropertyToID("_HxStrip"),
        PanelId = Shader.PropertyToID("_HxPanel"), AmberId = Shader.PropertyToID("_HxAmber"), FlowId = Shader.PropertyToID("_HxFlow"),
        BeamId = Shader.PropertyToID("_Beam"), HoloColorId = Shader.PropertyToID("_HoloColor"), HeartId = Shader.PropertyToID("_HxHeart"),
        HatchId = Shader.PropertyToID("_HxHatch"), FluidId = Shader.PropertyToID("_HxFluid"), DriftId = Shader.PropertyToID("_HxDrift"),
        NearId = Shader.PropertyToID("_HxNear");

    // The breathing fluid (COFFIN.md, "Fluid"): its surface rises from under the floor to over the crown, motes in it settle
    // along the felt g and ride the circulation aft from the iris to the core.
    private const float FluidLow = -.70f, FluidHigh = .42f, Absorb = .55f, SettleMps = .004f, CirculationMps = .012f;
    private const float MoteWrap = .20f * 8f;   // a whole number of coffin_cockpit.MOTE_CELL, so the shader's wrap stays put

    private static readonly Vector3[] SkyDirs = { Vector3.up, Vector3.right, Vector3.left, Vector3.forward, Vector3.back, Vector3.down };
    private static readonly Color[] SkyCols = new Color[6];
    private static readonly Color StormColour = new Color(.68f, .82f, 1f);

    // The cuffs were modelled on the fitted body's neutral forearms (hooks/Hx42PilotFit, reclined couch 12-21), axes in the cockpit frame.
    private static readonly Quaternion NeutralForearmL = Quaternion.LookRotation(new Vector3(.965f, .115f, .237f), new Vector3(-.260f, .272f, .927f));
    private static readonly Quaternion NeutralForearmR = Quaternion.LookRotation(new Vector3(.039f, .993f, .108f), new Vector3(-.075f, -.105f, .992f));

    private static Hx42NeuralLink seated;   // the cockpit the player sits in owns the globals

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private UnitPart cockpitPart;
    [SerializeField] private Hx42CoffinController coffin;
    [SerializeField] private Transform eye;
    [SerializeField] private Transform holoAnchor;
    [SerializeField] private Renderer[] airframeLines;
    [SerializeField] private Transform[] cuffTemplates;
    [SerializeField] private int cockpitLayer;
    [SerializeField] private Renderer fluidSheet, motes;

    private Hx42Propulsion propulsion;
    private Hx42Systems systems;
    private MissileWarning warning;
    private Hx42Link link;
    private bool begun, shown;
    private readonly Vector4[] loss = new Vector4[4], threat = new Vector4[4];
    private float shock, damageLoss, nextScan, sunSeen = 1f, nextSun, nextCuffTry, heartRate = 64f, heartBeat;
    private Vector3 shockDir = Vector3.forward, damageDir = Vector3.forward;
    private Vector3 drift, lastVel, feltAcc;
    private float stir;
    private bool velSeen;
    private readonly RaycastHit[] sunHits = new RaycastHit[8];
    private readonly Transform[] cuffs = new Transform[6];   // cuff and glow left, the same right, the chest harness and its glow

    private UnitPart[] parts;
    private Renderer[] partArt;
    private float[] partHp;
    private Vector3[] partDir;

    private Transform holoRoot;
    private Transform[] holoSrc, holoDst;
    private UnitPart[] holoPart;
    private MeshRenderer[] holoRen;
    private bool[] holoHurtNow;
    private Material holoMat, holoHurt, beamMat;
    private readonly Material[] wornMats = new Material[2];   // the harness and its glow, see-through near the eye
    private Mesh beamMesh;
    private Vector3 holoCentre;
    private Quaternion holoAttitude = Quaternion.identity;

    internal static Hx42NeuralLink Install(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes,
        Hx42CoffinController coffin, int cockpitLayer)
    {
        Hx42NeuralLink link = aircraft.gameObject.AddComponent<Hx42NeuralLink>();
        link.aircraft = aircraft;
        link.cockpitPart = cockpitPart;
        link.coffin = coffin;
        link.cockpitLayer = cockpitLayer;
        link.eye = Node(nodes, "CamPoint");
        link.holoAnchor = Node(nodes, "HoloAnchor");
        var lines = new List<Renderer>(2);
        foreach (string name in new[] { "Link_Hull", "Link_Nerve" })
        {
            Transform t = Node(nodes, name);
            Renderer r = t != null ? t.GetComponent<Renderer>() : null;
            if (r == null) continue;
            r.gameObject.layer = cockpitPart.gameObject.layer;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.enabled = false;   // first person only, and kept out of the exterior list the game toggles
            lines.Add(r);
        }
        link.airframeLines = lines.ToArray();
        link.fluidSheet = HideInCockpit(Node(nodes, "Coffin_Fluid"), cockpitLayer);
        link.motes = HideInCockpit(Node(nodes, "Coffin_Motes"), cockpitLayer);
        link.cuffTemplates = new[] { Node(nodes, "LinkCuff_L"), Node(nodes, "LinkCuffGlow_L"), Node(nodes, "LinkCuff_R"), Node(nodes, "LinkCuffGlow_R"),
            Node(nodes, "Coffin_Harness"), Node(nodes, "Coffin_HarnessGlow") };
        foreach (Transform t in link.cuffTemplates)
        {
            if (t == null) continue;
            if (t.TryGetComponent(out Renderer r)) r.enabled = false;
            t.gameObject.SetActive(false);
        }
        return link;
    }

    private static Transform Node(Dictionary<string, Transform> nodes, string name) =>
        nodes != null && nodes.TryGetValue(name, out Transform t) && t != null ? t : null;

    /// <summary>A first-person-only renderer the link shows itself: on the cockpit layer, off until the pilot is inside.</summary>
    private static Renderer HideInCockpit(Transform t, int layer)
    {
        Renderer r = t != null ? t.GetComponent<Renderer>() : null;
        if (r == null) return null;
        r.gameObject.layer = layer;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.enabled = false;
        return r;
    }

    /// <summary>Grows a renderer's bounds by what its shader moves it (the fluid's surface rises and falls, the motes drift a
    /// cell), so it is not culled; per spawned copy, as the prefab's override does not survive Instantiate.</summary>
    private static void Grow(Renderer r, float by)
    {
        if (r == null) return;
        Bounds b = r.localBounds;
        b.Expand(by * 2f);
        r.localBounds = b;
    }

    private void Start()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        propulsion = GetComponent<Hx42Propulsion>();
        Grow(fluidSheet, 1.5f);
        Grow(motes, .25f);
        systems = GetComponent<Hx42Systems>();
        warning = GetComponent<MissileWarning>();
        BindParts();
        if (!Application.isBatchMode && !GameManager.IsHeadless) BuildHologram();
    }

    private void OnDestroy()
    {
        if (seated == this) seated = null;
        for (int i = 0; i < cuffs.Length; i++)
            if (cuffs[i] != null) Destroy(cuffs[i].gameObject);
        if (holoMat != null) Destroy(holoMat);
        if (holoHurt != null) Destroy(holoHurt);
        if (beamMat != null) Destroy(beamMat);
        if (beamMesh != null) Destroy(beamMesh);
        foreach (Material m in wornMats)
            if (m != null) Destroy(m);
    }

    private void LateUpdate()
    {
        if (aircraft == null || coffin == null) return;
        float dt = Time.deltaTime, t = Time.time;
        bool alive = !aircraft.disabled && (cockpitPart == null || !cockpitPart.IsDetached()) && PilotAboard();
        float lid = propulsion != null ? propulsion.CoffinLid01 : 0f, fill = propulsion != null ? propulsion.CapsuleFill01 : 1f;
        if (!begun)
        {
            begun = true;
            if (aircraft.Ignition && aircraft.speed > 30f) link = Hx42LinkDomain.Engaged();   // spawned flying
        }
        link = Hx42LinkDomain.Step(link, alive, aircraft.Ignition, lid, fill, dt);

        bool inside = coffin.IsInsideView && GameManager.IsLocalAircraft(aircraft);
        if (inside) seated = this;
        else if (seated == this) seated = null;
        bool feeds = inside || (seated == null && coffin.OpenCanopyProxyActive);
        ShowFirstPerson(inside && alive);
        Show(fluidSheet, inside && fill > 0f && fill < 1f);
        Show(motes, inside && alive && fill > 0f);
        if (!feeds)
        {
            velSeen = false;   // the felt g starts afresh when feeding resumes
            return;
        }

        if (Time.time >= nextScan)
        {
            nextScan = Time.time + ScanSeconds;
            ScanParts();
        }
        if (inside)
        {
            UpdateHologram(dt);
            WearCuffs();
        }
        Feed(alive, lid, t, dt);
        FeedFluid(fill, dt);
    }

    private static void Show(Renderer r, bool show)
    {
        if (r != null && r.enabled != show) r.enabled = show;
    }

    private void FeedFluid(float fill, float dt)
    {
        float h = fill >= 1f ? 1e4f : fill <= 0f ? -1e4f : Mathf.Lerp(FluidLow, FluidHigh, fill);   // full: wet whatever the attitude
        float surface = (eye != null ? eye.position.y : aircraft.transform.position.y) + h;
        stir = Mathf.MoveTowards(stir, fill > 0f && fill < 1f ? 1f : 0f, dt / 1.5f);
        float petals = propulsion != null ? propulsion.CanopyOpen01 : 0f;
        Shader.SetGlobalVector(HatchId, new Vector4(petals, propulsion != null ? propulsion.CoffinLid01 : 0f, fill, stir));
        Shader.SetGlobalVector(FluidId, new Vector4(surface, Absorb * (1f - .85f * link.Front), 0f, 0f));

        // the motes sink along the g the pilot feels and ride the circulation aft
        Vector3 vel = aircraft.rb != null ? aircraft.rb.linearVelocity : Vector3.zero;
        if (!velSeen || dt <= 1e-4f) { lastVel = vel; velSeen = true; }
        Vector3 acc = dt > 1e-4f ? Vector3.ClampMagnitude((vel - lastVel) / dt, 150f) : Vector3.zero;
        lastVel = vel;
        feltAcc = Vector3.Lerp(feltAcc, acc, 1f - Mathf.Exp(-dt / .3f));
        Vector3 g = Quaternion.Inverse(aircraft.transform.rotation) * ((Physics.gravity - feltAcc) / 9.81f);
        drift += (g * SettleMps + new Vector3(0f, 0f, -CirculationMps)) * dt;
        drift = new Vector3(Mathf.Repeat(drift.x, MoteWrap), Mathf.Repeat(drift.y, MoteWrap), Mathf.Repeat(drift.z, MoteWrap));
        Shader.SetGlobalVector(DriftId, new Vector4(drift.x, drift.y, drift.z, fill > 0f ? 1f - .8f * link.Front : 0f));
    }

    private bool PilotAboard()
    {
        Pilot p = aircraft.pilots != null && aircraft.pilots.Length > 0 ? aircraft.pilots[0] : null;
        return p == null || !p.ejected;
    }

    private void ShowFirstPerson(bool show)
    {
        bool lines = show && link.Front > 0f;
        for (int i = 0; i < airframeLines.Length; i++)
            if (airframeLines[i] != null && airframeLines[i].enabled != lines) airframeLines[i].enabled = lines;
        if (show == shown) return;
        shown = show;
        if (holoRoot != null) holoRoot.gameObject.SetActive(show);
        if (!show)
            for (int i = 0; i < cuffs.Length; i++)
                if (cuffs[i] != null) cuffs[i].gameObject.SetActive(false);
    }

    // ---------------------------------------------------------------- the shaders' world
    private void Feed(bool alive, float lid, float t, float dt)
    {
        Quaternion toEye = Quaternion.Inverse(aircraft.transform.rotation);
        float day = Hx42CockpitNightLights.Daylight();
        bool goggles = GameAccess.TryGetNightVisionState(out _, out bool nvg) && nvg;
        float dim = goggles ? .22f : 1f;

        // sky light round the aircraft, as every lit surface in the scene gets it
        RenderSettings.ambientProbe.Evaluate(SkyDirs, SkyCols);
        Color up = SkyCols[0], side = (SkyCols[1] + SkyCols[2] + SkyCols[3] + SkyCols[4]) * .25f, down = SkyCols[5];
        float burst = ExplosionFlash.Sample(t, out _, out Color burstColour);
        Color flash = burstColour * burst * 1.4f;
        Vector4 storm = WeatherState.StormFlash;
        if (storm.w > .01f && Datum.origin != null && eye != null)
        {
            Vector3 at = new GlobalPosition(storm.x, storm.y, storm.z).ToLocalPosition();
            flash += StormColour * CockpitLights.StormBounceLevel(Vector3.Distance(at, eye.position), storm.w);
        }
        Shader.SetGlobalVector(UpId, (Vector4)(up + flash * .6f) * dim);
        Shader.SetGlobalVector(SideId, (Vector4)(side + flash) * dim);
        Shader.SetGlobalVector(DownId, (Vector4)(down + flash * .4f) * dim);

        // the sun, and whether anything stands between it and the cockpit
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        Light sun = level != null ? level.sun : null;
        Vector3 toSun = sun != null ? -sun.transform.forward : Vector3.up;
        if (Time.time >= nextSun && eye != null)
        {
            nextSun = Time.time + .2f;
            sunSeen = SunBlocked(eye.position, toSun) ? 0f : 1f;
        }
        float sunUp = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-.03f, .10f, toSun.y));
        float sunNow = Mathf.MoveTowards(Shader.GetGlobalVector(SunId).w, sunUp * sunSeen, dt * 4f);
        Vector3 sunEye = toEye * toSun;
        Shader.SetGlobalVector(SunId, new Vector4(sunEye.x, sunEye.y, sunEye.z, sunNow));

        // where the link is failing: jamming wanders round the sphere, damage holds its bearing, a hit tears for a moment
        float jam = coffin.JammingIntensity;
        for (int k = 0; k < 2; k++)
        {
            float w = jam >= Hx42Domain.EwDegradedThreshold ? jam * (.55f + .45f * Mathf.PerlinNoise(t * 2.3f, k * 1.7f)) : 0f;
            Vector3 d = Quaternion.Euler((Mathf.PerlinNoise(k * 3.1f, t * .17f) - .5f) * 100f, Mathf.PerlinNoise(t * .21f, k * 7.3f) * 720f, 0f) * Vector3.forward;
            loss[k] = new Vector4(d.x, d.y, d.z, w);
        }
        shock = Mathf.MoveTowards(shock, 0f, dt / .6f);
        loss[2] = new Vector4(damageDir.x, damageDir.y, damageDir.z, alive ? damageLoss : 0f);
        loss[3] = new Vector4(shockDir.x, shockDir.y, shockDir.z, alive ? shock : 0f);
        Shader.SetGlobalVectorArray(LossId, loss);

        float near = alive ? GatherThreats() : 0f;
        Shader.SetGlobalVectorArray(ThreatId, threat);
        float alarm = near > .15f ? near * (.55f + .45f * Mathf.Sin(t * Mathf.Lerp(5f, 16f, near))) : 0f;

        // the pilot's pulse in the nerve lines: it climbs and settles over seconds, and stops with the pilot
        Pilot pilot = aircraft.pilots != null && aircraft.pilots.Length > 0 ? aircraft.pilots[0] : null;
        heartRate = Mathf.MoveTowards(heartRate, Hx42LinkDomain.HeartRate(pilot != null ? pilot.gForce : 1f, near, jam), dt * 12f);
        heartBeat = Mathf.Repeat(heartBeat + dt * heartRate / 60f, 512f);
        Shader.SetGlobalVector(HeartId, new Vector4(heartBeat, heartRate / 60f, alive ? 1f : 0f, 0f));

        // the capsule's own light: strips on the battery when parked, full on ship's power, mood from what the airframe is doing
        int mode = CockpitState.Lighting.Mode;
        float lights = (mode == 0 ? .3f : mode == 2 ? 1.35f : 1f) * dim * (alive ? Mathf.Lerp(.3f, 1f, link.Wake) : 0f);
        float night = Mathf.Lerp(.42f, 1f, day);
        Hx42CockpitMood mood = Hx42Domain.EvaluateCockpitMood(jam, systems != null && systems.ShieldFiring,
            propulsion != null && propulsion.HerbstActive, propulsion != null ? propulsion.PlasmaAfc01 : 0f);
        Color strip = mood == Hx42CockpitMood.PlasmaViolet ? new Color(.55f, .42f, 1f)
            : mood == Hx42CockpitMood.CombatRuby ? new Color(1f, .36f, .24f) : new Color(.36f, .82f, 1f);
        Shader.SetGlobalVector(StripId, new Vector4(strip.r, strip.g, strip.b, 0f) * (lights * night) + new Vector4(0f, 0f, 0f, alarm));
        float panels = link.Wake * dim * (alive ? 1f : 0f);
        Shader.SetGlobalVector(PanelId, new Vector4(.30f * panels * night, .62f * panels * night, .82f * panels * night, .85f * panels));
        // the link going out flashes the alarm, unless the capsule is dumping: that is the pilot getting out
        bool dumping = propulsion != null && propulsion.CapsuleFill01 < 1f;
        Shader.SetGlobalVector(AmberId, new Vector4(.55f * lights * night, .29f * lights * night, .08f * lights * night, dumping ? Mathf.Abs(link.Flash) : link.Flash));

        ControlInputs inputs = aircraft.GetInputs();
        float thrust = alive && aircraft.Ignition && inputs != null ? Mathf.Clamp01(inputs.throttle) : 0f;
        bool burner = propulsion != null && propulsion.AfterburnerActive;
        Shader.SetGlobalVector(FlowId, new Vector4(thrust, burner ? 1f : 0f, .5f + 1.2f * thrust, (.7f + .6f * thrust) * dim));
        Shader.SetGlobalVector(LinkId, new Vector4(link.Front, link.Wake, lid, Mathf.Repeat(t, 600f)));
    }

    private bool SunBlocked(Vector3 from, Vector3 toSun)
    {
        int n = Physics.RaycastNonAlloc(from + toSun * 2f, toSun, sunHits, 3000f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            Collider c = sunHits[i].collider;
            if (c != null && AircraftParts.OwnerOf(c) != aircraft) return true;
        }
        return false;
    }

    private float GatherThreats()
    {
        for (int i = 0; i < threat.Length; i++) threat[i] = Vector4.zero;
        List<Missile> known = warning != null ? warning.knownMissiles : null;
        if (known == null || eye == null) return 0f;
        Vector3 mine = aircraft.rb != null ? aircraft.rb.linearVelocity : Vector3.zero;
        float most = 0f;
        for (int i = 0; i < known.Count; i++)
        {
            Missile m = known[i];
            if (m == null || m.disabled) continue;
            Vector3 to = m.transform.position - eye.position;
            float range = to.magnitude;
            if (range < 1f) continue;
            Vector3 dir = to / range;
            Vector3 theirs = m.rb != null ? m.rb.linearVelocity : Vector3.zero;
            float near = Hx42LinkDomain.ThreatCloseness(range, Vector3.Dot(theirs - mine, -dir));
            int slot = 0;   // keep the four nearest
            for (int k = 1; k < threat.Length; k++) if (threat[k].w < threat[slot].w) slot = k;
            if (near <= threat[slot].w) continue;
            threat[slot] = new Vector4(dir.x, dir.y, dir.z, near);
            most = Mathf.Max(most, near);
        }
        return most;
    }

    // ---------------------------------------------------------------- damage: sensors in the skin go with their part
    private void BindParts()
    {
        List<UnitPart> list = aircraft.partLookup;
        int n = list != null ? list.Count : 0;
        parts = new UnitPart[n];
        partArt = new Renderer[n];
        partHp = new float[n];
        partDir = new Vector3[n];
        for (int i = 0; i < n; i++)
        {
            UnitPart p = list[i];
            parts[i] = p;
            partHp[i] = p != null ? p.hitPoints : 100f;
            partDir[i] = Vector3.forward;
            if (p == null) continue;
            float best = 0f;
            foreach (MeshRenderer r in p.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (r == null || r.gameObject.layer == cockpitLayer || r.name.EndsWith("_LOD", StringComparison.Ordinal)) continue;
                float v = r.bounds.size.sqrMagnitude;
                if (v > best) { best = v; partArt[i] = r; }
            }
        }
    }

    private void ScanParts()
    {
        if (parts == null || eye == null) return;
        float worst = 0f;
        for (int i = 0; i < parts.Length; i++)
        {
            UnitPart p = parts[i];
            if (p == null) continue;
            bool gone = p.IsDetached();
            if (!gone)
            {
                Vector3 at = partArt[i] != null ? partArt[i].bounds.center : p.transform.position;
                Vector3 d = aircraft.transform.InverseTransformDirection(at - eye.position);
                if (d.sqrMagnitude > .01f) partDir[i] = d.normalized;
            }
            float hp = p.hitPoints;
            if (hp < partHp[i] - 1f)
            {
                float hit = Mathf.Clamp01(.3f + (partHp[i] - hp) / 40f);
                if (hit >= shock) { shock = hit; shockDir = partDir[i]; }
            }
            partHp[i] = hp;
            if (p == cockpitPart) continue;   // the cockpit's own hits tear the picture, they hold no bearing
            float l = Hx42LinkDomain.PartLoss(hp / 100f, gone);
            if (l > worst) { worst = l; damageDir = partDir[i]; }
        }
        damageLoss = worst;
        RefreshHologramDamage();
    }

    // ---------------------------------------------------------------- the link cuffs, worn on the body's forearms
    private void WearCuffs()
    {
        CockpitPilot pilot = CockpitPilot.Live;
        bool body = pilot != null && pilot.BodyActive;
        if (body && (cuffs[0] == null || cuffs[2] == null) && Time.unscaledTime >= nextCuffTry)
        {
            nextCuffTry = Time.unscaledTime + .5f;
            BindCuffs();
        }
        for (int i = 0; i < cuffs.Length; i++)
            if (cuffs[i] != null && cuffs[i].gameObject.activeSelf != body) cuffs[i].gameObject.SetActive(body);
    }

    private void BindCuffs()
    {
        Pilot p = aircraft.pilots != null && aircraft.pilots.Length > 0 ? aircraft.pilots[0] : null;
        if (p == null) return;
        Transform armL = null, handL = null, armR = null, handR = null, chest = null;
        bool inBody = false;
        foreach (Transform t in p.GetComponentsInChildren<Transform>(true))
        {
            if (t.name == "Boscali.CockpitPilot") inBody = true;
            if (!inBody && !InBody(t)) continue;
            switch (t.name)
            {
                case "forearm_L": armL = t; break;
                case "hand_L": handL = t; break;
                case "forearm_R": armR = t; break;
                case "hand_R": handR = t; break;
                case "chest": chest = t; break;
            }
        }
        for (int i = 0; i < cuffs.Length; i++)
        {
            Transform template = cuffTemplates != null && i < cuffTemplates.Length ? cuffTemplates[i] : null;
            if (i >= 4)
            {
                // shortcut: the harness is modelled on the fitted chest at rest and taken onto the bone where it hangs at bind
                // time, so a lean at that moment stays in it; bind it from the fitted neutral chest pose if that ever shows
                if (template == null || chest == null) continue;
                if (cuffs[i] != null) Destroy(cuffs[i].gameObject);
                cuffs[i] = Wear(template, chest, true);
                SeeThrough(cuffs[i], i - 4);
                continue;
            }
            bool left = i < 2;
            Transform arm = left ? armL : armR, hand = left ? handL : handR;
            if (template == null || arm == null || hand == null) continue;
            if (cuffs[i] != null) Destroy(cuffs[i].gameObject);
            Transform c = Wear(template, arm, false);
            c.localPosition = arm.InverseTransformPoint(hand.position);
            c.localRotation = Quaternion.Inverse(left ? NeutralForearmL : NeutralForearmR);
            Vector3 s = arm.lossyScale;
            c.localScale = new Vector3(1f / Mathf.Max(1e-4f, s.x), 1f / Mathf.Max(1e-4f, s.y), 1f / Mathf.Max(1e-4f, s.z));
            cuffs[i] = c;
        }
    }

    private Transform Wear(Transform template, Transform bone, bool keepWorld)
    {
        Transform c = Instantiate(template.gameObject, bone, keepWorld).transform;
        c.name = template.name + "_Worn";
        c.gameObject.layer = cockpitLayer;
        if (c.TryGetComponent(out Renderer r))
        {
            r.enabled = true;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
        }
        return c;
    }

    // What the pilot wears gives way close to the eye, so the shoulder bars do not wall off the screens: its own copy of the
    // material, drawn after the screens (they write no depth), so they show through it.
    private void SeeThrough(Transform worn, int k)
    {
        if (!worn.TryGetComponent(out Renderer r) || r.sharedMaterial == null) return;
        if (wornMats[k] == null)
        {
            wornMats[k] = new Material(r.sharedMaterial) { name = r.sharedMaterial.name + "_Worn", renderQueue = 3100 };
            wornMats[k].SetFloat(NearId, 1f);
        }
        r.sharedMaterial = wornMats[k];
    }

    private static bool InBody(Transform t)
    {
        for (; t != null; t = t.parent)
            if (t.name == "Boscali.CockpitPilot") return true;
        return false;
    }

    // ---------------------------------------------------------------- hologram: the aircraft as an outside-in attitude display
    private void BuildHologram()
    {
        Material source = Hx42Visuals.FindBundleMaterial("HX42_CoffinHolo");
        if (holoAnchor == null || source == null) return;
        holoMat = new Material(source) { name = "HX42_CoffinHolo_Live" };
        holoHurt = new Material(source) { name = "HX42_CoffinHolo_Hurt" };
        holoHurt.SetColor(HoloColorId, new Color(1.25f, .22f, .14f, 1f));
        beamMat = new Material(source) { name = "HX42_CoffinHolo_Beam" };
        beamMat.SetFloat(BeamId, 1f);

        var src = new List<Transform>(48);
        var bounds = new Bounds();
        bool any = false;
        foreach (MeshRenderer r in AircraftParts.Find<MeshRenderer>(aircraft))
        {
            string n = r.name;
            if (!n.EndsWith("_LOD", StringComparison.Ordinal) || !n.StartsWith("BS_HX42_", StringComparison.Ordinal) ||
                n.StartsWith("BS_HX42_ExtPylon_", StringComparison.Ordinal) || n.StartsWith("BS_HX42_Afterburner", StringComparison.Ordinal))
                continue;
            if (!r.TryGetComponent(out MeshFilter mf) || mf.sharedMesh == null) continue;
            src.Add(r.transform);
            Vector3 c = aircraft.transform.InverseTransformPoint(r.bounds.center);
            if (any) bounds.Encapsulate(c); else { bounds = new Bounds(c, Vector3.zero); any = true; }
        }
        if (src.Count == 0) return;
        holoCentre = bounds.center;

        holoRoot = new GameObject("Hx42Hologram") { layer = cockpitLayer }.transform;
        holoRoot.SetParent(holoAnchor, false);
        var model = new GameObject("Model") { layer = cockpitLayer }.transform;
        model.SetParent(holoRoot, false);
        model.localScale = Vector3.one * HoloScale;
        holoSrc = src.ToArray();
        holoDst = new Transform[holoSrc.Length];
        holoPart = new UnitPart[holoSrc.Length];
        holoRen = new MeshRenderer[holoSrc.Length];
        holoHurtNow = new bool[holoSrc.Length];
        for (int i = 0; i < holoSrc.Length; i++)
        {
            var go = new GameObject(holoSrc[i].name) { layer = cockpitLayer };
            go.transform.SetParent(model, false);
            go.AddComponent<MeshFilter>().sharedMesh = holoSrc[i].GetComponent<MeshFilter>().sharedMesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = holoMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off;
            holoDst[i] = go.transform;
            holoRen[i] = mr;
            holoPart[i] = holoSrc[i].GetComponentInParent<UnitPart>();
        }

        beamMesh = BeamMesh(.004f, .034f, HoloLift - .012f, 32);
        var beam = new GameObject("Beam") { layer = cockpitLayer };
        beam.transform.SetParent(holoRoot, false);
        beam.AddComponent<MeshFilter>().sharedMesh = beamMesh;
        MeshRenderer br = beam.AddComponent<MeshRenderer>();
        br.sharedMaterial = beamMat;
        br.shadowCastingMode = ShadowCastingMode.Off;
        br.receiveShadows = false;
        holoRoot.gameObject.SetActive(false);
        shown = false;
    }

    private void UpdateHologram(float dt)
    {
        if (holoRoot == null) return;
        // the beam stands on the lens, level with the cockpit; the model leans to the aircraft's real pitch and bank
        Transform cockpit = aircraft.transform;
        holoRoot.rotation = cockpit.rotation;
        Vector3 f = cockpit.forward;
        Vector3 flat = new Vector3(f.x, 0f, f.z);
        if (flat.sqrMagnitude < 1e-4f) flat = f.y > 0f ? -cockpit.up : cockpit.up;
        Quaternion attitude = Quaternion.Inverse(Quaternion.LookRotation(flat, Vector3.up)) * cockpit.rotation;
        holoAttitude = Quaternion.Slerp(holoAttitude, attitude, 1f - Mathf.Exp(-dt * 12f));
        Transform model = holoDst[0].parent;
        model.localRotation = holoAttitude;
        model.localPosition = Vector3.up * HoloLift - holoAttitude * (holoCentre * HoloScale);
        Quaternion inv = Quaternion.Inverse(cockpit.rotation);
        for (int i = 0; i < holoSrc.Length; i++)
        {
            Transform s = holoSrc[i];
            if (s == null || holoDst[i] == null) continue;
            holoDst[i].SetLocalPositionAndRotation(cockpit.InverseTransformPoint(s.position), inv * s.rotation);
            holoDst[i].localScale = s.lossyScale;
        }
    }

    private void RefreshHologramDamage()
    {
        if (holoRen == null) return;
        float blink = Mathf.Repeat(Time.time * 2.5f, 1f) < .6f ? 1f : 0f;
        for (int i = 0; i < holoRen.Length; i++)
        {
            UnitPart p = holoPart[i];
            if (holoRen[i] == null) continue;
            bool gone = p != null && p.IsDetached();
            if (holoRen[i].enabled == gone) holoRen[i].enabled = !gone;
            bool hurt = p != null && p.hitPoints < 50f && blink > 0f;
            if (hurt == holoHurtNow[i]) continue;
            holoHurtNow[i] = hurt;
            holoRen[i].sharedMaterial = hurt ? holoHurt : holoMat;
        }
    }

    // A cone of light from the lens up to the model: uv.y runs 0 at the lens to 1 at the top.
    private static Mesh BeamMesh(float r0, float r1, float h, int seg)
    {
        var v = new Vector3[seg * 2 + 2];
        var n = new Vector3[v.Length];
        var uv = new Vector2[v.Length];
        var tri = new int[seg * 6];
        for (int i = 0; i <= seg; i++)
        {
            float a = Mathf.PI * 2f * i / seg;
            var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            v[i * 2] = d * r0;
            v[i * 2 + 1] = d * r1 + Vector3.up * h;
            n[i * 2] = n[i * 2 + 1] = d;
            uv[i * 2] = new Vector2(i / (float)seg, 0f);
            uv[i * 2 + 1] = new Vector2(i / (float)seg, 1f);
            if (i == seg) break;
            int k = i * 6, b = i * 2;
            tri[k] = b; tri[k + 1] = b + 1; tri[k + 2] = b + 2;
            tri[k + 3] = b + 2; tri[k + 4] = b + 1; tri[k + 5] = b + 3;
        }
        var mesh = new Mesh { name = "HX42_HoloBeam", vertices = v, normals = n, uv = uv, triangles = tri };
        mesh.RecalculateBounds();
        return mesh;
    }
}
