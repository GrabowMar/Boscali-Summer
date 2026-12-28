using System.Collections.Generic;
using System;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using NuclearOption.SavedMission;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Sets up the VS-4 Skylark's weapon stations, the stores each may carry and its standard loadouts, and builds the EMC-3
/// Halberd chin coilgun from a stock turret.
/// </summary>
internal static class SkylarkWeapons
{
    internal const string TurretKey = "BS_Skylark_Turret";
    private const string TurretDonor = "turret_30mm_rotary";
    private static readonly string[] Anchors = { "GunPosition", "Hardpoint_L1", "Hardpoint_R1", "Hardpoint_L2", "Hardpoint_R2", "Hardpoint_L3", "Hardpoint_R3", "Hardpoint_C", "Hardpoint_L4", "Hardpoint_R4" };
    private static readonly string[] Names = { "Chin turret", "Left cheek station", "Right cheek station", "Left tip station", "Right tip station", "Left outboard station", "Right outboard station", "Belly station", "Left mid-wing drop/pod", "Right mid-wing drop/pod" };
    private static readonly string[] Groups = { "Turret", "Cheek stations", "Cheek stations", "Tip stations", "Tip stations", "Outboard stations", "Outboard stations", "Belly station", "Mid-wing drop/pod", "Mid-wing drop/pod" };
    // Cheek stations (L1/R1, X +/-0.52 m inboard of gear doors) carry slim high-mass precision stores clear of the front ducts;
    // Outboard box-wing stations (L3/R3, X +/-3.66 m outboard of front ducts) carry wide multi-racks and pods with >0.62 m center clearance;
    // Mid-wing drop/pod stations (L4/R4, X +/-2.25 m behind front ducts) are strictly limited to downward-ejecting light bombs and defensive pods (AEGIS / ALE-X / ECM).
    private static readonly string[] Inner = { "AGM1_single", "AGM1_double", "RocketPod1_single", "Rocket2_4Pod", "bomb_125_double", "bomb_250_glide_single", "AGM_heavy_single", "ARM1_single", "AAM2_single", "AAM3_single" };
    private static readonly string[] Tip = { "AAM1_single", "AAM1_double", "IRMS1_single", "IRMS1_double", "AAM2_single", "AAM3_single" };
    private static readonly string[] Mid = { "AGM1_single", "AGM1_double", "AGM1_triple", "AGM1_quad", "AGM2_6Pod", "RocketPod1_single", "RocketPod1_triple", "Rocket2_4Pod", "bomb_125_double", "bomb_250_glide_single", "IRMS1_double", "AAM2_single", "ARM1_single", "ECMPod1" };
    private static readonly string[] Belly = { "gunpod_20mm", "ECMPod1", "JammingPod1", "ARM1_single", "AGM_heavy_single", "bomb_250_glide_single" };
    private static readonly string[] MidDrop = { "bomb_125_double", "bomb_250_glide_single", "bomb_250_glide_double", "bomb_cluster1_single", "VG_Aegis_Pod", "VG_AleX_Pod", "ECMPod1", "JammingPod1" };
    private static readonly string[][] Options = { null, Inner, Inner, Tip, Tip, Mid, Mid, Belly, MidDrop, MidDrop };

    private static readonly (string Name, float Fuel, string[] Stores)[] Loadouts =
    {
        ("STRIKE", .7f, new[] { null, "AGM1_double", "AGM1_double", "AAM1_single", "AAM1_single", "AGM1_triple", "AGM1_triple", null, "VG_Aegis_Pod", "VG_Aegis_Pod" }),
        ("CAS", .7f, new[] { null, null, null, "AAM1_single", "AAM1_single", "RocketPod1_triple", "RocketPod1_triple", "gunpod_20mm", "bomb_125_double", "bomb_125_double" }),
        ("SEAD / OPS", .8f, new[] { null, "ARM1_single", "ARM1_single", "AAM1_single", "AAM1_single", null, null, "ECMPod1", "VG_Aegis_Pod", "VG_Aegis_Pod" }),
        ("PRECISION", .7f, new[] { null, "AGM1_double", "AGM1_double", "AAM1_single", "AAM1_single", null, null, null, "bomb_250_glide_single", "bomb_250_glide_single" }),
        ("AIR", .8f, new[] { null, null, null, "AAM1_double", "AAM1_double", "IRMS1_double", "IRMS1_double", null, "VG_Aegis_Pod", "VG_Aegis_Pod" }),
        ("RECON / C2", 1f, new[] { null, null, null, "AAM1_single", "AAM1_single", null, null, "ECMPod1", null, null }),
        ("SILENT", 1f, new[] { null, null, null, "AAM1_single", "AAM1_single", null, null, null, null, null }),
        ("INTERCEPT", .85f, new[] { null, "AAM2_single", "AAM2_single", "AAM1_double", "AAM1_double", "IRMS1_double", "IRMS1_double", "ECMPod1", "VG_Aegis_Pod", "VG_Aegis_Pod" }),
        ("ANTI-ARMOR", .7f, new[] { null, "AGM_heavy_single", "AGM_heavy_single", "AAM1_single", "AAM1_single", "AGM1_double", "AGM1_double", "gunpod_20mm", null, null })
    };

    internal const string SilentLoadout = "SILENT";

    internal static string LoadoutName(Aircraft aircraft)
    {
        Loadout carried = aircraft.loadout;
        AircraftDefinition definition = aircraft.definition;
        StandardLoadout[] standard = definition != null && definition.aircraftParameters != null ? definition.aircraftParameters.StandardLoadouts : null;
        if (carried?.mounts == null || standard == null) return null;
        for (int i = 0; i < standard.Length; i++)
        {
            StandardLoadout s = standard[i];
            if (s.loadout == carried || WeaponsEqual(s.loadout != null ? s.loadout.mounts : null, carried.mounts)) return s.Name;
        }
        return null;
    }

    private static bool WeaponsEqual(List<Loadout.Mount> a, List<Loadout.Mount> b)
    {
        if (a == null || b == null || a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
            if (a[i].WeaponMount != b[i].WeaponMount) return false;
        return true;
    }

    internal static WeaponMount TurretMount { get; private set; }

    internal static Turret FindTurret(Aircraft aircraft) =>
        aircraft.weaponStations.Count > 0 && aircraft.weaponStations[0].Weapons.Count > 0 ? aircraft.weaponStations[0].Weapons[0].GetComponentInParent<Turret>(true) : null;

    internal static void Refit(Aircraft aircraft, AircraftParameters parameters, Dictionary<string, Transform> nodes, Transform holder, List<WeaponMount> mounts)
    {
        WeaponMount Find(string key)
        {
            for (int i = 0; i < mounts.Count; i++)
            {
                WeaponMount m = mounts[i];
                if (m != null && (m.jsonKey == key || m.name == key)) return m;
            }
            Debug.LogWarning("[Skylark] weapon mount absent, option skipped: " + key);
            return null;
        }

        TurretMount = BuildTurret(holder, nodes, Find(TurretDonor));
        var presentList = new List<int>(Anchors.Length);
        var missingNames = new List<string>();
        for (int i = 0; i < Anchors.Length; i++)
        {
            if (nodes.ContainsKey(Anchors[i])) presentList.Add(i);
            else missingNames.Add(Names[i]);
        }
        int[] present = presentList.ToArray();
        if (missingNames.Count > 0) Debug.Log("[Skylark] stations without art anchors, not offered: " + string.Join(", ", missingNames));
        var sets = new HardpointSet[present.Length];
        for (int n = 0; n < sets.Length; n++)
        {
            int i = present[n];
            Transform anchor = nodes[Anchors[i]];
            anchor.rotation = Quaternion.identity;
            var hp = new Hardpoint { transform = anchor, part = anchor.GetComponentInParent<UnitPart>(true), bayDoors = Array.Empty<BayDoor>(), BuiltInWeapons = Array.Empty<Weapon>(), BuiltInTurrets = Array.Empty<Turret>() };
            hp.pylonOptions = Array.Empty<Hardpoint.HardpointPylon>();
            var options = new List<WeaponMount>();
            if (i == 0) options.Add(TurretMount);
            else
            {
                options.Add(null);
                string[] keys = Options[i];
                for (int k = 0; k < keys.Length; k++)
                {
                    WeaponMount found = Find(keys[k]);
                    if (found != null) options.Add(found);
                }
            }
            sets[n] = new HardpointSet
            {
                name = Names[i], precludingHardpointSets = new List<byte>(), SymmetryWithPrev = i == 2 || i == 4 || i == 6 || i == 9,
                SymmetryName = Groups[i], hardpoints = new List<Hardpoint> { hp }, weaponOptions = options
            };
        }
        aircraft.weaponManager.hardpointSets = sets;
        var standardLoadouts = new StandardLoadout[Loadouts.Length];
        for (int k = 0; k < Loadouts.Length; k++)
        {
            var l = Loadouts[k];
            var fit = new List<Loadout.Mount>(present.Length);
            for (int n = 0; n < present.Length; n++)
            {
                int i = present[n];
                fit.Add(Loadout.Mount.FromWeaponMountSafe(i == 0 ? TurretMount : l.Stores[i] == null ? null : Find(l.Stores[i])));
            }
            var loadout = new Loadout(fit);
            standardLoadouts[k] = new StandardLoadout { Name = l.Name, loadout = loadout, FuelRatio = l.Fuel };
        }
        // CAS stays the default player fit (it was loadouts[1] before 0.35).
        parameters.DefaultPlayerLoadout = standardLoadouts[1].loadout;
        parameters.StandardLoadouts = standardLoadouts;
    }

    internal static WeaponInfo Halberd { get; private set; }

    private const float Muzzle = 1600f, Pierce = 340f, Blast = .02f, Visibility = 600f, Spread = .04f;
    internal const int Rounds = 300;

    private static WeaponMount BuildTurret(Transform holder, Dictionary<string, Transform> nodes, WeaponMount donor)
    {
        if (donor == null) throw new InvalidOperationException("Turret donor mount is absent: " + TurretDonor);
        WeaponMount mount = Object.Instantiate(donor);
        mount.name = TurretKey;
        mount.jsonKey = TurretKey;

        mount.disabled = false;
        mount.isEventContent = false;
        Halberd = Object.Instantiate(mount.info);
        Halberd.name = "WI_BS_Skylark_Halberd";
        Halberd.weaponName = "EMC-3 Halberd";
        Halberd.shortName = "COIL";
        Halberd.description = "Recessed chin coilgun with 1600 m/s slugs and no spin-up. Quiet on the battery (EV), overdrive on the turbine (HYBRID).";
        Halberd.muzzleVelocity = Muzzle;
        Halberd.pierceDamage = Pierce;
        Halberd.blastDamage = Blast;
        Halberd.visibilityWhenFired = Visibility;
        Halberd.maxSpeed = Muzzle;
        Halberd.weaponIcon = coilgunIcon != null ? coilgunIcon : coilgunIcon = CoilgunIcon(); // the donor's is a rotary cannon
        mount.info = Halberd;
        mount.prefab = Object.Instantiate(mount.prefab, holder);
        mount.prefab.name = TurretKey;
        mount.prefab.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        foreach (MeshRenderer renderer in mount.prefab.GetComponentsInChildren<MeshRenderer>(true)) renderer.enabled = false;

        foreach (Collider collider in mount.prefab.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
        Gun cannon = mount.prefab.GetComponentInChildren<Gun>(true);
        Turret turret = mount.prefab.GetComponentInChildren<Turret>(true);
        cannon.info = Halberd;
        cannon.magazineCapacity = Rounds;
        cannon.magazines = 0;
        cannon.fireRate = SkylarkTurret.HybridRate;
        cannon.bulletSpread = Spread;
        cannon.tracerRatio = 1;
        cannon.tracerSize = .55f;
        cannon.tracerColor = SkylarkTurret.Tracer;
        cannon.spinRate = 0f;
        cannon.pitch = 1.3f;

        cannon.heatEnabled = false;

        ParticleSystem[] rawMuzzle = cannon.muzzleParticles ?? Array.Empty<ParticleSystem>();
        var keptMuzzle = new List<ParticleSystem>(rawMuzzle.Length);
        for (int i = 0; i < rawMuzzle.Length; i++)
        {
            ParticleSystem p = rawMuzzle[i];
            if (p != null && p.name.IndexOf("smoke", StringComparison.OrdinalIgnoreCase) < 0) keptMuzzle.Add(p);
        }
        cannon.muzzleParticles = keptMuzzle.ToArray();

        // Turret.AimTurret clamps to +/-traverseRange; +/-82 deg keeps the muzzle and line-of-fire strictly ahead of the front fans (z=+4.14 m at 90 deg hover) and nose gear.
        turret.traverseRange = 82f;
        turret.traverseRate = 70f;
        turret.elevationRate = 45f;
        turret.minElevation = -60f;
        // Above +5 deg the swung-out coil stack climbs into the nose and canard-pod undersides.
        turret.maxElevation = 5f;
        if (nodes.TryGetValue("GunMuzzle", out Transform tip) && nodes.TryGetValue("GunPosition", out Transform ring))
        {
            // The gun fires from where the deployed (dropped) visual turret hangs, not from its stowed pose.
            Vector3 origin = mount.prefab.transform.position - ring.position - Vector3.up * (SkylarkTurret.DeployDrop * SkylarkTemplate.Scale / 1.15f);
            if (nodes.TryGetValue("GunTurret_Yaw", out Transform yaw) && nodes.TryGetValue("GunTurret_Pitch", out Transform pitch))
            {
                turret.transform.position = origin + yaw.position;
                Transform elevation = turret.elevationTransform;

                if (elevation == null)
                {
                    elevation = cannon.transform;
                    turret.elevationTransform = elevation;
                }
                elevation.position = origin + pitch.position;
            }
            Transform muzzle = SkylarkTemplate.Empty("SkylarkMuzzle", cannon.transform, origin + tip.position);
            cannon.muzzles = new[] { muzzle };
            foreach (ParticleSystem particles in cannon.muzzleParticles ?? Array.Empty<ParticleSystem>()) particles.transform.position = muzzle.position;
        }
        else Debug.Log("[Skylark] GunMuzzle absent: the turret fires from its donor muzzle");
        mount.emptyMass = 120f;
        mount.emptyDrag = .005f;
        mount.Initialize();
        mount.mountName = "EMC-3 Halberd coilgun";
        mount.mass = mount.emptyMass + mount.ammo * mount.info.massPerRound;
        mount.drag = mount.emptyDrag;
        return mount;
    }

    private static Sprite coilgunIcon;

    // A side view in the 512x256 of the game's store icons: breech, rail and five coil rings, white on clear.
    private static Sprite CoilgunIcon()
    {
        const int Width = 512, Height = 256;
        var pixels = new Color32[Width * Height];
        void Box(int left, int bottom, int right, int top)
        {
            for (int y = bottom; y < top; y++)
                for (int x = left; x < right; x++) pixels[y * Width + x] = new Color32(255, 255, 255, 255);
        }
        Box(30, 104, 150, 168); // breech
        Box(56, 70, 116, 104); // its cells underneath
        Box(150, 124, 470, 140); // rail
        for (int i = 0; i < 5; i++) Box(176 + 56 * i, 92, 208 + 56 * i, 172); // coils
        Box(470, 116, 492, 148); // muzzle
        var texture = new Texture2D(Width, Height, TextureFormat.RGBA32, true) { name = "BS_Skylark_Halberd_Icon", hideFlags = HideFlags.HideAndDontSave };
        texture.SetPixels32(pixels);
        texture.Apply(true, true);
        Sprite made = Sprite.Create(texture, new Rect(0f, 0f, Width, Height), new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect); // unreadable texture
        made.name = texture.name;
        made.hideFlags = HideFlags.HideAndDontSave;
        return made;
    }
}

/// <summary>
/// Moves and lights the VS-4 Skylark's visible Halberd chin gun: bay doors, drop-down, aiming, recoil and coil glow, and
/// slows and quietens its fire on battery power.
/// </summary>
internal sealed class SkylarkTurret : MonoBehaviour
{
    internal const float EvRate = 300f, HybridRate = 550f;
    internal static readonly Color Tracer = new Color(.25f, 1.6f, 2.6f);
    private const float Recoil = .035f, RecoilReturn = .09f, RippleSeconds = .1f, GlowSeconds = .05f, DeploySeconds = .25f, EvVolume = .45f;
    // Deployed, the turret drops below the chin fairing's lip so the coil stack clears it when the barrel swings abeam.
    internal const float DeployDrop = .05f;
    private const float DoorOpenAngle = 72f;
    private static Material coilLit;
    [SerializeField] private Transform yaw, pitch, barrel;
    [SerializeField] private Transform[] doors;
    [SerializeField] private bool hasDoors;
    [SerializeField] private float stowPitch;
    [SerializeField] private Renderer[] coils;
    [SerializeField] private Renderer glow;
    private Material[] coilRest;
    private bool[] coilOn;
    private Material glowRest;
    private Light glowLight;
    private Quaternion yawRest, pitchRest;
    private SkylarkHinge[] doorHinges;
    private MaterialPropertyBlock armedBlock;
    private Vector3 yawAxis, pitchAxis, barrelPosition, barrelAxis, yawPosition, yawDrop;
    private Turret turret;
    private Transform elevation;
    private Gun gun;
    private Aircraft aircraft;
    private SkylarkDrive drive;
    private UnitPart nosePart;
    private AudioSource[] sources;
    private float[] volumes;
    private ParticleSystem[] flashes;
    private float nextSearch, kick, ripple = 1f, flash, deploy;
    private int lastAmmo = -1, armedState = -1;
    private bool electric, tuned, glowOn;

    internal int Shots { get; private set; }
    internal int Ripples { get; private set; }
    internal float Rate { get; private set; }
    internal float Deploy => deploy;
    internal int CoilCount => coils != null ? coils.Length : 0;
    internal bool HasBayDoors => hasDoors;

    internal void Configure(Dictionary<string, Transform> nodes)
    {
        yaw = nodes["GunTurret_Yaw"];
        pitch = nodes["GunTurret_Pitch"];
        barrel = nodes.TryGetValue("GunBarrel", out Transform b) ? b : null;
        doors = new[] { nodes.TryGetValue("GunBayDoor_R", out Transform dr) ? dr : null,
                        nodes.TryGetValue("GunBayDoor_L", out Transform dl) ? dl : null };
        hasDoors = dr != null || dl != null;
        stowPitch = nodes.ContainsKey("ChinFairing") ? -19f : -8f;
        var coilList = new List<Renderer>(6);
        for (int i = 0; i < 6; i++)
        {
            if (nodes.TryGetValue("GunCoil" + i, out Transform c))
            {
                Renderer r = c.GetComponent<Renderer>();
                if (r != null) coilList.Add(r);
            }
        }
        coils = coilList.ToArray();
        glow = nodes.TryGetValue("GunGlow", out Transform g) ? g.GetComponent<Renderer>() : null;
        if (coils.Length > 0 || glow != null) CoilMaterial();
    }

    private static void CoilMaterial()
    {
        if (coilLit != null || SkylarkLights.WhiteLit == null) return;
        coilLit = new Material(SkylarkLights.WhiteLit) { name = "BS_Skylark_CoilLit", hideFlags = HideFlags.DontUnloadUnusedAsset };
        foreach (string property in new[] { "_EmissionColor", "_Color", "_BaseColor", "_TintColor" })
            if (coilLit.HasProperty(property)) coilLit.SetColor(property, Tracer);
    }

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        drive = GetComponent<SkylarkDrive>();
        nosePart = yaw != null ? yaw.GetComponentInParent<UnitPart>(true) : null;
        yawRest = yaw.localRotation;
        pitchRest = pitch.localRotation;
        yawPosition = yaw.localPosition;
        yawDrop = yaw.parent.InverseTransformVector(-transform.up * (DeployDrop * SkylarkTemplate.Scale / 1.15f));
        yawAxis = yaw.parent.InverseTransformDirection(transform.up);
        pitchAxis = pitch.parent.InverseTransformDirection(transform.right);
        doorHinges = new SkylarkHinge[doors != null ? doors.Length : 0];
        for (int i = 0; i < doorHinges.Length; i++)
            if (doors[i] != null) doorHinges[i] = new SkylarkHinge(transform, doors[i], Vector3.forward, i == 0 ? -DoorOpenAngle : DoorOpenAngle);
        coilRest = new Material[coils.Length];
        for (int i = 0; i < coils.Length; i++) coilRest[i] = coils[i].sharedMaterial;
        coilOn = new bool[coils.Length];
        armedBlock = new MaterialPropertyBlock();
        if (glow != null)
        {
            glowRest = glow.sharedMaterial;
            glowLight = new GameObject("SkylarkHalberdGlow").AddComponent<Light>();
            glowLight.transform.SetParent(glow.transform, false);
            glowLight.type = LightType.Point;
            glowLight.color = new Color(.3f, .85f, 1f);
            glowLight.range = 2.5f * SkylarkTemplate.Scale;
            glowLight.shadows = LightShadows.None;
            glowLight.enabled = false;
        }
        if (barrel == null) return;
        barrelPosition = barrel.localPosition;

        barrelAxis = barrel.parent.InverseTransformDirection(transform.forward).normalized;
    }

    private bool Find()
    {
        if (turret != null) return true;
        if (Time.time < nextSearch) return false;
        nextSearch = Time.time + 1f;
        turret = SkylarkWeapons.FindTurret(aircraft);
        gun = turret != null ? aircraft.weaponStations[0].Weapons[0] as Gun : null;
        if (gun == null) { turret = null; return false; }
        elevation = turret.elevationTransform;
        sources = gun.GetComponents<AudioSource>();
        volumes = new float[sources.Length];
        for (int i = 0; i < sources.Length; i++) volumes[i] = sources[i].volume;
        flashes = gun.muzzleParticles ?? Array.Empty<ParticleSystem>();
        lastAmmo = gun.ammo;
        tuned = false;
        return true;
    }

    private void Tune()
    {
        bool ev = drive != null && drive.Electric;
        if (tuned && ev == electric) return;
        tuned = true;
        electric = ev;
        Rate = ev ? EvRate : HybridRate;
        gun.fireRate = Rate;
        gun.fireInterval = 60f / Rate;
        for (int i = 0; i < sources.Length; i++) if (sources[i] != null) sources[i].volume = volumes[i] * (ev ? EvVolume : 1f);
        foreach (ParticleSystem particles in flashes)
        {
            if (particles == null) continue;
            ParticleSystem.MainModule main = particles.main;
            main.startColor = ev ? new Color(.35f, .85f, 1f, .35f) : new Color(.55f, .95f, 1f, 1f);
        }
        if (glowLight != null) glowLight.intensity = ev ? .6f : 1.8f;
    }

    private void LateUpdate()
    {
        if (yaw == null || pitch == null) return;
        if (nosePart != null && nosePart.IsDetached())
        {
            if (glowLight != null && glowLight.enabled) glowLight.enabled = false;
            if (glow != null && glowOn) { glowOn = false; glow.sharedMaterial = glowRest; }
            for (int i = 0; i < coils.Length; i++)
                if (coilOn[i] && coils[i] != null) { coilOn[i] = false; coils[i].sharedMaterial = coilRest[i]; }
            UpdateArmedStandby(false);
            return;
        }
        if (!Find()) return;
        Tune();
        int ammo = gun.ammo;
        bool fired = ammo < lastAmmo;
        if (fired)
        {
            Shots += lastAmmo - ammo;
            Ripples++;
            kick = Recoil;
            ripple = 0f;
            flash = GlowSeconds;
        }
        lastAmmo = ammo;
        float dt = Time.deltaTime;
        float yawAngle = Mathf.DeltaAngle(0f, turret.transform.localEulerAngles.y), pitchAngle = Mathf.DeltaAngle(0f, elevation.localEulerAngles.x);

        bool selected = !aircraft.disabled && aircraft.weaponStations.Count > 0
            && aircraft.weaponManager.currentWeaponStation == aircraft.weaponStations[0];
        deploy = fired ? 1f : Mathf.MoveTowards(deploy, selected ? 1f : 0f, dt / DeploySeconds);

        float fold = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(hasDoors ? (deploy - .2f) / .8f : deploy));
        yaw.localRotation = Quaternion.AngleAxis(yawAngle * fold, yawAxis) * yawRest;
        yaw.localPosition = yawPosition + yawDrop * fold;
        pitch.localRotation = Quaternion.AngleAxis(Mathf.Lerp(stowPitch, pitchAngle, fold), pitchAxis) * pitchRest;
        float doorPhase = Mathf.Clamp01(deploy / .25f);
        if (doorHinges != null)
            foreach (SkylarkHinge hinge in doorHinges)
                if (hinge != null) hinge.Set(doorPhase);
        if (barrel != null && (kick > 0f || barrel.localPosition != barrelPosition))
        {
            kick = Mathf.MoveTowards(kick, 0f, dt * Recoil / RecoilReturn);
            barrel.localPosition = barrelPosition - barrelAxis * kick;
        }
        if (ripple < 1f || Array.IndexOf(coilOn, true) >= 0) // per frame: LINQ Any boxes an enumerator
        {
            ripple = Mathf.Min(1f, ripple + dt / RippleSeconds);
            for (int i = 0; i < coils.Length; i++)
            {
                bool on = ripple < 1f && Mathf.Abs(ripple * coils.Length - i - .5f) < 1f;
                if (on == coilOn[i] || coils[i] == null) continue;
                coilOn[i] = on;
                if (i == 0 && on) { armedBlock.Clear(); coils[0].SetPropertyBlock(armedBlock); armedState = -1; }
                coils[i].sharedMaterial = on ? coilLit : coilRest[i];
            }
        }
        UpdateArmedStandby(selected && !aircraft.disabled && aircraft.Ignition);
        flash -= dt;
        bool lit = flash > 0f;
        if (glow != null && lit != glowOn)
        {
            glowOn = lit;
            glow.sharedMaterial = lit && coilLit != null ? coilLit : glowRest;
            glowLight.enabled = lit;
        }
    }

    private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    private void UpdateArmedStandby(bool armed)
    {
        if (coils == null || coils.Length == 0 || coils[0] == null || armedBlock == null || coilOn[0]) return;
        int nextState = !armed ? 0 : drive != null && drive.Charge < SkylarkDrive.Floor ? 3 : electric ? 1 : 2;
        if (nextState == armedState) return;
        armedState = nextState;
        if (nextState == 0)
        {
            armedBlock.Clear();
            coils[0].SetPropertyBlock(armedBlock);
            return;
        }
        Color glowColor = nextState == 3 ? new Color(1.1f, .45f, .08f)
            : nextState == 1 ? new Color(.08f, .45f, .70f)
            : new Color(.22f, 1.05f, 1.45f);
        armedBlock.SetColor(EmissionColorId, glowColor);
        coils[0].SetPropertyBlock(armedBlock);
    }
}
