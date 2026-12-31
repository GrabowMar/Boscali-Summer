using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>
/// Turns status lines from Vanguard weapons into HUD gauges, one per weapon channel, showing the most urgent line; a weapon
/// must declare its channel before it can post.
/// </summary>
internal sealed class VanguardHudFeeds : MonoBehaviour, ISceneService
{
    private static VanguardHudFeeds instance;
    private readonly Dictionary<string, Channel> channels = new Dictionary<string, Channel>();
    private readonly VanguardHudLines lines = new VanguardHudLines(() => Time.unscaledTime);
    private void Awake() => instance = this;
    private void OnDestroy() { ResetForScene(); if (instance == this) instance = null; }

    public void ResetForScene()
    {
        foreach (Channel channel in channels.Values) ScopeBus.UnregisterGauge(channel.Id, channel.Provider);
        channels.Clear();
        lines.Clear();
    }

    public static void DeclareChannel(string id, string label)
    {
        if (instance == null || Dedicated(id) || instance.channels.ContainsKey(id) || instance.channels.Count >= VanguardHudLines.Capacity) return;
        var channel = new Channel { Id = id, Label = label, Lines = instance.lines };
        channel.Provider = channel.Read;
        instance.channels.Add(id, channel);
        ScopeBus.RegisterGauge(id, channel.Provider);
    }

    private static bool Dedicated(string channel) => channel == "lance" || channel == "vg.remora" || channel == "vg.skywell";

    public static HudLineHandle Acquire(string owner, string channel, string key)
    {
        if (Dedicated(channel)) return HudBus.Acquire(owner, channel, key);
        if (instance == null || !instance.channels.TryGetValue(channel, out Channel feed)) return null;
        return feed.Lines.Acquire(owner, channel, key, feed.Label);
    }

    private sealed class Channel
    {
        public string Id, Label;
        public GaugeProvider Provider;
        public VanguardHudLines Lines;
        public bool Read(out GaugeSpec gauge)
        {
            gauge = default;
            VanguardHudLines.Line best = Lines.Best(Id);
            if (best == null) return false;
            gauge = new GaugeSpec { Id = Id, Label = Label, Kind = GaugeKind.Mode, Value = best.Bar, Text = best.Text, Sub = best.Detail,
                Tone = best.Tone == HudTone.Warning ? ScopeTone.Red : best.Tone == HudTone.Caution ? ScopeTone.Amber : ScopeTone.Ink,
                Rank = best.Tone == HudTone.Warning ? 95 : best.Tone == HudTone.Caution ? 65 : 45 };
            return true;
        }
    }

}

/// <summary>
/// Supplies the HUD gauges for Lance railgun charge and rounds, for drones set to STRIKE or SCREEN, for Sunspear laser or
/// Stormcell pod power, and for the Cathode beam's charge and reach.
/// </summary>
internal sealed class VanguardScopeGauges
{
    private readonly DroneLinkService drones;
    private readonly string[] percents = new string[101], lanceRounds = new string[100];
    private int droneKey = -1;
    private string droneSub, cathodeSub;
    private int cathodeKey = -1;

    public VanguardScopeGauges(DroneLinkService drones) { this.drones = drones; }

    public void Register()
    {
        ScopeBus.RegisterGauge("lance", ReadLance);
        ScopeBus.RegisterGauge("remora", ReadRemora);
        ScopeBus.RegisterGauge("vanguard-power", ReadPower);
        ScopeBus.RegisterGauge("cathode", ReadCathode);
    }

    public void Unregister()
    {
        ScopeBus.UnregisterGauge("lance", ReadLance);
        ScopeBus.UnregisterGauge("remora", ReadRemora);
        ScopeBus.UnregisterGauge("vanguard-power", ReadPower);
        ScopeBus.UnregisterGauge("cathode", ReadCathode);
    }

    private static bool Local(out Aircraft me) => GameManager.GetLocalAircraft(out me) && me != null && !me.disabled;

    private string Percent(float v)
    {
        int n = Mathf.Clamp(Mathf.RoundToInt(v * 100f), 0, 100);
        return percents[n] ?? (percents[n] = n + "%");
    }

    private static string Rounds(int n, string[] cache, string tail)
    {
        n = Mathf.Clamp(n, 0, cache.Length - 1);
        return cache[n] ?? (cache[n] = n + tail);
    }

    public bool ReadLance(out GaugeSpec gauge)
    {
        gauge = default;
        if (!MissionProfile.AllowsModule("vanguard") || !Local(out Aircraft me)) return false;
        if (!LanceService.TryState(me, out int rounds, out float value, out bool charging, out bool recharging)) return false;
        bool empty = rounds <= 0;
        gauge = new GaugeSpec
        {
            Id = "lance", Label = "LANCE", Kind = GaugeKind.Arc, Value = empty ? 0f : Mathf.Clamp01(value), Text = empty ? "EMPTY" : charging && value >= 1f ? "FIRE" : Percent(value),
            Sub = Rounds(rounds, lanceRounds, " RDS"), Tone = empty ? ScopeTone.Amber : recharging ? ScopeTone.Dim : ScopeTone.Ink, Ready = !empty && charging && value >= 1f, Rank = 60,
        };
        return true;
    }

    public bool ReadRemora(out GaugeSpec gauge)
    {
        gauge = default;
        if (!MissionProfile.AllowsModule("vanguard")) return false;
        int ready = drones != null ? drones.Ready : 0;
        if (ready <= 0) return false;
        if (ready != droneKey) { droneKey = ready; droneSub = ready + " UP"; }
        gauge = new GaugeSpec { Id = "remora", Label = "DRONES", Kind = GaugeKind.Mode, Text = drones.Striking ? "STRIKE" : "SCREEN", Sub = droneSub, Value = 0f, Tone = ScopeTone.Ink, Rank = 48 };
        return true;
    }

    private bool ReadPower(out GaugeSpec gauge)
    {
        gauge = default;
        if (!MissionProfile.AllowsModule("vanguard") || !Local(out Aircraft me)) return false;
        PowerSupply supply = me.GetPowerSupply();
        if (supply == null) return false;
        WeaponStation selected = me.weaponManager != null ? me.weaponManager.currentWeaponStation : null;
        bool sunspear = selected?.WeaponInfo != null && selected.WeaponInfo.name == SunspearProfile.Info;
        int pods = StormcellPod.Fitted(supply);
        if (!sunspear && pods == 0) return false;
        float charge = Mathf.Clamp01(supply.GetCharge());
        gauge = new GaugeSpec
        {
            Id = "vanguard-power", Label = sunspear ? "SUNSPEAR" : "STORMCELL", Kind = GaugeKind.Arc,
            Value = charge, Text = Percent(charge), Sub = pods == 0 ? "AIRFRAME PWR" : "BOOSTED RESERVE",
            Tone = charge < 0.25f ? ScopeTone.Amber : ScopeTone.Ink, Rank = sunspear ? 65 : 45
        };
        return true;
    }

    private bool ReadCathode(out GaugeSpec gauge)
    {
        gauge = default;
        if (!MissionProfile.AllowsModule("vanguard") || !Local(out Aircraft me)) return false;
        CathodePod pod = CathodePod.Selected(me);
        if (pod == null) return false;
        int hectometres = Mathf.RoundToInt(pod.ReachM * 0.01f);
        if (hectometres != cathodeKey) { cathodeKey = hectometres; cathodeSub = "REACH " + UnitConverter.DistanceReading(hectometres * 100f); }
        bool ready = pod.Phase == CathodePhase.Ready, recharging = pod.Phase == CathodePhase.Recharge;
        float value = pod.Phase == CathodePhase.Boring || recharging ? pod.Progress : 1f;
        gauge = new GaugeSpec
        {
            Id = "cathode", Label = "CATHODE", Kind = GaugeKind.Arc, Value = value,
            Text = ready ? "READY" : recharging ? Percent(value) : pod.Phase == CathodePhase.Boring ? "BORE" : "BEAM",
            Sub = cathodeSub, Tone = recharging ? ScopeTone.Dim : ScopeTone.Ink, Ready = ready, Rank = 62
        };
        return true;
    }
}

internal static class AegisHud
{
    private const string Channel = "vg.aegis";

    public static void Cue(Unit launcher, AegisCue cue, float rangeM = 0f)
    {
        if (launcher == null || !GameManager.GetLocalAircraft(out Aircraft me) || me != launcher || me.disabled) return;

        var (tone, title, detail) = cue switch
        {
            AegisCue.Intercept => (HudTone.Info, "AEGIS AWAY", LaunchDetail(me, rangeM)),
            AegisCue.Destroyed => (HudTone.Info, "AEGIS INTERCEPT", "MISSILE DESTROYED"),
            AegisCue.NoThreat => (HudTone.Caution, "AEGIS NO THREAT", "HOLD FOR INBOUND"),
            AegisCue.Empty => (HudTone.Caution, "AEGIS EMPTY", "SWITCH COUNTERMEASURES"),
            AegisCue.SnapHit => (HudTone.Info, "AEGIS HIT", null),
            _ => (HudTone.Info, null, null),
        };
        if (title == null) return;
        if (HudBus.TryGetScreenBox(out _, out _, out _, out _))
            HudBus.Notice(Channel, tone, title, detail);
        else if (SceneSingleton<AircraftActionsReport>.i != null)
            SceneSingleton<AircraftActionsReport>.i.ReportText(detail == null ? title : title + " · " + detail, 3f);
    }

    private static string LaunchDetail(Aircraft aircraft, float rangeM)
    {
        string left = AegisTrigger.TotalAmmo(aircraft) + " CELLS LEFT";
        return rangeM > 0f ? AegisSnap.Km(rangeM) + " km · " + left : left;
    }
}

internal static class HamilcarHud
{
    private const string Owner = "vanguard.hamilcar";
    private const string Channel = "vg.hamilcar";

    public static void Held(string gliderKey, float metres, HamilcarPhase phase, float progress = 0f)
    {
        if (Board())
            VanguardHudFeeds.Acquire( Owner, Channel, gliderKey)?.Set(HudTone.Info, HamilcarProfile.HudText(metres), HamilcarProfile.HudDetail(phase), progress);
    }

    public static void Notice(HudTone tone, string text, string detail)
    {
        if (Board()) HudBus.Notice(Channel, tone, text, detail);
    }

    private static bool Board()
    {
        if (!HudBus.Bound) return false;
        VanguardHudFeeds.DeclareChannel(Channel, "HAMILCAR");
        return true;
    }
}

internal static class KestrelHud
{
    private const string Owner = "vanguard.kestrel";
    private const string Channel = "vg.kestrel";

    public static void Show(string droneKey, KestrelPhase phase, float stationLeft, string detail)
    {
        if (!HudBus.Bound) return;
        VanguardHudFeeds.DeclareChannel(Channel, "SAKER");
        VanguardHudFeeds.Acquire( Owner, Channel, droneKey)?.Set(phase == KestrelPhase.Depart ? HudTone.Caution : HudTone.Info,
            KestrelProfile.HudText(phase, stationLeft), phase == KestrelPhase.Transit ? "TO RECON ORBIT"
                : phase == KestrelPhase.Depart ? "LASER OFF" : detail, stationLeft / KestrelProfile.StationSeconds);
    }
}

internal static class MaldxHud
{
    private const string Channel = "vg.maldx";
    
    public static void Show(MaldxEvent e)
    {
        if (!HudBus.Bound) return;
        if (!GameManager.GetLocalAircraft(out Aircraft me) || me == null || me.disabled) return;
        VanguardHudFeeds.DeclareChannel(Channel, "MALD-X");
        bool mine = e.Launcher != 0u && me.persistentID.Id == e.Launcher;
        switch (e.Kind)
        {
            case MaldxNet.Airborne:
                if (mine) HudBus.Notice(Channel, HudTone.Info, "BAIT AIRBORNE", "AIRCRAFT SIGNATURE");
                break;
            case MaldxNet.Down:
                if (mine) HudBus.Notice(Channel, HudTone.Info, "BAIT DOWN", e.Count + " DIVERTED");
                break;
            case MaldxNet.Spoofed:
                if (mine || me.persistentID.Id == e.Site) HudBus.Notice(Channel, HudTone.Info, "MISSILE DRAWN TO BAIT", e.Count + " DIVERTED");
                break;
            case MaldxNet.Chaffed:
                if (mine || me.persistentID.Id == e.Site) HudBus.Notice(Channel, HudTone.Info, "CHAFF BLINDED MISSILE", e.Count + " BLINDED");
                break;
            case MaldxNet.Exposed:
                if (!UnitRegistry.TryGetUnit(new PersistentID { Id = e.Site }, out Unit site) || site == null || site.disabled ||
                    site.definition == null || string.IsNullOrEmpty(site.definition.unitName) || site.NetworkHQ == me.NetworkHQ) return;
                if (!UnitRegistry.TryGetUnit(new PersistentID { Id = e.Bait }, out Unit bait) || bait == null || bait.NetworkHQ != me.NetworkHQ) return;
                float km = FastMath.Distance(site.GlobalPosition(), me.GlobalPosition()) / 1000f;
                HudBus.Notice(Channel, HudTone.Caution, "EMITTER EXPOSED " + site.definition.unitName.ToUpperInvariant() + " " + km.ToString("F1") + " KM",
                    e.Count + " EXPOSED");
                break;
        }
    }
}

/// <summary>
/// Tells the local player what their Remora and Manta escort drones are doing: missiles, flares and jammer bursts left,
/// plus notices when one fires, jams or rams.
/// </summary>
internal sealed class RemoraHud : MonoBehaviour, ISceneService
{
    private const string Owner = "vanguard.remora";
    private const string Channel = "vg.remora";
    private const string RemoraReadout = "vg.archer", MantaReadout = "vg.manta";
    private const float Interval = 0.25f;

    private readonly Dictionary<uint, RemoraView> seen = new Dictionary<uint, RemoraView>();
    private readonly List<uint> gone = new List<uint>();
    private HudLineHandle remoraLine, mantaLine;
    private LineCache remoraCache, mantaCache;
    private float next;

    private struct FlightSummary
    {
        public int Ready, Capacity, Flares, Jams;
        public RemoraPhase Phase;
    }

    private struct LineCache
    {
        public bool Valid;
        public int Ready, Capacity, Flares, Jams;
        public RemoraPhase Phase;
        public string Status, Detail;
    }

    public void ResetForScene()
    {
        seen.Clear();
        Drop();
    }

    private void Update()
    {
        if (Time.unscaledTime < next) return;
        next = Time.unscaledTime + Interval;
        Prune();
        if (!HudBus.Bound) return;
        if (!MissionProfile.AllowsModule("vanguard") || !GameManager.GetLocalAircraft(out Aircraft me) || me == null || me.disabled)
        {
            Drop();
            return;
        }
        FlightSummary remora = default, manta = default;
        foreach (RemoraView view in RemoraBoard.Views.Values)
        {
            if (view.Launcher != me.persistentID.Id) continue;
            // Flown as an airframe, its weapon panel counts the rounds; this view only catches up on the way back.
            if (UnitRegistry.TryGetUnit(new PersistentID { Id = view.Drone }, out Unit unit) && DroneAirframe.FrameOf(unit as Missile) != null)
            {
                seen.Remove(view.Drone);
                continue;
            }
            bool big = RemoraBoard.IsManta(view.Drone);
            int left = big ? MantaRules.Left(view.Fired) : RemoraArcher.Left(view.Fired);
            ref FlightSummary summary = ref (big ? ref manta : ref remora);
            summary.Ready += left;
            summary.Capacity += big ? MantaRules.Rounds : RemoraArcher.Rounds;
            summary.Flares += view.Flares;
            summary.Jams += view.Jams;
            if (view.Phase > summary.Phase) summary.Phase = view.Phase;
            if (seen.TryGetValue(view.Drone, out RemoraView before))
            {
                if (view.Jams < before.Jams) HudBus.Notice(Channel, HudTone.Caution, "REMORA ECM BURST", view.Jams + " LEFT ON THIS DRONE");
                if (view.Fired != before.Fired) HudBus.Notice(Channel, HudTone.Info, big ? "MANTA AGM AWAY" : "ARCHER AWAY", left + " LEFT ON THIS DRONE");
                if (view.Phase == RemoraPhase.Ram && before.Phase != RemoraPhase.Ram)
                    HudBus.Notice(Channel, HudTone.Warning, big ? "MANTA GUIDED BOMB INBOUND" : "REMORA RAMMING INBOUND");
            }
            seen[view.Drone] = view;
        }
        SetLine(ref remoraLine, ref remoraCache, remora, false);
        SetLine(ref mantaLine, ref mantaCache, manta, true);
    }

    private void SetLine(ref HudLineHandle line, ref LineCache cache, FlightSummary summary, bool manta)
    {
        if (summary.Capacity == 0)
        {
            cache = default;
            line?.Release();
            line = null;
            return;
        }
        string readout = manta ? MantaReadout : RemoraReadout;
        VanguardHudFeeds.DeclareChannel(readout, manta ? "MANTA" : "ARCHER");
        line ??= VanguardHudFeeds.Acquire( Owner, readout, readout);
        HudTone tone = summary.Phase == RemoraPhase.Ram ? HudTone.Warning
            : summary.Phase == RemoraPhase.Engage ? HudTone.Caution : HudTone.Info;
        if (!cache.Valid || cache.Ready != summary.Ready || cache.Capacity != summary.Capacity ||
            cache.Flares != summary.Flares || cache.Jams != summary.Jams || cache.Phase != summary.Phase)
        {
            cache.Valid = true;
            cache.Ready = summary.Ready;
            cache.Capacity = summary.Capacity;
            cache.Flares = summary.Flares;
            cache.Jams = summary.Jams;
            cache.Phase = summary.Phase;
            string rounds = summary.Ready + "/" + summary.Capacity;
            cache.Status = summary.Phase == RemoraPhase.Ram ? (manta ? "BOMB INBOUND" : "RAM INBOUND")
                : summary.Phase == RemoraPhase.Engage ? (manta ? "STRIKE " : "ENGAGE ") + rounds
                : (manta ? "AGM " : "SCREEN ") + rounds;
            cache.Detail = summary.Phase == RemoraPhase.Ram ? (manta ? "GROUND TARGET" : "AIR TARGET")
                : manta ? "FLARES " + summary.Flares
                : "ECM " + summary.Jams + " • FLR " + summary.Flares;
        }
        line?.Set(tone, cache.Status, cache.Detail, summary.Ready / (float)summary.Capacity);
    }

    private void Prune()
    {
        gone.Clear();
        foreach (uint id in RemoraBoard.Views.Keys)
            if (!UnitRegistry.TryGetUnit(new PersistentID { Id = id }, out Unit unit) || unit == null || unit.disabled) gone.Add(id);
        foreach (uint id in gone)
        {
            RemoraBoard.Views.Remove(id);
            seen.Remove(id);
        }
    }

    private void Drop()
    {
        remoraLine?.Release();
        mantaLine?.Release();
        remoraLine = mantaLine = null;
        remoraCache = default;
        mantaCache = default;
    }
}

/// <summary>
/// Fire, smoke, light, sound and camera shake of an SRB-2 Torch rocket booster bottle, including its heat signature for
/// infrared missiles and the empty casing that drops away.
/// </summary>
internal sealed class TorchFx : MonoBehaviour
{
    private ParticleSystem[] smoke;
    private TrailEmitter[] trails;
    private Light[] lamps;
    private AudioSource[] sound;
    private float[] rates, glow, volume;
    private Renderer[] casings;
    private Transform art;
    private IRSource heat;
    private Aircraft craft;
    private float flash, dustAt;

    public static void Quiet(GameObject bottle)
    {
        foreach (ParticleSystem system in bottle.GetComponentsInChildren<ParticleSystem>(true))
        {
            ParticleSystem.MainModule main = system.main;
            main.playOnAwake = false;
        }
        foreach (Light lamp in bottle.GetComponentsInChildren<Light>(true)) lamp.enabled = false;
        AudioClip burn = SfxClips.Get("vg-torch-loop");
        foreach (AudioSource source in bottle.GetComponentsInChildren<AudioSource>(true))
        {
            source.playOnAwake = false;
            if (burn == null) continue;
            source.clip = burn;
            source.loop = true;
        }
        foreach (TrailEmitter trail in bottle.GetComponentsInChildren<TrailEmitter>(true)) trail.enabled = false;
    }

    private void Awake()
    {
        smoke = GetComponentsInChildren<ParticleSystem>(true);
        trails = GetComponentsInChildren<TrailEmitter>(true);
        lamps = GetComponentsInChildren<Light>(true);
        sound = GetComponentsInChildren<AudioSource>(true);
        art = transform.Find("StoreArt_" + StoreArt.Torch);
        casings = art != null ? art.GetComponentsInChildren<Renderer>(true) : GetComponents<MeshRenderer>();
        rates = new float[smoke.Length];
        for (int i = 0; i < smoke.Length; i++) rates[i] = smoke[i].emission.rateOverTimeMultiplier;
        glow = new float[lamps.Length];
        for (int i = 0; i < lamps.Length; i++) glow[i] = lamps[i].intensity;
        volume = new float[sound.Length];
        for (int i = 0; i < sound.Length; i++) volume[i] = sound[i].volume;
    }

    private void OnDestroy()
    {
        if (heat != null && craft != null) craft.RemoveIRSource(heat);
    }

    public void Ignite(Aircraft aircraft)
    {
        craft = aircraft;
        flash = 1f;
        foreach (ParticleSystem system in smoke) system.Play();
        foreach (Light lamp in lamps) lamp.enabled = true;
        foreach (AudioSource source in sound) source.Play();
        AudioClip bang = SfxClips.Get("vg-torch-ignite");
        if (sound.Length > 0 && bang != null) sound[0].PlayOneShot(bang);
        foreach (TrailEmitter trail in trails)
        {
            trail.emitLifetime = TorchProfile.BurnSeconds + 5f;
            trail.rb = aircraft.rb;
            trail.StartTrail();
        }
        heat = new IRSource(transform, TorchProfile.IrIntensity, false);
        aircraft.AddIRSource(heat);
        if (Mine && SceneSingleton<CameraStateManager>.i != null) SceneSingleton<CameraStateManager>.i.ShakeCamera(.5f, .9f);
        Dust();
    }

    public void Tick(float throttle)
    {
        flash = Mathf.MoveTowards(flash, 0f, Time.deltaTime * 2.5f);
        for (int i = 0; i < lamps.Length; i++) lamps[i].intensity = glow[i] * (throttle + 3f * flash);
        for (int i = 0; i < smoke.Length; i++)
        {
            ParticleSystem.EmissionModule emission = smoke[i].emission;
            emission.rateOverTimeMultiplier = rates[i] * throttle;
        }
        for (int i = 0; i < sound.Length; i++) sound[i].volume = volume[i] * Mathf.Clamp01(throttle + .3f);
        if (Mine && SceneSingleton<CameraStateManager>.i != null) SceneSingleton<CameraStateManager>.i.ShakeCamera(.03f * throttle, .07f * throttle);
        Dust();
    }

    public void Out()
    {
        if (smoke == null) return;
        foreach (ParticleSystem system in smoke) system.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        foreach (TrailEmitter trail in trails) trail.StopTrail();
        foreach (Light lamp in lamps) lamp.enabled = false;
        foreach (AudioSource source in sound) source.Stop();
        if (heat != null && craft != null) craft.RemoveIRSource(heat);
        heat = null;
    }

    public void Separate()
    {
        if (casings.Length == 0 || !casings[0].enabled || craft == null) return;
        GameObject drop;
        if (art != null)
        {
            drop = Instantiate(art.gameObject, art.position, art.rotation);
            drop.name = "TorchCasing";
        }
        else
        {
            if (!TryGetComponent<MeshFilter>(out var shape)) return;
            drop = new GameObject("TorchCasing");
            drop.transform.SetPositionAndRotation(transform.position, transform.rotation);
            drop.transform.localScale = transform.lossyScale;
            drop.AddComponent<MeshFilter>().sharedMesh = shape.sharedMesh;
            drop.AddComponent<MeshRenderer>().sharedMaterials = casings[0].sharedMaterials;
        }
        foreach (Renderer casing in casings) casing.enabled = false;
        Rigidbody body = drop.AddComponent<Rigidbody>();
        body.mass = TorchProfile.EmptyKg * .5f;
        body.linearDamping = .3f;
        body.angularDamping = .05f;
        Vector3 inherited = craft.rb != null ? craft.rb.GetPointVelocity(transform.position) : Vector3.zero;
        body.linearVelocity = inherited + (transform.position - craft.transform.position).normalized * 4f + Vector3.down * 2f;
        body.angularVelocity = Random.insideUnitSphere * 2f;
        Destroy(drop, TorchProfile.CasingLife);
    }

    public void Restore()
    {
        if (casings != null) foreach (Renderer casing in casings) casing.enabled = true;
        flash = 0f;
    }

    private bool Mine => GameManager.GetLocalAircraft(out Aircraft me) && me == craft;

    private void Dust()
    {
        if (craft == null || craft.radarAlt > TorchProfile.DustAgl || Time.time < dustAt) return;
        dustAt = Time.time + .5f;
        Vector3 from = transform.position;
        Vector3 at = Physics.Raycast(from, Vector3.down, out RaycastHit hit, TorchProfile.DustAgl * 2f, PhysicsLayers.StaticsMask)
            ? hit.point : from + Vector3.down * craft.radarAlt;
        ParticleFx.Spawn("fx-collapse-dust", at, Quaternion.identity, 2.5f);
    }
}

/// <summary>Shows the local player the SRB-2 Torch rocket booster's remaining burn time and thrust on the HUD, with notices for lit, hold and spent.</summary>
internal sealed class TorchHud : MonoBehaviour, ISceneService
{
    private const string Owner = "vanguard.torch";
    private const float Interval = .25f;
    private HudLineHandle line;
    private Aircraft observed;
    private bool burning;
    private float next;
    private int shownLeftTenths = AvBindMath.InvalidQuantized, shownLit = -1, shownThrustPct = -1;
    private string shownWords, shownDetail;

    public void ResetForScene()
    {
        observed = null;
        burning = false;
        Drop();
    }

    private void OnDestroy() => ResetForScene();

    private void Update()
    {
        if (Time.unscaledTime < next) return;
        next = Time.unscaledTime + Interval;
        if (!HudBus.Bound) return;
        if (!MissionProfile.AllowsModule("vanguard"))
        {
            Drop();
            return;
        }
        VanguardHudFeeds.DeclareChannel(TorchProfile.Channel, "TORCH");
        GameManager.GetLocalAircraft(out Aircraft me);
        if (me != observed || me == null || me.disabled)
        {
            observed = me;
            burning = false;
        }
        bool shown = TorchPod.ReadBurn(me, out int lit, out float left, out float thrust);
        bool now = lit > 0;
        if (burning && !now) HudBus.Notice(TorchProfile.Channel, HudTone.Info, left > 0f ? "TORCH HOLD" : "TORCH SPENT",
            left > 0f ? TorchProfile.Words(left) + " LEFT" : "CASINGS AWAY");
        if (!burning && now) HudBus.Notice(TorchProfile.Channel, HudTone.Info, "TORCH LIT", "HOLD FIRE TO BURN");
        burning = now;
        if (!shown)
        {
            Drop();
            return;
        }
        line ??= VanguardHudFeeds.Acquire( Owner, TorchProfile.Channel, "burn");
        if (now || left > 0f)
        {
            int leftTenths = AvBindMath.QuantizeTenths(left);
            if (leftTenths != shownLeftTenths)
            {
                shownLeftTenths = leftTenths;
                shownWords = TorchProfile.Words(left);
            }
            if (now)
            {
                int thrustPct = Mathf.RoundToInt(thrust * 100f);
                if (lit != shownLit || thrustPct != shownThrustPct)
                {
                    shownLit = lit;
                    shownThrustPct = thrustPct;
                    shownDetail = TorchProfile.Detail(thrust, lit);
                }
                line?.Set(HudTone.Caution, shownWords, shownDetail, left / TorchProfile.BurnSeconds);
            }
            else
            {
                line?.Set(HudTone.Info, shownWords, "HOLD FIRE", left / TorchProfile.BurnSeconds);
            }
        }
        else line?.Set(HudTone.Info, "SPENT", "REARM REQUIRED", 0f);
    }

    private void Drop()
    {
        line?.Release();
        line = null;
        shownLeftTenths = AvBindMath.InvalidQuantized;
        shownLit = -1;
        shownThrustPct = -1;
        shownWords = null;
        shownDetail = null;
    }
}
