using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Presentation;

// The Boscalloon's shapes and materials: boscalloon.mesh and boscalloon.bundle (kit aircraft/boscalloon/tools: build.py, BoscalloonAuthor.cs).
internal static class BoscalloonVisuals
{
    private const string Shapes = "BoscaliSummer.Boscalloon.boscalloon.mesh", Bundle = "BoscaliSummer.Boscalloon.boscalloon.bundle";
    private const float ScreenOut = .0225f; // metres from the middle of build.py's instrument() to its glass

    internal static readonly Material[] Cloth = new Material[2], Suit = new Material[2]; // BDF, PALA
    internal static readonly Mesh[] Pilot = new Mesh[2];

    internal static PalagliderVisuals.Model Build(Transform parent)
    {
        AssetBundle bundle = AssetStore.Bundle(Bundle, 256 * 1024 * 1024);
        if (bundle == null) throw new FileNotFoundException(Bundle);
        Material Load(string name)
        {
            Material m = bundle.LoadAsset<Material>("Boscalloon_" + name);
            if (m == null) throw new FileNotFoundException("Boscalloon_" + name + " in " + Bundle);
            AssetStore.UseGameShader(m);
            return m;
        }
        Material basket = Load("Basket");
        for (int side = 0; side < 2; side++)
        {
            Cloth[side] = Load("Cloth_" + PalagliderDomain.Liveries[side]);
            Suit[side] = PalagliderVisuals.Like(basket, "Boscalloon_Suit_" + PalagliderDomain.Liveries[side]);
            PalagliderVisuals.ClearSuitTextures(Suit[side]);
            Pilot[side] = null;
        }
        PalagliderVisuals.Model model = PalagliderVisuals.Read(Shapes, "Boscalloon_", parent, (_, _) => basket);
        Vector3 glass = model.Nodes["vario"].localPosition, look = (glass - model.Points["eye"]).normalized;
        Transform screen = PalagliderVisuals.Child("Boscalloon_screen", model.Nodes["vario"], -look * ScreenOut);
        screen.localRotation = Quaternion.LookRotation(look, Vector3.up);
        model.Nodes.Add("screen", screen);
        model.Pilot = PalagliderVisuals.DressDeferred(parent, Suit[0]);
        if (model.Pilot != null) model.Pilot.name = "Boscalloon_pilot";

        Transform balloon = PalagliderVisuals.Child("Boscalloon_envelope", parent, Vector3.zero);
        balloon.gameObject.AddComponent<MeshFilter>();
        MeshRenderer show = balloon.gameObject.AddComponent<MeshRenderer>();
        show.sharedMaterial = Cloth[0];
        balloon.gameObject.AddComponent<BoscalloonEnvelope>();
        model.Nodes.Add("envelope", balloon);
        model.Parts.Add("envelope", show);
        return model;
    }

    internal static Sprite Picture(string name) => AssetStore.Sprite("BoscaliSummer.Boscalloon.boscalloon-" + name + ".png");

    // Loads pilot-models.bundle lazily on live spawn / livery switch so boot never pays its 89.6 MiB cost.
    internal static Mesh EnsurePilot(int side)
    {
        int idx = side == 1 ? 1 : 0;
        if (Pilot[idx] == null && Suit[idx] != null)
            Pilot[idx] = PalagliderVisuals.Clothe(Suit[idx], idx == 1);
        return Pilot[idx];
    }

    // Runs at MenuReturnCleanup order 10, strictly before PilotAssets.Release() at order 50.
    internal static void ClearPilotClothing()
    {
        for (int side = 0; side < 2; side++)
        {
            Pilot[side] = null;
            PalagliderVisuals.ClearSuitTextures(Suit[side]);
        }
    }

    // What Build made on top of the bundle belongs to PalagliderVisuals.Keep and goes with it.
    internal static void Release()
    {
        for (int side = 0; side < 2; side++) { Cloth[side] = Suit[side] = null; Pilot[side] = null; }
        AssetStore.ReleaseBundle(Bundle);
    }
}

// Sews the envelope: a mesh of its own for every balloon, laid out again while it fills or packs. Its shader (BoscalloonCloth.shader)
// cuts the holes, opens the vent and lets sun and flame through.
[DefaultExecutionOrder(100)]
internal sealed class BoscalloonEnvelope : MonoBehaviour
{
    private const int Rows = BoscalloonDomain.Rows, Gores = BoscalloonDomain.Gores, Across = 6, Columns = Gores * (Across + 1);
    private static readonly int SlackId = Shader.PropertyToID("_Slack"), WindId = Shader.PropertyToID("_Wind"), VentId = Shader.PropertyToID("_Vent"),
        FlameId = Shader.PropertyToID("_Flame"), HoleCountId = Shader.PropertyToID("_HoleCount"), HolesId = Shader.PropertyToID("_Holes");
    private static readonly Vector3[] rows = new Vector3[Rows], places = new Vector3[Rows * Columns], normals = new Vector3[Rows * Columns]; // scratch, main thread only

    public BoscalloonFlight Flight;
    private MeshRenderer show;
    private Mesh mesh;
    private MaterialPropertyBlock block;
    private float sewn = -1f, flame;

    internal float Flame => flame;

    private void Awake()
    {
        if (Flight == null) return; // the template itself, before it is put together
        show = GetComponent<MeshRenderer>();
        block = new MaterialPropertyBlock();
        mesh = new Mesh { name = "Boscalloon_envelope" };
        mesh.MarkDynamic();
        Sew(0f);
        var cloth = new Vector4[places.Length];
        var girth = new Vector2[places.Length];
        var triangles = new int[(Rows - 1) * Gores * Across * 6];
        int t = 0;
        for (int row = 0; row < Rows; row++)
            for (int c = 0; c < Columns; c++)
            {
                int i = row * Columns + c, gore = c / (Across + 1), k = c % (Across + 1);
                float place = row / (Rows - 1f);
                cloth[i] = new Vector4((gore + k / (float)Across) / Gores, place, k / (float)Across, place * BoscalloonDomain.Cloth);
                girth[i] = new Vector2(2f * Mathf.PI * BoscalloonDomain.Radius[row], 0f);
                if (row == Rows - 1 || k == Across) continue;
                triangles[t++] = i; triangles[t++] = i + Columns; triangles[t++] = i + 1;
                triangles[t++] = i + 1; triangles[t++] = i + Columns; triangles[t++] = i + Columns + 1;
            }
        mesh.SetUVs(0, cloth);
        mesh.SetUVs(1, girth);
        mesh.SetTriangles(triangles, 0, false);
        mesh.bounds = new Bounds(new Vector3(0f, 11f, 0f), new Vector3(18.5f, 21f, 18.5f));
        GetComponent<MeshFilter>().sharedMesh = mesh;
    }

    private void OnDestroy() => Destroy(mesh);

    private void Sew(float fill)
    {
        sewn = fill;
        BoscalloonDomain.Sew(fill, rows);
        float swell = .045f + (1f - fill) * (.07f + .45f * fill); // deepest half way: packed it lies in small gathers
        for (int row = 0; row < Rows; row++)
        {
            Vector3 at = rows[row], low = rows[Mathf.Max(row - 1, 0)], high = rows[Mathf.Min(row + 1, Rows - 1)];
            float dy = high.y - low.y, dr = high.x - low.x, one = 1f / Mathf.Max(Mathf.Sqrt(dy * dy + dr * dr), 1e-4f);
            dy *= one;
            dr *= one;
            for (int c = 0; c < Columns; c++)
            {
                float k = c % (Across + 1) / (float)Across, turn = Mathf.PI - 2f * Mathf.PI * (c / (Across + 1) + k) / Gores, s = Mathf.Sin(turn), z = Mathf.Cos(turn);
                float r = at.x * (1f + swell * Mathf.Sin(Mathf.PI * k)), tip = swell * Gores * .5f * Mathf.Cos(Mathf.PI * k) * dy;
                int i = row * Columns + c;
                float heap = (1f - fill) * (1f - fill) * Mathf.Min(row * .2f, 1f) * (.05f * Mathf.Sin(3f * turn + .7f) + .035f * Mathf.Sin(7f * turn)); // nobody folds it evenly
                places[i] = new Vector3(s * r, at.y + heap, z * r + at.z);
                normals[i] = new Vector3(s * dy + z * tip, -dr, z * dy - s * tip).normalized;
            }
        }
        mesh.SetVertices(places);
        mesh.SetNormals(normals);
    }

    private void LateUpdate()
    {
        float fill = Flight.Fill, dt = Time.deltaTime;
        flame = Mathf.MoveTowards(flame, Flight.Fire ? 1f : 0f, dt / .15f);
        if (!show.isVisible) return;
        if (Mathf.Abs(fill - sewn) > .002f || fill != sewn && (fill == 0f || fill == 1f)) Sew(fill);
        block.SetFloat(SlackId, (1f - fill) * .9f + .1f * Mathf.Clamp01(1f - Flight.Heat / 45f));
        block.SetFloat(WindId, Mathf.Clamp01((GetComponentInParent<Rigidbody>().linearVelocity - Flight.Wind).magnitude / 7f + (1f - fill) * .3f));
        block.SetFloat(VentId, fill > .6f ? Flight.Vent : 0f);
        block.SetFloat(FlameId, flame * Mathf.Lerp(1.1f, .55f, AircraftCockpitUiKit.Daylight()));
        BoscalloonHoles holes = Flight.Holes;
        block.SetFloat(HoleCountId, fill > .25f ? holes.Count : 0f);
        block.SetVectorArray(HolesId, holes.All);
        show.SetPropertyBlock(block);
    }
}

// What moves in the basket: the pilot, the burner's flame, the fan and the cables up to the envelope.
internal sealed class BoscalloonRig : MonoBehaviour, ICockpitGlassFeed
{
    private const float CloseUp = 120f, FullRpm = 1500f, HandTime = .45f;
    private static readonly Vector3 Palm = new Vector3(0f, -1f, 0f);

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private BoscalloonFlight flight;
    [SerializeField] private BoscalloonEnvelope envelope;
    [SerializeField] private Transform fan, cables;
    [SerializeField] private SkinnedMeshRenderer body;
    [SerializeField] private ParticleSystem[] flames;
    [SerializeField] private Light glow;
    [SerializeField] private Vector3 feet, valve, rim;
    [SerializeField] private float cablesAt;

    private PilotSkeleton skeleton;
    private Vector3 pelvis;
    private readonly float[] grip = { -1f, -1f };
    private float reach, look, burning;
    private int sleeves = -1;
    private bool inside, gone, lit;

    internal static void Install(GameObject prefab, PalagliderVisuals.Model model)
    {
        BoscalloonRig rig = prefab.AddComponent<BoscalloonRig>();
        rig.aircraft = prefab.GetComponent<Aircraft>();
        rig.flight = prefab.GetComponent<BoscalloonFlight>();
        rig.envelope = model.Nodes["envelope"].GetComponent<BoscalloonEnvelope>();
        rig.envelope.Flight = rig.flight;
        rig.fan = model.Nodes["fan"];
        rig.cables = model.Nodes["cables"];
        rig.cablesAt = rig.cables.localPosition.y;
        rig.body = model.Pilot;
        rig.feet = model.Points["feet"];
        rig.valve = model.Points["valve"];
        rig.rim = model.Points["rim"];
        Vector3 can = model.Points["burner"];
        rig.flames = new[] { Flame(prefab.transform, can), Flame(prefab.transform, new Vector3(-can.x, can.y, can.z)) };
        rig.glow = PalagliderVisuals.Child("Boscalloon_glow", prefab.transform, new Vector3(0f, can.y + .9f, 0f)).gameObject.AddComponent<Light>();
        rig.glow.type = LightType.Point;
        rig.glow.color = new Color(1f, .62f, .28f);
        rig.glow.range = 18f;
        rig.glow.intensity = 0f;
        rig.glow.enabled = false;

        var near = new List<Renderer> { model.Parts["basket"], model.Parts["fan"], model.Parts["vario"], model.Parts["cables"] };
        var far = new List<Renderer> { model.Parts["basket_far"], model.Parts["fan"], model.Parts["cables"] };
        if (model.Pilot != null) { near.Add(model.Pilot); far.Add(model.Pilot); }
        LODGroup group = PalagliderVisuals.Child("Boscalloon_levels", prefab.transform, Vector3.zero).gameObject.AddComponent<LODGroup>();
        group.SetLODs(new[] { new LOD(.045f, near.ToArray()), new LOD(.003f, far.ToArray()) });
        group.size = 3.2f;
    }

    // Two metres of propane burning out of a can: blue where it leaves, then yellow, gone before it reaches the cloth.
    private static ParticleSystem Flame(Transform parent, Vector3 at)
    {
        Transform node = PalagliderVisuals.Child("Boscalloon_flame", parent, at);
        node.localRotation = Quaternion.LookRotation(Vector3.up, Vector3.forward);
        var system = node.gameObject.AddComponent<ParticleSystem>();
        system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = system.main;
        main.playOnAwake = false;
        main.loop = true;
        main.duration = 1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(.20f, .34f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(6.5f, 9.5f);
        main.startSize = new ParticleSystem.MinMaxCurve(.34f, .50f);
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.maxParticles = 110;
        ParticleSystem.EmissionModule emission = system.emission;
        emission.enabled = false;
        emission.rateOverTime = 260f;
        ParticleSystem.ShapeModule shape = system.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 3.5f;
        shape.radius = .07f;
        ParticleSystem.ColorOverLifetimeModule colour = system.colorOverLifetime;
        colour.enabled = true;
        var paint = new Gradient();
        paint.SetKeys(new[] { new GradientColorKey(new Color(.25f, .45f, 1f), 0f), new GradientColorKey(new Color(1f, .62f, .22f), .28f), new GradientColorKey(new Color(1f, .34f, .08f), 1f) },
            new[] { new GradientAlphaKey(.55f, 0f), new GradientAlphaKey(.6f, .3f), new GradientAlphaKey(0f, 1f) });
        colour.color = paint;
        ParticleSystem.SizeOverLifetimeModule size = system.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, .55f), new Keyframe(.45f, 1.25f), new Keyframe(1f, .5f)));
        ParticleSystemRenderer show = node.GetComponent<ParticleSystemRenderer>();
        show.sharedMaterial = GlowFx.Glow;
        show.renderMode = ParticleSystemRenderMode.Stretch; // tongues, not dots
        show.lengthScale = 2.6f;
        show.velocityScale = 0f;
        show.shadowCastingMode = ShadowCastingMode.Off;
        return system;
    }

    private void Awake()
    {
        if (body != null && body.sharedMesh == null)
        {
            int side = TryGetComponent(out BoscalloonLiverySwapper livery) ? livery.Current : 0;
            Mesh mesh = BoscalloonVisuals.EnsurePilot(side);
            if (mesh != null)
            {
                body.sharedMesh = mesh;
                body.sharedMaterial = BoscalloonVisuals.Suit[side == 1 ? 1 : 0];
            }
        }
        Wear();
    }

    // The bones follow the mesh the pilot wears: BoscalloonLiverySwapper calls this after it has changed it.
    internal void Wear()
    {
        if (body == null || body.sharedMesh == null) return;
        skeleton = new PilotSkeleton(body);
        sleeves = body.sharedMesh.GetBlendShapeIndex("Lift_L");
        grip[0] = grip[1] = -1f;
        pelvis = feet - new Vector3(0f, body.sharedMesh.bounds.min.z * PilotSkeleton.Scale, 0f); // the mesh stands up along its z
        for (int i = 0; i < skeleton.Rest.Length; i++) skeleton.Bone(i, Quaternion.identity, pelvis + skeleton.Rest[i]);
        inside = false;
    }

    // The flight computer's own values (BoscalloonGlass).
    void ICockpitGlassFeed.Feed(GlassData d)
    {
        BoscalloonBalloonPage page = d.Page<BoscalloonBalloonPage>();
        if (page == null) return;
        page.Inside = BoscalloonDomain.Ambient(aircraft.GetAirDensity()) + flight.Heat - 273f;
        page.Burning = flight.Fire;
        page.Torn = flight.Holes.Area;
        page.Fill = flight.Fill;
    }

    private void LateUpdate()
    {
        float dt = Time.deltaTime;
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (dt <= 0f || cam == null) return;
        float away = Vector3.Distance(cam.transform.position, transform.position);
        Burn(away);
        if (away > 1500f) return;
        fan.Rotate(0f, 0f, -flight.Fan * FullRpm * 6f * dt, Space.Self);
        cables.localScale = new Vector3(1f, BoscalloonDomain.Mouth(flight.Fill) - cablesAt, 1f);
        if (skeleton == null) return;
        if (!gone && aircraft.pilots[0].ejected && !aircraft.pilots[0].gameObject.activeSelf) // the game hides its own pilot as the jumper appears
        {
            gone = true;
            body.gameObject.SetActive(false);
        }
        bool within = cam.followingUnit == aircraft && cam.currentState == cam.cockpitState;
        if (within != inside)
        {
            inside = within;
            body.bones[PilotSkeleton.Head].localScale = within ? Vector3.zero : Vector3.one * PilotSkeleton.Scale; // the eyes are in there
        }
        if (!gone && away < CloseUp) Stand(dt);
    }

    private void Burn(float away)
    {
        bool on = flight.Fire && away < 3000f;
        if (on != lit)
        {
            lit = on;
            foreach (ParticleSystem f in flames)
            {
                ParticleSystem.EmissionModule emission = f.emission;
                emission.enabled = on;
                if (on) f.Play();
            }
        }
        float strength = envelope.Flame;
        glow.enabled = strength > .02f && away < 1200f;
        if (glow.enabled) glow.intensity = strength * (9f + 2.5f * Mathf.PerlinNoise(Time.time * 13f, .5f));
    }

    // The left hand holds the rim. The right one rests on it too, and goes up to the valve while the burner is on.
    private void Stand(float dt)
    {
        burning = flight.Fire ? .7f : Mathf.Max(burning - dt, 0f); // it stays up there between two short burns
        reach = Mathf.MoveTowards(reach, burning > 0f ? 1f : 0f, dt / HandTime);
        look = Mathf.MoveTowards(look, flight.Fire ? 1f : 0f, dt / .6f);
        skeleton.Bone(PilotSkeleton.Head, Quaternion.Euler(-28f * Mathf.SmoothStep(0f, 1f, look), 0f, 0f), pelvis + skeleton.Rest[PilotSkeleton.Head]);
        float up = Mathf.SmoothStep(0f, 1f, reach);
        var side = new Vector3(.70f, rim.y, .22f);
        Hold(0, rim, Vector3.forward, Palm, new Vector3(-.8f, -1f, -.5f));
        Hold(1, Vector3.Lerp(side, valve, up) + new Vector3(.10f, 0f, .05f) * (4f * up * (1f - up)), Vector3.Slerp(new Vector3(.9f, 0f, .43f), Vector3.up, up),
            Vector3.Slerp(Palm, Vector3.forward, up), new Vector3(1f, -.7f, -.6f));
    }

    // fist: the middle of what the hand holds. fingers, palm: which way they point and which way it faces.
    private void Hold(int k, Vector3 fist, Vector3 fingers, Vector3 palm, Vector3 pole)
    {
        int arm = PilotSkeleton.UpperArm + 3 * k;
        fingers.Normalize();
        palm = Vector3.ProjectOnPlane(palm, fingers).normalized;
        Vector3 shoulder = pelvis + skeleton.Rest[arm], thumb = Vector3.Cross(palm, fingers) * (k == 1 ? 1f : -1f);
        Vector3 wrist = fist - fingers * PalagliderMotion.PalmAlong - palm * PalagliderMotion.PalmOut;
        skeleton.Limb(arm, Quaternion.identity, shoulder, wrist, pole, Quaternion.LookRotation(thumb, fingers), true);
        Shape(k, k == 1 && reach > .1f && reach < .8f ? 35f : 92f);
        if (sleeves >= 0) body.SetBlendShapeWeight(sleeves + k, 100f * PalagliderMotion.Raised(shoulder, skeleton.At(arm + 1)));
    }

    private void Shape(int k, float closed)
    {
        if (body.sharedMesh.blendShapeCount < 2 || Mathf.Abs(closed - grip[k]) < .5f) return;
        body.SetBlendShapeWeight(k, grip[k] = closed);
    }
}

// Envelope and pilot in the colours of the livery the player picked, or else of the pilot's side.
internal sealed class BoscalloonLiverySwapper : AirframeLiverySwapper<int>
{
    [SerializeField] private Renderer envelope;
    [SerializeField] private SkinnedMeshRenderer pilot;

    internal static void Install(GameObject prefab, PalagliderVisuals.Model model)
    {
        BoscalloonLiverySwapper swapper = prefab.AddComponent<BoscalloonLiverySwapper>();
        swapper.envelope = model.Parts["envelope"];
        swapper.pilot = model.Pilot;
    }

    protected override int ResolveKind(string factionName, string liveryName) => PalagliderDomain.LiveryIndex(factionName, liveryName);

    protected override Texture2D ResolveTexture(int kind) => null; // more than one sheet changes

    protected override void OnFallbackPaint(int kind)
    {
        int side = kind == 1 ? 1 : 0;
        if (BoscalloonVisuals.Cloth[side] == null) return;
        envelope.sharedMaterial = BoscalloonVisuals.Cloth[side];
        Mesh mesh = BoscalloonVisuals.EnsurePilot(side);
        if (pilot == null || mesh == null) return;
        pilot.sharedMesh = mesh;
        pilot.sharedMaterial = BoscalloonVisuals.Suit[side];
        if (TryGetComponent(out BoscalloonRig rig)) rig.Wear();
    }
}
