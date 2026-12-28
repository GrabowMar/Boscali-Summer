using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>
/// Feeds the displays of the CH-56 and drives what is not a display: the attitude ball, the compass, the needles of nine dials, the caution lamps,
/// and the glow of all of them, which goes with the power and dims at night.
/// </summary>
internal sealed class Ch56AvionicsDisplay : MonoBehaviour, ICockpitGlassFeed
{
    private const float RampAlertHeightM = 8f, RotorAlertHeightM = 5f, RotorAlertShare = 0.82f;

    // A needle rests on the first mark of its dial; the last one is three quarters of a turn away. The altimeter works without power.
    private const float DialSweepDeg = 270f;
    private enum Dial { Altitude, Torque, Rotors, Line, Load, Belly, Drift, Sway, HookHeight }
    private static readonly (string Node, float Full)[] Dials =
    {
        ("Needle_Alt", 10f), ("Needle_Trq", 120f), ("Needle_Nr", 120f), ("Needle_Line", 20f), ("Needle_Load", 14f),
        ("Needle_Belly", 8f), ("Needle_Drift", 10f), ("Needle_Sway", 40f), ("Needle_Height", 20f),
    };

    // The sheet has every lamp twice, eight to a band: the lit legend at the foot of its band, the dark one LampRow above it.
    private enum Lamp
    {
        MasterWarning, MasterCaution, Fire1, Fire2, LowRpm, GearboxHot, PodLock, HookOpen, Kneel, LoadLimit, OneEngine, FuelLow,
        LockFL, LockFR, LockRL, LockRR, LegFL, LegFR, LegRL, LegRR, Cartridge, YouFly,
    }
    private const float LampRow = 0.046f, LampHigh = 0.040f;
    private static readonly float[] LampBands = { 0.455f, 0.905f, 0.005f };

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private UnitPart cockpitPart;
    [SerializeField] private Renderer[] lit;
    [SerializeField] private MeshFilter lamps;
    [SerializeField] private Transform[] needles;
    [SerializeField] private Transform ball;
    [SerializeField] private Transform compass;

    private TandemRotorMixer mixer;
    private Ch56PodController pods;
    private MaterialPropertyBlock block;
    private Color[] glow;
    private float shown = -1f;
    private Quaternion[] needleRest;
    private Quaternion ballRest, compassRest;
    private readonly float[] aim = new float[Dials.Length], at = new float[Dials.Length];
    private Mesh lampFaces;
    private Vector2[] lampUv;
    private byte[] lampOf;
    private float[] lampLit;
    private int lampsOn = -1;

    internal static void Install(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes)
    {
        CockpitGlass.Install(aircraft, cockpitPart, nodes, Ch56Domain.JsonKey);

        Ch56AvionicsDisplay feed = aircraft.gameObject.AddComponent<Ch56AvionicsDisplay>();
        feed.aircraft = aircraft;
        feed.cockpitPart = cockpitPart;
        var faces = new List<Renderer>(Dials.Length + 4);
        AircraftCockpitUiKit.AddRenderer(nodes, "Cockpit_Emit_Gauges", faces);
        AircraftCockpitUiKit.AddRenderer(nodes, "Cockpit_Emit_Lamps", faces);
        if (nodes.TryGetValue("Cockpit_Emit_Lamps", out Transform panel) && panel != null) feed.lamps = panel.GetComponent<MeshFilter>();
        feed.needles = new Transform[Dials.Length];
        for (int i = 0; i < Dials.Length; i++)
        {
            if (!nodes.TryGetValue(Dials[i].Node, out Transform needle) || needle == null) continue;
            feed.needles[i] = needle;
            AircraftCockpitUiKit.AddRenderer(nodes, Dials[i].Node, faces);
        }
        if (nodes.TryGetValue("Horizon_Ball", out Transform sphere) && sphere != null)
        {
            feed.ball = sphere;
            AircraftCockpitUiKit.AddRenderer(nodes, "Horizon_Ball", faces);
        }
        if (nodes.TryGetValue("Compass_Card", out Transform card) && card != null)
        {
            feed.compass = card;
            AircraftCockpitUiKit.AddRenderer(nodes, "Compass_Card", faces);
        }
        feed.lit = faces.ToArray();
    }

    private void Start()
    {
        if (aircraft == null || lit == null || GameManager.IsHeadless) { enabled = false; return; }
        block = new MaterialPropertyBlock();
        glow = new Color[lit.Length];
        for (int i = 0; i < lit.Length; i++)
        {
            Material worn = lit[i] != null ? lit[i].sharedMaterial : null;
            glow[i] = worn != null && worn.HasProperty(ShaderIds.EmissionColor) ? worn.GetColor(ShaderIds.EmissionColor) : Color.white;
        }
        needleRest = new Quaternion[Dials.Length];
        for (int i = 0; i < Dials.Length; i++)
            needleRest[i] = needles != null && i < needles.Length && needles[i] != null ? needles[i].localRotation : Quaternion.identity;
        if (ball != null) ballRest = ball.localRotation;
        if (compass != null) compassRest = compass.localRotation;
    }

    public void Feed(GlassData data)
    {
        if (mixer == null) mixer = aircraft.GetComponent<TandemRotorMixer>();
        if (pods == null) pods = aircraft.GetComponent<Ch56PodController>();
        if (mixer == null || pods == null) return;

        Ch56LoadPage load = data.Page<Ch56LoadPage>();
        load.Kind = pods.ActivePod;
        load.Locks = pods.LockFraction;
        load.Ramp = pods.RampOpenFraction;
        load.Kneel = mixer.KneelFraction;
        load.Tuck = mixer.TuckFraction;
        load.Aboard = pods.ActiveUnitCargo != null ? pods.ActiveUnitCargo.GetAmmoLoaded() : 0;
        load.Drones = pods.EwDronesRemaining;
        load.FuelShare = pods.FarpFuelFraction;
        load.SupplyShare = pods.FarpSupplyFraction;
        load.Serving = pods.FarpAuraActive;
        load.GunHeld = pods.GunHeld;
        load.Radome = pods.PodSystemDeployed;
        load.Radar = pods.EwRadarOnline;
        ReadHook(load);
        load.Gross = aircraft.GetMass() + (load.Hook == Ch56HookState.Loaded && !float.IsNaN(load.Weight) ? load.Weight : 0f);

        float rotor = mixer.RotorSpeed;
        bool slow = data.Height > RotorAlertHeightM && rotor < RotorAlertShare;
        data.Row("ROTORS", rotor * 100f, "%", 0, slow ? GlassLevel.Warning : GlassLevel.None, rotor);
        float shaft = mixer.DrivetrainIntegrityFactor;
        data.Row("GEARBOX", shaft * 100f, "%", 0, shaft < 0.6f ? GlassLevel.Warning : shaft < 0.98f ? GlassLevel.Caution : GlassLevel.None);
        data.Row("CONTAINER", load.Kind == Ch56PodKind.Bare ? "NONE" : Ch56LoadPage.PodName(load.Kind));
        if (load.Kind != Ch56PodKind.Bare) data.Row("LOCKS", load.LocksWord, load.LocksLevel);
        data.Row("LEGS", load.LegsWord, load.LegsLevel);

        if (slow) data.Alert(GlassLevel.Warning, "ROTOR SPEED");
        if (shaft < 0.98f) data.Alert(shaft < 0.6f ? GlassLevel.Warning : GlassLevel.Caution, "GEARBOX");
        if (load.Hook == Ch56HookState.Loaded)
        {
            if (load.Weight > Ch56Domain.MaxPayloadKg) data.Alert(GlassLevel.Warning, "OVERLOAD");
            data.Alert(Ch56LoadPage.SwayLevel(load.Sway), "LOAD SWAY");
        }
        if (load.Gross > Ch56Domain.MtowKg) data.Alert(GlassLevel.Caution, "OVERWEIGHT");
        if (load.Ramp > 0.01f && data.Height > RampAlertHeightM) data.Alert(GlassLevel.Caution, load.Kind == Ch56PodKind.Assault ? "DOORS OPEN" : "RAMP OPEN");
        AimNeedles(data, load, rotor);
        SwitchLamps(data, load, rotor, shaft);
    }

    private void SwitchLamps(GlassData data, Ch56LoadPage load, float rotor, float shaft)
    {
        if (lamps == null || (lampFaces == null && !TakeLamps())) return;
        bool warning = false, caution = false;
        for (int i = 0; i < data.AlertCount; i++)
        {
            warning |= data.Alerts[i].Level == GlassLevel.Warning;
            caution |= data.Alerts[i].Level == GlassLevel.Caution;
        }
        bool locked = load.Kind != Ch56PodKind.Bare && load.Locks >= 0.99f, standing = load.Kneel <= 0.01f && load.Tuck <= 0.01f;
        int on = 1 << (int)Lamp.Cartridge;
        void Set(Lamp lamp, bool lights) { if (lights) on |= 1 << (int)lamp; }
        Set(Lamp.MasterWarning, warning);
        Set(Lamp.MasterCaution, caution);
        Set(Lamp.Fire1, data.EngineCount > 0 && data.Engines[0].Failed);
        Set(Lamp.Fire2, data.EngineCount > 1 && data.Engines[1].Failed);
        Set(Lamp.LowRpm, rotor < RotorAlertShare);
        Set(Lamp.GearboxHot, shaft < 0.98f);
        Set(Lamp.PodLock, locked);
        Set(Lamp.HookOpen, load.Hook == Ch56HookState.Lowered || load.Hook == Ch56HookState.Moving);
        Set(Lamp.Kneel, load.Kneel > 0.01f);
        Set(Lamp.LoadLimit, load.Weight > Ch56Domain.MaxPayloadKg || load.Gross > Ch56Domain.MtowKg);
        Set(Lamp.OneEngine, mixer.IsOeiActive);
        Set(Lamp.FuelLow, data.Fuel < 0.15f);
        for (int i = 0; i < 4; i++)
        {
            Set(Lamp.LockFL + i, locked);
            Set(Lamp.LegFL + i, standing && mixer.HasLeg(i));
        }
        Set(Lamp.YouFly, mixer.CraneCameraActive);
        if (on == lampsOn) return;
        lampsOn = on;
        for (int i = 0; i < lampUv.Length; i++) lampUv[i].y = lampLit[i] + ((on >> lampOf[i] & 1) != 0 ? 0f : LampRow);
        lampFaces.uv = lampUv;
    }

    /// <summary>A copy of the lamps' faces for this cockpit, and which lamp each corner belongs to: its place on the sheet tells.</summary>
    private bool TakeLamps()
    {
        Mesh worn = lamps.sharedMesh;
        if (worn == null || !worn.isReadable) { lamps = null; return false; }
        lampFaces = Instantiate(worn);
        lampUv = lampFaces.uv;
        lampOf = new byte[lampUv.Length];
        lampLit = new float[lampUv.Length];
        for (int i = 0; i < lampUv.Length; i++)
        {
            Vector2 p = lampUv[i];
            int band = p.y < 0.2f ? 2 : p.y < 0.7f ? 0 : 1;
            lampOf[i] = (byte)(band * 8 + Mathf.Clamp((int)(p.x * 8f), 0, 7));
            lampLit[i] = p.y - LampBands[band] > (LampHigh + LampRow) * 0.5f ? p.y - LampRow : p.y;
        }
        lamps.sharedMesh = lampFaces;
        return true;
    }

    private void OnDestroy()
    {
        if (lampFaces != null) Destroy(lampFaces);
    }

    private void AimNeedles(GlassData data, Ch56LoadPage load, float rotor)
    {
        float torque = 0f;
        for (int i = 0; i < data.EngineCount; i++) torque += data.Engines[i].Thrust;
        Vector3 way = aircraft.rb != null ? aircraft.rb.linearVelocity : Vector3.zero;
        aim[(int)Dial.Altitude] = data.Altitude * 3.28084f / 1000f;
        aim[(int)Dial.Torque] = data.EngineCount > 0 ? torque / data.EngineCount * 100f : 0f;
        aim[(int)Dial.Rotors] = rotor * 100f;
        aim[(int)Dial.Line] = load.Line;
        aim[(int)Dial.Load] = (load.Gross - Ch56Domain.EmptyMassKg - data.Fuel * Ch56Domain.FuelInternalKg) / 1000f;
        aim[(int)Dial.Belly] = data.Height;
        aim[(int)Dial.Drift] = Mathf.Sqrt(way.x * way.x + way.z * way.z);
        aim[(int)Dial.Sway] = load.Sway;
        aim[(int)Dial.HookHeight] = data.Height - load.Drop - (load.Hook == Ch56HookState.Loaded ? load.LoadHigh : 0f);
    }

    private void ReadHook(Ch56LoadPage load)
    {
        load.Hook = Ch56HookState.Stowed;
        load.Line = load.Drop = load.Weight = load.Sway = load.Trail = 0f;
        load.LoadName = null;
        SlingloadHook hook = pods.ActiveSlingRig != null ? pods.ActiveSlingRig.Hook : null;
        if (hook == null || hook.winch == null || hook.deployState == SlingloadHook.DeployState.Retracted) return;

        Unit slung = hook.deployState == SlingloadHook.DeployState.Connected ? hook.GetSuspendedUnit() : null;
        load.Hook = slung != null ? Ch56HookState.Loaded : hook.deployState == SlingloadHook.DeployState.Deployed ? Ch56HookState.Lowered : Ch56HookState.Moving;
        Vector3 end = hook.hook != null ? hook.hook.position : hook.winch.position;
        if (slung != null)
        {
            // The line holds the load at the middle of its roof.
            load.LoadHigh = slung.definition != null ? slung.definition.height : 0f;
            load.LoadLong = slung.definition != null ? slung.definition.length : 0f;
            load.LoadName = slung.definition != null ? GlassNames.Kept(slung.definition.unitName) : null;
            load.Weight = slung.rb != null ? slung.rb.mass : float.NaN;
            end = slung.transform.position + slung.transform.up * (load.LoadHigh * 0.5f);
        }
        Vector3 way = end - hook.winch.position;
        load.Line = way.magnitude;
        load.Drop = aircraft.transform.position.y - end.y;
        if (load.Line < 0.4f) return;
        load.Sway = Vector3.Angle(way, Vector3.down);
        Vector3 own = aircraft.transform.InverseTransformDirection(way);
        load.Trail = Mathf.Clamp(Mathf.Atan2(own.z, -own.y) * Mathf.Rad2Deg, -80f, 80f);
    }

    private void LateUpdate()
    {
        if (aircraft == null || glow == null) return;
        bool powered = !aircraft.disabled && aircraft.Ignition && (cockpitPart == null || !cockpitPart.IsDetached());
        Glow(powered ? Mathf.Lerp(0.4f, 1f, AircraftCockpitUiKit.Daylight()) : 0f);
        if (GameManager.IsLocalAircraft(aircraft) && CameraStateManager.cameraMode == CameraMode.cockpit) Move(powered);
    }

    private void Move(bool powered)
    {
        float share = 1f - Mathf.Exp(-6f * Time.deltaTime);
        for (int i = 0; i < Dials.Length; i++)
        {
            if (needles == null || i >= needles.Length || needles[i] == null) continue;
            float want = powered || i == (int)Dial.Altitude ? Mathf.Clamp(aim[i], 0f, Dials[i].Full) : 0f;
            if (Mathf.Abs(want - at[i]) < Dials[i].Full * 0.0005f) continue;
            at[i] = Mathf.Lerp(at[i], want, share);
            // In the frame of a dial y looks at the eye, and turning about it goes round like a clock.
            needles[i].localRotation = needleRest[i] * Quaternion.AngleAxis(DialSweepDeg * at[i] / Dials[i].Full, Vector3.up);
        }
        // The card stands still while the aircraft turns round it: north faces the eye when she flies north.
        if (compass != null) compass.localRotation = compassRest * Quaternion.AngleAxis(-aircraft.transform.eulerAngles.y, Vector3.forward);
        if (ball == null) return;
        Vector3 sky = aircraft.transform.InverseTransformDirection(Vector3.up);
        float pitch = Mathf.Asin(Mathf.Clamp(sky.z, -1f, 1f)) * Mathf.Rad2Deg, roll = Mathf.Atan2(-sky.x, sky.y) * Mathf.Rad2Deg;
        ball.localRotation = ballRest * Quaternion.AngleAxis(-roll, Vector3.up) * Quaternion.AngleAxis(-pitch, Vector3.right);
    }

    private void Glow(float want)
    {
        if (Mathf.Abs(want - shown) < 0.01f) return;
        shown = want;
        for (int i = 0; i < lit.Length; i++)
        {
            if (lit[i] == null) continue;
            lit[i].GetPropertyBlock(block);
            block.SetColor(ShaderIds.EmissionColor, glow[i] * want);
            lit[i].SetPropertyBlock(block);
        }
    }
}
