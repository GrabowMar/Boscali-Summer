using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>Feeds the displays of the CH-56, and lets the painted dials and lamps of its cockpit follow the power and the sun.</summary>
internal sealed class Ch56AvionicsDisplay : MonoBehaviour, ICockpitGlassFeed
{
    private const float RampAlertHeightM = 8f, RotorAlertHeightM = 5f, RotorAlertShare = 0.82f;

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private UnitPart cockpitPart;
    [SerializeField] private Renderer[] lit;

    private TandemRotorMixer mixer;
    private Ch56PodController pods;
    private MaterialPropertyBlock block;
    private Color[] glow;
    private float shown = -1f;

    internal static void Install(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes)
    {
        CockpitGlass.Install(aircraft, cockpitPart, nodes, Ch56Domain.JsonKey);

        Ch56AvionicsDisplay feed = aircraft.gameObject.AddComponent<Ch56AvionicsDisplay>();
        feed.aircraft = aircraft;
        feed.cockpitPart = cockpitPart;
        var faces = new List<Renderer>(2);
        AircraftCockpitUiKit.AddRenderer(nodes, "Cockpit_Emit_Gauges", faces);
        AircraftCockpitUiKit.AddRenderer(nodes, "Cockpit_Emit_Lamps", faces);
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
        load.Gross = aircraft.GetMass();
        load.Aboard = pods.ActiveUnitCargo != null ? pods.ActiveUnitCargo.GetAmmoLoaded() : 0;
        load.Drones = pods.EwDronesRemaining;
        load.FuelShare = pods.FarpFuelFraction;
        load.SupplyShare = pods.FarpSupplyFraction;
        load.Serving = pods.FarpAuraActive;
        load.GunHeld = pods.GunHeld;
        load.Radome = pods.PodSystemDeployed;
        load.Radar = pods.EwRadarOnline;
        ReadHook(load);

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
        float want = powered ? Mathf.Lerp(0.4f, 1f, AircraftCockpitUiKit.Daylight()) : 0f;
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
