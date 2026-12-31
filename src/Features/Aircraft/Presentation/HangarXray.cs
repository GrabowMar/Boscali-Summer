using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Airframes.Domain;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

// What the player points at: its name, a figure, what the chosen round does to it and what lies behind it for that round.
internal readonly struct HangarFinding
{
    public readonly string Title, Fact, Verdict, Beyond;

    public HangarFinding(string title, string fact, string verdict, string beyond)
    {
        Title = title;
        Fact = fact;
        Verdict = verdict;
        Beyond = beyond;
    }
}

// Shows the aircraft on the apron with glass for a skin and its insides in colour, or painted by how many hits each part takes.
// The aircraft keeps its own materials: its pieces are only left out of the picture, and drawn from here in others. So liveries,
// tuning and stores can change underneath, and Skin gives back exactly what was there.
internal sealed class HangarXray
{
    private const string GlassBundle = "BoscaliSummer.Spooktober.spooktober.bundle", GlassShader = "Boscali/RadGhost";
    private const float SweepSeconds = .9f, Reach = 400f;

    // The colours of the systems, as bright as painted parts in the sun.
    internal static readonly Color[] Systems =
    {
        new Color(1f, .48f, .06f), new Color(1f, .85f, .15f), new Color(.3f, .9f, .42f), new Color(.95f, .1f, .3f), new Color(.2f, .6f, 1f), new Color(.72f, .42f, 1f),
    };

    // From a part that falls to a burst to one that shrugs the round off.
    internal static readonly Color[] Steps =
    {
        new Color(.88f, .12f, .1f), new Color(.95f, .45f, .1f), new Color(.95f, .8f, .2f), new Color(.35f, .75f, .32f), new Color(.2f, .48f, .75f),
    };

    private sealed class Module
    {
        public HangarSystem System;
        public string Name, Fact = "";
        public UnitPart Part;
        public ArmorProperties Armour;      // its own, where the game gives it one
        public float Health;                // what it must lose to stop working; 0: goes with its part
        public Func<int, string> Fate;
        public int Stores;                  // alike weapons on one pylon or in one launcher
        public readonly List<Piece> Pieces = new();
    }

    private sealed class Piece
    {
        public Mesh Mesh;
        public Transform At;
        public Matrix4x4 Local = Matrix4x4.identity;
        public Renderer Own;
        public UnitPart Part;
        public Module Module;
        public float Along;                 // 0 at the nose, 1 at the tail: when the sweep passes it
    }

    private static Material glass, fuel;
    private static Material[] solid, lit, armour, armourLit;
    private static Mesh engineShape, boxShape, drumShape, dishShape, ballShape, barrelShape;
    private static List<WeaponInfo> rounds;
    private static int roundIndex = -1;

    private readonly RaycastHit[] struck = new RaycastHit[64];
    private readonly List<Piece> pieces = new();
    private readonly List<Module> modules = new();
    private readonly List<Mesh> baked = new();
    // The game's coarse models for a distant view. They would show as a skin over what is drawn here.
    private readonly HashSet<Renderer> far = new();
    private Aircraft aircraft;
    private float sweep;
    private bool stale;
    private Module pointedModule;
    private UnitPart pointedPart;

    internal HangarView View { get; private set; }
    // One system alone, or -1 for all.
    internal int Only { get; private set; } = -1;
    internal static bool Works => Glass != null;
    internal int Count(HangarSystem system) => modules.Count(module => module.System == system);
    internal static WeaponInfo Round => Rounds.Count > 0 ? Rounds[roundIndex] : null;

    private static Material Glass
    {
        get
        {
            if (glass != null) return glass;
            Shader shader = AssetStore.Shader(GlassBundle, GlassShader);
            if (shader == null) return null;
            glass = Ghost(shader, "Hangar glass", .55f, .05f, 2.2f, new Color(.95f, .8f, .72f));
            fuel = Ghost(shader, "Hangar fuel", 1f, .34f, 1.4f, new Color(3.2f, 1.5f, .04f));
            fuel.renderQueue = glass.renderQueue - 1;
            return glass;
        }
    }

    private static Material Ghost(Shader shader, string name, float light, float body, float rim, Color tint)
    {
        var made = new Material(shader) { name = name, hideFlags = HideFlags.DontUnloadUnusedAsset };
        made.SetFloat(Shader.PropertyToID("_Intensity"), light);
        made.SetFloat(Shader.PropertyToID("_BodyAlpha"), body);
        made.SetFloat(Shader.PropertyToID("_RimPower"), rim);
        made.SetFloat(Shader.PropertyToID("_NoiseScale"), 0f);
        made.SetFloat(Shader.PropertyToID("_ScanStrength"), 0f);
        made.SetFloat(Shader.PropertyToID("_ShimmerScale"), 0f);
        made.SetColor(Shader.PropertyToID("_PhaseTint"), tint);
        return made;
    }

    private static Material Paint(Color colour, string name)
    {
        var made = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name, hideFlags = HideFlags.DontUnloadUnusedAsset };
        made.SetColor(ShaderIds.BaseColor, colour);
        // Some light of its own, so that the colours still tell apart at night and under a dark sky.
        made.EnableKeyword("_EMISSION");
        made.SetColor(ShaderIds.EmissionColor, colour * .3f);
        made.SetFloat(ShaderIds.Metallic, 0f);
        made.SetFloat(ShaderIds.Smoothness, .35f);
        return made;
    }

    private static void MakePaint()
    {
        if (solid != null && solid[0] != null) return;
        solid = Array.ConvertAll(Systems, colour => Paint(colour, "Hangar system"));
        lit = Array.ConvertAll(Systems, colour => Paint(Color.Lerp(colour, Color.white, .6f), "Hangar system lit"));
        armour = Array.ConvertAll(Steps, colour => Paint(colour, "Hangar armour"));
        armourLit = Array.ConvertAll(Steps, colour => Paint(Color.Lerp(colour, Color.white, .6f), "Hangar armour lit"));
    }

    // Every gun the game knows, the weakest round first.
    private static List<WeaponInfo> Rounds
    {
        get
        {
            if (rounds != null) return rounds;
            rounds = Encyclopedia.i.weaponMounts.Where(mount => mount != null && mount.info != null && mount.info.gun && mount.info.pierceDamage > 0f)
                .Select(mount => mount.info).GroupBy(info => (info.pierceDamage, info.blastDamage)).Select(same => same.First())
                .OrderBy(info => info.pierceDamage).ThenBy(info => info.blastDamage).ToList();
            // A light one to begin with: the heavy ones break everything at once and show no difference between parts.
            roundIndex = rounds.Count / 3;
            return rounds;
        }
    }

    internal static void StepRound(int step)
    {
        if (Rounds.Count > 0) roundIndex = (roundIndex + step % Rounds.Count + Rounds.Count) % Rounds.Count;
    }

    // ---- what is shown ----

    internal void Show(HangarView view, Aircraft on)
    {
        if (view != HangarView.Skin && Glass == null) return;
        if (view == View && on == aircraft) return;
        Drop();
        View = view;
        aircraft = on;
        Only = -1;
        sweep = AvMotion.ReducedMotion ? 1f : 0f;
        stale = view != HangarView.Skin;
    }

    internal void Solo(int system) => Only = Only == system ? -1 : system;

    // Stores or parts changed. The game removes the old ones at the end of the frame, so the look is taken again in the next.
    internal void Changed() => stale = View != HangarView.Skin;

    internal void LookAway()
    {
        pointedModule = null;
        pointedPart = null;
    }

    internal void Drop()
    {
        foreach (Piece piece in pieces)
            if (piece.Own != null) piece.Own.forceRenderingOff = false;
        foreach (Renderer coarse in far)
            if (coarse != null) coarse.forceRenderingOff = false;
        foreach (Mesh mesh in baked) Object.Destroy(mesh);
        pieces.Clear();
        modules.Clear();
        baked.Clear();
        far.Clear();
        pointedModule = null;
        pointedPart = null;
        View = HangarView.Skin;
        stale = false;
    }

    internal void Tick()
    {
        if (View == HangarView.Skin) return;
        if (aircraft == null) { Drop(); return; }
        if (stale)
        {
            HangarView view = View;
            int only = Only;
            Drop();
            View = view;
            Only = only;
            Collect();
        }
        sweep = Mathf.MoveTowards(sweep, 1f, Time.unscaledDeltaTime / SweepSeconds);
        foreach (Piece piece in pieces) Draw(piece);
    }

    private void Draw(Piece piece)
    {
        if (piece.At == null) return;
        bool passed = piece.Along <= sweep;
        if (piece.Own != null)
        {
            piece.Own.forceRenderingOff = passed;
            if (!piece.Own.enabled || !piece.Own.gameObject.activeInHierarchy) return;
        }
        if (!passed) return;
        Material look = Look(piece);
        Matrix4x4 at = piece.At.localToWorldMatrix * piece.Local;
        for (int part = 0; part < piece.Mesh.subMeshCount; part++)
            Graphics.DrawMesh(piece.Mesh, at, look, 0, null, part, null, View == HangarView.Armour ? ShadowCastingMode.On : ShadowCastingMode.Off, View == HangarView.Armour);
    }

    private Material Look(Piece piece)
    {
        if (View == HangarView.Armour)
            return (piece.Part != null && piece.Part == pointedPart ? armourLit : armour)[piece.Part != null ? HangarHit.Step(Fate(piece.Part, null).Hits) : 4];
        Module module = piece.Module;
        if (module == null) return glass;
        int system = (int)module.System;
        if (Only >= 0 && Only != system) return glass;
        if (module == pointedModule) return lit[system];
        return module.System == HangarSystem.Fuel ? fuel : solid[system];
    }

    // ---- taking the aircraft apart ----

    private void Collect()
    {
        MakePaint();
        MakeShapes();
        var parted = new Dictionary<Renderer, Module>();
        if (View == HangarView.Xray)
        {
            foreach (Weapon weapon in AircraftParts.Find<Weapon>(aircraft)) AddWeapon(weapon, parted);
            foreach (IEngine engine in AircraftParts.Find<IEngine>(aircraft)) AddEngine(engine);
            foreach (IGrouping<UnitPart, FuelTank> tanks in AircraftParts.Find<FuelTank>(aircraft).GroupBy(tank => tank.part)) AddTank(tanks);
            for (int i = 0; i < aircraft.pilots.Length; i++) AddPilot(aircraft.pilots[i], i);
            foreach (TargetDetector eye in AircraftParts.Find<TargetDetector>(aircraft)) AddEye(eye);
            foreach (LaserDesignator laser in AircraftParts.Find<LaserDesignator>(aircraft))
                AddBox(HangarSystem.Sensors, MfdStrings.Hangar.ModuleLaser, "", laser.transform, ballShape, .3f);
            foreach (Countermeasure defence in AircraftParts.Find<Countermeasure>(aircraft)) AddDefence(defence);
            foreach (PowerSupply power in AircraftParts.Find<PowerSupply>(aircraft))
                AddBox(HangarSystem.Defence, MfdStrings.Hangar.ModulePower, "", power.transform, boxShape, .45f);
        }
        foreach (LODGroup group in AircraftParts.Find<LODGroup>(aircraft))
        {
            LOD[] levels = group.GetLODs();
            for (int i = 1; i < levels.Length; i++) far.UnionWith(levels[i].renderers);
            if (levels.Length > 0) far.ExceptWith(levels[0].renderers);
        }
        far.RemoveWhere(coarse => coarse == null);
        foreach (Renderer coarse in far) coarse.forceRenderingOff = true;
        foreach (Renderer own in AircraftParts.Find<Renderer>(aircraft))
        {
            if (own is not MeshRenderer and not SkinnedMeshRenderer || far.Contains(own)) continue;
            // Our own aircraft carry ribs and spars under the skin. The game shows them only through a hole.
            bool ribs = View == HangarView.Xray && own.name.EndsWith(AirframeInternals.Structure, StringComparison.Ordinal);
            if (!ribs && (!own.enabled || !own.gameObject.activeInHierarchy)) continue;
            parted.TryGetValue(own, out Module module);
            UnitPart part = own.GetComponentInParent<UnitPart>(true);
            if (View == HangarView.Armour && (part == null || own.GetComponentInParent<Weapon>(true) != null)) continue;
            if (Take(own, module, part) is { } piece && ribs) piece.Own = null;
        }
        Vector3 nose = aircraft.transform.forward;
        float low = float.PositiveInfinity, high = float.NegativeInfinity;
        foreach (Piece piece in pieces)
        {
            piece.Along = -Vector3.Dot(nose, (piece.At.localToWorldMatrix * piece.Local).MultiplyPoint3x4(piece.Mesh.bounds.center));
            low = Mathf.Min(low, piece.Along);
            high = Mathf.Max(high, piece.Along);
        }
        foreach (Piece piece in pieces) piece.Along = Mathf.InverseLerp(low, high, piece.Along);
    }

    private Piece Take(Renderer own, Module module, UnitPart part)
    {
        Mesh mesh = null;
        if (own is SkinnedMeshRenderer body)
        {
            if (body.sharedMesh == null) return null;
            mesh = new Mesh { name = "Hangar pose" };
            body.BakeMesh(mesh, true);
            baked.Add(mesh);
        }
        else if (own.TryGetComponent(out MeshFilter filter)) mesh = filter.sharedMesh;
        if (mesh == null) return null;
        return Add(new Piece { Mesh = mesh, At = own.transform, Own = own, Part = part, Module = module });
    }

    private Piece Add(Piece piece)
    {
        pieces.Add(piece);
        piece.Module?.Pieces.Add(piece);
        return piece;
    }

    private Module Found(HangarSystem system, string name, string fact, Component of)
    {
        var module = new Module { System = system, Name = name, Fact = fact, Part = of.GetComponentInParent<UnitPart>(true) };
        modules.Add(module);
        return module;
    }

    // A shape of ours, standing in the aircraft's own axes.
    private void Stand(Module module, Mesh shape, Transform at, Vector3 where, Quaternion turn, Vector3 size) =>
        Add(new Piece { Mesh = shape, At = at, Local = at.worldToLocalMatrix * Matrix4x4.TRS(where, turn, size), Part = module.Part, Module = module });

    // Without a place of its own on the aircraft there is nothing true to show.
    private bool Placed(Transform at) => at != null && at != aircraft.transform;

    private void AddBox(HangarSystem system, string name, string fact, Transform at, Mesh shape, float size)
    {
        if (!Placed(at)) return;
        Stand(Found(system, name, fact, at), shape, at, at.position, aircraft.transform.rotation, Vector3.one * size);
    }

    private void AddWeapon(Weapon weapon, Dictionary<Renderer, Module> parted)
    {
        if (weapon.info == null || !weapon.gameObject.activeInHierarchy) return;
        bool gun = weapon is Gun;
        UnitPart holds = weapon.GetComponentInParent<UnitPart>(true);
        Module module = gun ? null : modules.Find(other => other.Stores > 0 && other.Part == holds && other.Name == weapon.info.weaponName);
        module ??= Found(HangarSystem.Weapons, weapon.info.weaponName, gun ? MfdStrings.Hangar.FactRounds(weapon.ammo) : "", weapon);
        if (!gun)
        {
            module.Stores++;
            string mass = weapon.info.massPerRound > 0f ? UnitConverter.WeightReading(weapon.info.massPerRound) : "";
            module.Fact = module.Stores == 1 ? mass : mass.Length > 0 ? module.Stores + " × " + mass : module.Stores + " ×";
        }
        bool seen = false;
        foreach (Renderer own in weapon.GetComponentsInChildren<Renderer>(true))
        {
            if (own is not MeshRenderer and not SkinnedMeshRenderer || !own.enabled || !own.gameObject.activeInHierarchy) continue;
            parted[own] = module;
            seen = true;
        }
        if (seen) return;
        // A gun inside the airframe has no body in the game, only a muzzle.
        Transform muzzle = weapon is Gun { muzzles: { Length: > 0 } } cannon ? cannon.muzzles[0] : null;
        if (!Placed(muzzle))
        {
            if (module.Pieces.Count == 0 && module.Stores <= 1) modules.Remove(module);
            return;
        }
        Stand(module, barrelShape, muzzle, muzzle.position, Quaternion.LookRotation(muzzle.forward, aircraft.transform.up), Vector3.one * 2f);
    }

    private void AddEngine(IEngine engine)
    {
        if (engine is not Component part) return;
        Quaternion ahead = aircraft.transform.rotation;
        JetNozzle[] nozzles = engine switch { Turbojet jet => jet.nozzles, Turbofan fan => fan.nozzles, _ => null };
        if (nozzles != null)
        {
            Vector3 tail = Vector3.zero;
            int count = 0;
            foreach (JetNozzle nozzle in nozzles)
            {
                if (nozzle == null) continue;
                tail += nozzle.transform.position;
                count++;
            }
            if (count == 0 && !Placed(part.transform)) return;
            tail = count > 0 ? tail / count : part.transform.position;
            float thrust = engine.GetMaxThrust(), width = HangarShapes.JetWidth(thrust);
            Module jetEngine = Found(HangarSystem.Engines, MfdStrings.Hangar.ModuleEngine, MfdStrings.Hangar.FactThrust(thrust * .001f), part);
            if (engine is Turbofan armoured) jetEngine.Armour = armoured.armorProperties;
            Bounds room = Body(jetEngine.Part) is { } hull ? hull.localBounds : default;
            if (room.size != Vector3.zero) width = Mathf.Min(width, Mathf.Max(.3f, .92f * Mathf.Min(room.size.x, room.size.y)));
            Stand(jetEngine, engineShape, part.transform, tail, ahead, new Vector3(width, width, width * 3.6f));
            return;
        }
        if (!Placed(part.transform)) return;
        if (engine is TurbineEngine turbine)
        {
            float width = Mathf.Clamp(.45f * Mathf.Sqrt(Mathf.Max(turbine.maxPower, 0f) / 1.4e6f), .3f, 1.2f);
            Stand(Found(HangarSystem.Engines, MfdStrings.Hangar.ModuleTurbine, UnitConverter.PowerReading(turbine.maxPower * .001f), part),
                engineShape, part.transform, part.transform.position - aircraft.transform.forward * width * 1.4f, ahead, new Vector3(width, width, width * 2.8f));
            return;
        }
        // What the engines turn: a rotor's shaft stands up, a propeller's lies along the aircraft.
        bool rotor = engine is RotorShaft;
        Stand(Found(HangarSystem.Engines, rotor ? MfdStrings.Hangar.ModuleRotorGear : MfdStrings.Hangar.ModuleFanGear, "", part), drumShape, part.transform, part.transform.position,
            rotor ? Quaternion.LookRotation(aircraft.transform.up, aircraft.transform.forward) : ahead, Vector3.one * .6f);
    }

    // The largest piece of the airframe that belongs to this part and to no part further out.
    private static Renderer Body(UnitPart part)
    {
        if (part == null) return null;
        Renderer best = null;
        float most = 0f;
        foreach (MeshRenderer own in part.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (!own.enabled || !own.gameObject.activeInHierarchy || own.GetComponentInParent<UnitPart>(true) != part || own.GetComponentInParent<Weapon>(true) != null) continue;
            Vector3 size = own.localBounds.size;
            float volume = size.x * size.y * size.z;
            if (volume <= most) continue;
            most = volume;
            best = own;
        }
        return best;
    }

    private void AddTank(IGrouping<UnitPart, FuelTank> tanks)
    {
        Renderer body = Body(tanks.Key);
        if (body == null || !body.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null) return;
        float holds = tanks.Sum(tank => tank.fuelCapacity);
        Module module = Found(HangarSystem.Fuel, MfdStrings.Hangar.ModuleTank, UnitConverter.WeightReading(holds), tanks.Key);
        module.Health = HangarHit.Health - tanks.Max(tank => tank.leakThreshold);
        module.Fate = MfdStrings.Hangar.FateLeaks;
        Bounds box = filter.sharedMesh.bounds;
        Vector3 size = Vector3.Scale(box.size, body.transform.lossyScale);
        float scale = HangarShapes.TankScale(holds, Mathf.Abs(size.x * size.y * size.z));
        Add(new Piece
        {
            Mesh = filter.sharedMesh, At = body.transform, Part = tanks.Key, Module = module,
            Local = Matrix4x4.Translate(box.center) * Matrix4x4.Scale(Vector3.one * scale) * Matrix4x4.Translate(-box.center),
        });
    }

    private void AddPilot(Pilot pilot, int seat)
    {
        if (pilot == null || pilot.category != Pilot.Category.Living || pilot.skinnedMeshRenderer == null) return;
        Module module = Found(HangarSystem.Crew, seat == 0 ? MfdStrings.Hangar.ModulePilot : MfdStrings.Hangar.ModuleCrew, "", pilot);
        module.Armour = pilot.armorProperties;
        module.Health = HangarHit.Health;
        module.Fate = MfdStrings.Hangar.FateKilled;
        // The menu hides the pilot, so its picture is not one to give back.
        if (Take(pilot.skinnedMeshRenderer, module, module.Part) is { } body) body.Own = null;
        else modules.Remove(module);
    }

    private void AddEye(TargetDetector eye)
    {
        Transform at = Placed(eye.scanner) ? eye.scanner : Placed(eye.transform) ? eye.transform : eye.part != null ? eye.part.transform : null;
        if (eye is Radar radar)
            AddBox(HangarSystem.Sensors, MfdStrings.Hangar.ModuleRadar, MfdStrings.Hangar.FactRange(UnitConverter.DistanceReading(radar.RadarParameters.maxRange)), at, dishShape, .7f);
        else AddBox(HangarSystem.Sensors, MfdStrings.Hangar.ModuleSensor, MfdStrings.Hangar.FactRange(UnitConverter.DistanceReading(eye.visualRange)), at, ballShape, .35f);
    }

    private void AddDefence(Countermeasure defence)
    {
        if (defence is FlareEjector flares && flares.ejectionPoints is { Length: > 0 })
        {
            foreach (FlareEjector.EjectionPoint point in flares.ejectionPoints)
                AddBox(HangarSystem.Defence, defence.displayName, MfdStrings.Hangar.FactLeft(defence.ammo), point.transform, boxShape, .3f);
            return;
        }
        AddBox(HangarSystem.Defence, defence.displayName, defence is RadarJammer ? "" : MfdStrings.Hangar.FactLeft(defence.ammo), defence.transform, boxShape, .4f);
    }

    // ---- pointing and hitting ----

    // What a round of the chosen gun meets along this line. False when it meets nothing of the aircraft.
    internal bool Look(Ray line, out HangarFinding finding)
    {
        finding = default;
        pointedModule = null;
        pointedPart = null;
        if (View == HangarView.Skin || aircraft == null || stale) return false;
        int count = Physics.RaycastNonAlloc(line, struck, Reach, PhysicsLayers.IgnoreCollisionsMask, QueryTriggerInteraction.Ignore);
        var parts = new List<(float Far, UnitPart Part)>();
        for (int i = 0; i < count; i++)
        {
            UnitPart part = struck[i].collider.GetComponentInParent<UnitPart>();
            if (part != null && part.parentUnit == aircraft) parts.Add((struck[i].distance, part));
        }
        parts.Sort((a, b) => a.Far.CompareTo(b.Far));
        var inside = new List<(float Far, Module Module)>();
        foreach (Module module in modules)
        {
            if (Only >= 0 && Only != (int)module.System) continue;
            float near = float.PositiveInfinity;
            foreach (Piece piece in module.Pieces)
                if (piece.At != null && Meets(line, piece, out float far)) near = Mathf.Min(near, far);
            if (near < Reach) inside.Add((near, module));
        }
        inside.Sort((a, b) => a.Far.CompareTo(b.Far));

        if (inside.Count > 0) pointedModule = inside[0].Module;
        else if (parts.Count > 0) pointedPart = parts[0].Part;
        else return false;

        // How far the round gets: each part takes its share, until one stops it.
        WeaponInfo round = Round;
        float strength = round != null ? round.pierceDamage : 0f, stop = Reach;
        foreach ((float far, UnitPart part) in parts)
        {
            strength = HangarHit.Behind(strength, part.armorProperties.pierceArmor, round != null ? round.pierceDamage : 0f);
            if (strength > 0f) continue;
            stop = far;
            break;
        }
        var behind = inside.Where(hit => hit.Module != pointedModule && hit.Module.Name != pointedModule?.Name && hit.Far <= stop).Select(hit => hit.Module.Name).Distinct().Take(3).ToArray();
        string beyond = behind.Length > 0 ? MfdStrings.Hangar.HitsBehind(string.Join(", ", behind)) : "";
        if (pointedModule != null)
        {
            bool reached = inside[0].Far <= stop || round == null;
            finding = new HangarFinding(pointedModule.Name, pointedModule.Fact,
                reached ? Fate(pointedModule.Part, pointedModule).Text : MfdStrings.Hangar.FateShielded, reached ? beyond : "");
        }
        else
            finding = new HangarFinding(Place(pointedPart), MfdStrings.Hangar.FactArmour(pointedPart.armorProperties.pierceArmor), Fate(pointedPart, null).Text, beyond);
        return true;
    }

    private static bool Meets(Ray line, Piece piece, out float far)
    {
        Matrix4x4 at = piece.At.localToWorldMatrix * piece.Local, home = at.inverse;
        Vector3 from = home.MultiplyPoint3x4(line.origin), along = home.MultiplyVector(line.direction);
        // The box of the mesh in its own axes. Lengths change with the piece's scale, so the point goes back to the world.
        bool hit = piece.Mesh.bounds.IntersectRay(new Ray(from, along), out far);
        if (hit) far = Vector3.Dot(at.MultiplyPoint3x4(from + along.normalized * far) - line.origin, line.direction);
        return hit;
    }

    // Hits until it is lost, 0 for never, and how that reads.
    private static (int Hits, string Text) Fate(UnitPart part, Module module)
    {
        WeaponInfo round = Round;
        ArmorProperties plate = module?.Armour ?? (part != null ? part.armorProperties : null);
        if (round == null || plate == null) return (0, "");
        float damage = HangarHit.Damage(round.pierceDamage, round.blastDamage, plate.pierceArmor, plate.pierceTolerance, plate.blastTolerance);
        float health = HangarHit.Health;
        Func<int, string> fate = MfdStrings.Hangar.FateWrecked;
        if (module?.Fate != null)
        {
            health = module.Health;
            fate = module.Fate;
        }
        else if (module?.Armour != null) fate = MfdStrings.Hangar.FateWrecked;
        else if (part != null && part.criticalPart) fate = MfdStrings.Hangar.FateDown;
        else if (part != null && part.attachInfo.Valid)
        {
            health -= part.structuralThreshold;
            fate = module != null ? MfdStrings.Hangar.FateLost : MfdStrings.Hangar.FateBreaks;
        }
        int hits = HangarHit.Rounds(damage, health);
        return (hits, HangarHit.Step(hits) == 4 ? MfdStrings.Hangar.FateNothing : fate(hits));
    }

    private string Place(UnitPart part)
    {
        string name = MfdStrings.Hangar.Place((int)HangarPlaces.Of(part.name));
        float side = Vector3.Dot(aircraft.transform.right, part.transform.position - aircraft.transform.position);
        return side > .4f ? MfdStrings.Hangar.PlaceRight(name) : side < -.4f ? MfdStrings.Hangar.PlaceLeft(name) : name;
    }

    // ---- shapes ----

    private static void MakeShapes()
    {
        if (engineShape != null) return;
        // From the nozzle forward: petals, turbine, combustion chamber, compressor, fan case and the fan's nose.
        engineShape = Turned("Hangar engine", 28, (0f, 0f), (.1f, .1f), (0f, .36f), (.14f, .43f), (.15f, .33f), (.32f, .33f), (.33f, .42f), (.37f, .42f), (.38f, .36f),
            (.42f, .41f), (.54f, .41f), (.58f, .3f), (.6f, .3f), (.76f, .38f), (.77f, .5f), (.97f, .5f), (1f, .47f), (.94f, .44f), (.93f, .16f), (1.02f, 0f));
        boxShape = Turned("Hangar box", 4, (-.5f, 0f), (-.5f, .6f), (.5f, .6f), (.5f, 0f));
        drumShape = Turned("Hangar drum", 24, (-.5f, 0f), (-.5f, .5f), (.15f, .5f), (.3f, .22f), (.8f, .22f), (.8f, 0f));
        dishShape = Turned("Hangar dish", 28, (-.45f, 0f), (-.45f, .16f), (-.12f, .16f), (-.1f, .5f), (0f, .5f), (0f, 0f));
        ballShape = Turned("Hangar ball", 20, (-.5f, 0f), (-.43f, .25f), (-.25f, .43f), (0f, .5f), (.25f, .43f), (.43f, .25f), (.5f, 0f));
        barrelShape = Turned("Hangar barrel", 14, (-1.05f, 0f), (-1.05f, .1f), (-.62f, .1f), (-.6f, .045f), (0f, .035f), (0f, 0f));
    }

    // Turns an outline, (along, radius) from back to front, round the forward axis. Four sides make a box with flat faces.
    private static Mesh Turned(string name, int sides, params (float Z, float R)[] outline)
    {
        var points = new List<Vector3>();
        var normals = new List<Vector3>();
        var order = new List<int>();
        bool flat = sides == 4;
        for (int i = 0; i + 1 < outline.Length; i++)
        {
            (float z0, float r0) = outline[i];
            (float z1, float r1) = outline[i + 1];
            Vector2 lean = new Vector2(z1 - z0, r0 - r1).normalized;      // outwards, along
            for (int side = 0; side < sides; side++)
            {
                float a = (side + .5f) * Mathf.PI * 2f / sides, b = (side + 1.5f) * Mathf.PI * 2f / sides, middle = (a + b) * .5f;
                int first = points.Count;
                foreach ((float angle, float z, float r) in new[] { (a, z0, r0), (b, z0, r0), (a, z1, r1), (b, z1, r1) })
                {
                    float face = flat ? middle : angle;
                    points.Add(new Vector3(Mathf.Cos(angle) * r, Mathf.Sin(angle) * r, z));
                    normals.Add(new Vector3(Mathf.Cos(face) * lean.x, Mathf.Sin(face) * lean.x, lean.y));
                }
                order.AddRange(new[] { first, first + 1, first + 2, first + 1, first + 3, first + 2 });
            }
        }
        var mesh = new Mesh { name = name, hideFlags = HideFlags.DontUnloadUnusedAsset };
        mesh.SetVertices(points);
        mesh.SetNormals(normals);
        mesh.SetTriangles(order, 0);
        mesh.RecalculateBounds();
        return mesh;
    }
}
