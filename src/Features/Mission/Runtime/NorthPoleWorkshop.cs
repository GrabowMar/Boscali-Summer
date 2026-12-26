using System.Collections.Generic;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Mission.Runtime;

// Santa's workshop, built in code at entry (only its elves and reindeer are shipped models): a long timber hall run like a sweatshop - elves at benches
// along the walls, presents riding two conveyors through stamping presses, rules on the walls, Santa's portrait over the gate
// to the mech bay - and the warm-windowed barn outside under the aurora. Static pieces merge into one mesh per material and
// 24 m slice of the hall (each slice meets only the lamps near it); colliders are plain boxes; belts, presses, lamps, the
// shutter and the elves who turn to watch the pilot move in Frame. The grounds outside are in NorthPoleWorkshop.Yard.cs.
internal static partial class NorthPoleWorkshop
{
    // Local metres: the hall runs along z with the bay door at +z, facing the arena.
    internal const float HalfWidth = 18f, Back = -100f, Front = 20f, Height = 16f, FloorTop = .3f;
    internal const float Gate = -8f, DoorHalfWidth = 7f, DoorHeight = 10f;
    private const float Ridge = 7f, Slice = 24f, BeltX = 5f, BeltStart = -94f, BeltEnd = -14f, BeltTop = 1.1f, BeltSpeed = 1.3f;
    private const float PressUp = 4.2f, PressDown = 2.05f, PressCycle = 2.8f, ShutterSeconds = 4.5f, StareReach = 11f;
    private const string CueHum = "xmas-workshop-hum", CuePress = "xmas-press", CueMusicBox = "xmas-musicbox", CueShutter = "xmas-shutter";
    private static readonly int CutoffId = Shader.PropertyToID("_Cutoff");

    private sealed class Press
    {
        internal Transform Head, Ram;
        internal MeshRenderer Warn;
        internal AudioSource Voice;
        internal float Phase;
        internal bool Struck;
    }

    private sealed class Watcher
    {
        internal Transform Body;
        internal ArtPlayer Player;
        internal float Yaw, Look, Phase, Clock, Rate;
    }

    private static ArtClip benchWork;

    private static readonly List<Transform> parcels = new List<Transform>();
    private static readonly List<Press> presses = new List<Press>();
    private static readonly List<Watcher> watchers = new List<Watcher>();
    private static readonly List<(Light Light, float Bright, float Seed)> flickers = new List<(Light, float, float)>();
    private static readonly List<Object> owned = new List<Object>();

    private static Transform root, shutter;
    private static Material belt, warnOn, warnOff;
    private static bool beltHasBaseMap;
    private static TextMeshPro quota, neon;
    private static AudioSource shutterVoice;
    private static Light beacon;
    private static PhysicsMaterial woodFloor, grateFloor;
    private static float openedAt = -1f, beltOffset, nextQuota, neonOffUntil, nextNeon;
    private static float made;

    internal static bool InHall(Vector3 local) =>
        local.x > -HalfWidth && local.x < HalfWidth && local.z > Back && local.z < Front;

    internal static void Build(Transform parent)
    {
        Clear();
        root = parent;
        var batch = new Batch();
        Mats.Make();
        woodFloor = Own(new PhysicsMaterial("wood-floor"));
        grateFloor = Own(new PhysicsMaterial("metal-grate"));
        BuildShell(batch);
        BuildGate(batch);
        BuildBenches(batch);
        BuildLines(batch);
        BuildLamps(batch);
        BuildBay(batch);
        BuildYard(batch);
        batch.Build(root);
        made = 812345f;
    }

    // Snow stops at the roof: flakes that reach the hall are killed (the snow system's trigger module).
    internal static void ShieldSnow(ParticleSystem snow)
    {
        if (snow == null || root == null) return;
        var go = new GameObject("Workshop Snow Shield") { layer = 2 }; // Ignore Raycast: no gun or sensor ray meets it
        go.transform.SetParent(root, false);
        go.transform.localPosition = new Vector3(0f, (Height + Ridge) * .5f, (Back + Front) * .5f);
        BoxCollider box = go.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.size = new Vector3(HalfWidth * 2f + 1.5f, Height + Ridge + 2f, Front - Back + 1.5f);
        ParticleSystem.TriggerModule trigger = snow.trigger;
        trigger.enabled = true;
        trigger.AddCollider(box);
        trigger.inside = ParticleSystemOverlapAction.Kill;
        trigger.enter = ParticleSystemOverlapAction.Kill;
        trigger.outside = ParticleSystemOverlapAction.Ignore;
    }

    // The bay shutter rolls up under an alarm when the rounds start.
    internal static void OpenBay()
    {
        if (root == null || openedAt >= 0f) return;
        openedAt = Time.time;
        if (shutterVoice != null && shutterVoice.clip != null) shutterVoice.Play();
        if (beacon != null) beacon.enabled = true;
    }

    // The elves at the benches leave them when the rounds start.
    internal static void WakeBenches()
    {
        foreach (Watcher w in watchers) if (w.Body != null) Object.Destroy(w.Body.gameObject);
        watchers.Clear();
    }

    internal static void Frame(float now, float dt)
    {
        if (root == null) return;
        MoveBelts(dt);
        foreach (Press p in presses) Stamp(p, now);
        foreach ((Light light, float bright, float seed) in flickers)
        {
            if (light == null) continue;
            float n = Mathf.PerlinNoise(seed, now * 6f);
            light.intensity = bright * (n < .3f ? .12f : .75f + .4f * n);
        }
        Stare(now, dt);
        RollShutter(now);
        YardFrame(now, dt);
        if (quota != null && now >= nextQuota)
        {
            nextQuota = now + .25f;
            made += 6f + Random.value * 9f;
            quota.SetText("DAILY QUOTA   1 000 000\nWRAPPED   {0:0}", made);
        }
        if (neon != null && now >= nextNeon)
        {
            // The sign stutters now and then, like a tube on its way out.
            bool off = now < neonOffUntil;
            if (!off && Random.value < .04f) neonOffUntil = now + .06f + Random.value * .25f;
            neon.alpha = now < neonOffUntil ? .12f : 1f;
            nextNeon = now + .05f;
        }
    }

    internal static void Clear()
    {
        foreach (Object o in owned) if (o != null) Object.Destroy(o);
        owned.Clear();
        parcels.Clear();
        presses.Clear();
        watchers.Clear();
        flickers.Clear();
        ClearYard();
        root = shutter = null;
        belt = warnOn = warnOff = null;
        beltHasBaseMap = false;
        healthPickup = ammoPickup = null; // children of the pocket, gone with it
        quota = neon = null;
        shutterVoice = null;
        beacon = null;
        woodFloor = grateFloor = null;
        openedAt = -1f;
        beltOffset = nextQuota = neonOffUntil = nextNeon = 0f;
    }

    private static T Own<T>(T thing) where T : Object
    {
        owned.Add(thing);
        return thing;
    }

    // ---------------------------------------------------------------- the hall

    private static void BuildShell(Batch b)
    {
        float mid = (Back + Front) * .5f, length = Front - Back;
        b.Long(new Vector3(0f, FloorTop * .5f, (Back + Gate) * .5f), new Vector3(HalfWidth * 2f, FloorTop, Gate - Back), Mats.Wood);
        b.Long(new Vector3(0f, FloorTop * .5f, (Gate + Front) * .5f), new Vector3(HalfWidth * 2f, FloorTop, Front - Gate), Mats.Grate);
        Solid(new Vector3(0f, FloorTop * .5f, (Back + Gate) * .5f), new Vector3(HalfWidth * 2f, FloorTop, Gate - Back), woodFloor);
        Solid(new Vector3(0f, FloorTop * .5f, (Gate + Front) * .5f), new Vector3(HalfWidth * 2f, FloorTop, Front - Gate), grateFloor);

        for (int s = -1; s <= 1; s += 2)
        {
            b.Long(new Vector3(s * HalfWidth, Height * .5f, mid), new Vector3(.8f, Height, length), Mats.Barn);
            Solid(new Vector3(s * HalfWidth, Height * .5f, mid), new Vector3(.8f, Height, length));
            b.Long(new Vector3(s * (HalfWidth - .45f), 1.1f, mid), new Vector3(.12f, 2.2f, length - 1f), Mats.Timber); // wainscot
            b.Long(new Vector3(s * (HalfWidth + .9f), .25f, mid), new Vector3(2.4f, 1f, length + 2f), Mats.Snow, new Vector3(0f, 0f, -s * 18f)); // drift
        }
        b.Box(new Vector3(0f, Height * .5f, Back), new Vector3(HalfWidth * 2f + .8f, Height, .8f), Mats.Barn);
        Solid(new Vector3(0f, Height * .5f, Back), new Vector3(HalfWidth * 2f + .8f, Height, .8f));
        float side = HalfWidth - DoorHalfWidth;
        for (int s = -1; s <= 1; s += 2)
        {
            Vector3 at = new Vector3(s * (DoorHalfWidth + side * .5f), Height * .5f, Front);
            b.Box(at, new Vector3(side, Height, .8f), Mats.Barn);
            Solid(at, new Vector3(side, Height, .8f));
        }
        b.Box(new Vector3(0f, (Height + DoorHeight) * .5f, Front), new Vector3(DoorHalfWidth * 2f, Height - DoorHeight, .8f), Mats.Barn);
        Solid(new Vector3(0f, (Height + DoorHeight) * .5f, Front), new Vector3(DoorHalfWidth * 2f, Height - DoorHeight, .8f));
        b.Box(new Vector3(0f, DoorHeight + .2f, Front + .45f), new Vector3(DoorHalfWidth * 2f + 1f, .35f, .25f), Mats.Trim);

        b.Long(new Vector3(0f, Height, mid), new Vector3(HalfWidth * 2f + .8f, .4f, length + .8f), Mats.Timber);
        Solid(new Vector3(0f, Height, mid), new Vector3(HalfWidth * 2f + .8f, .4f, length + .8f));
        float slope = Mathf.Atan2(Ridge, HalfWidth) * Mathf.Rad2Deg, run = Mathf.Sqrt(HalfWidth * HalfWidth + Ridge * Ridge);
        for (int s = -1; s <= 1; s += 2)
        {
            b.Long(new Vector3(s * HalfWidth * .5f, Height + Ridge * .5f + .35f, mid), new Vector3(run + 2.2f, .6f, length + 2.4f), Mats.Roof, new Vector3(0f, 0f, -s * slope));
            b.Long(new Vector3(s * HalfWidth * .5f, Height + Ridge * .5f + .78f, mid), new Vector3(run + 2f, .3f, length + 2.4f), Mats.Snow, new Vector3(0f, 0f, -s * slope));
            // Icicles along the eave.
            for (float z = Back - .8f; z <= Front + .8f; z += 1.4f)
            {
                float h = .5f + Mathf.PerlinNoise(z * .7f, s * 3f) * 1.1f;
                b.Add(Shapes.Spike, new Vector3(s * (HalfWidth + 1.05f), Height - .05f - h * .5f, z), new Vector3(.2f, h, .2f), Mats.Ice, new Vector3(180f, 0f, 0f));
            }
        }
        b.Box(new Vector3(0f, Height + Ridge + .55f, mid), new Vector3(.9f, .5f, length + 2.4f), Mats.Snow);
        b.Add(Shapes.Gable, new Vector3(0f, Height + .2f, Front), new Vector3(HalfWidth * 2f + .8f, Ridge, .8f), Mats.Barn);
        b.Add(Shapes.Gable, new Vector3(0f, Height + .2f, Back), new Vector3(HalfWidth * 2f + .8f, Ridge, .8f), Mats.Barn);
        // Solid as well, or the view behind a mech at the door ends up inside it.
        var roof = new GameObject("Workshop Solid", typeof(MeshCollider)) { layer = PhysicsLayers.Statics };
        roof.transform.SetParent(root, false);
        roof.transform.localPosition = new Vector3(0f, Height, mid);
        roof.transform.localScale = new Vector3(HalfWidth * 2f + 2f, Ridge + 1f, length + 2.4f);
        MeshCollider roofSolid = roof.GetComponent<MeshCollider>();
        roofSolid.convex = true;
        roofSolid.sharedMesh = Own(new Mesh { name = "Workshop Roof", vertices = Shapes.Gable.V, triangles = Shapes.Gable.T });

        // Posts and trusses: the rhythm down the hall.
        for (float z = Back + 4f; z < Front - 2f; z += 8f)
        {
            for (int s = -1; s <= 1; s += 2)
            {
                b.Box(new Vector3(s * (HalfWidth - .75f), Height * .5f, z), new Vector3(.6f, Height, .6f), Mats.Timber);
                b.Box(new Vector3(s * (HalfWidth - 2.1f), Height - 3.7f, z), new Vector3(.3f, 3f, .3f), Mats.Timber, new Vector3(0f, 0f, s * 45f));
            }
            b.Box(new Vector3(0f, Height - 2.6f, z), new Vector3(HalfWidth * 2f - 1f, .45f, .5f), Mats.Timber);
            b.Box(new Vector3(0f, Height - 1.2f, z), new Vector3(.4f, 2.4f, .4f), Mats.Timber);
        }

        // Windows: warm from outside, night-blue from within.
        for (float z = Back + 8f; z < Front - 4f; z += 9f)
        {
            if (Mathf.Abs(z - Gate) < 2f) continue;
            for (int s = -1; s <= 1; s += 2)
            {
                b.Box(new Vector3(s * (HalfWidth + .42f), 6.5f, z), new Vector3(.04f, 2.6f, 1.8f), Mats.WindowWarm);
                b.Box(new Vector3(s * (HalfWidth - .42f), 6.5f, z), new Vector3(.04f, 2.6f, 1.8f), Mats.WindowNight);
                for (int o = -1; o <= 1; o += 2)
                {
                    float x = s * (HalfWidth + o * .44f);
                    b.Box(new Vector3(x, 6.5f, z), new Vector3(.07f, 2.6f, .1f), Mats.Trim);
                    b.Box(new Vector3(x, 6.5f, z), new Vector3(.07f, .1f, 1.8f), Mats.Trim);
                    b.Box(new Vector3(x + o * .06f, 5.15f, z), new Vector3(.16f, .14f, 2.2f), Mats.Trim);
                    b.Box(new Vector3(x + o * .04f, 7.85f, z), new Vector3(.1f, .12f, 2.1f), Mats.Trim);
                }
            }
        }

        // Back corners: the presents mountain and the coal heap.
        var rng = new System.Random(1225);
        int[] layer = { 16, 12, 8, 5, 2 };
        for (int k = 0; k < layer.Length; k++)
        {
            for (int i = 0; i < layer[k]; i++)
            {
                float a = (float)rng.NextDouble() * Mathf.PI * 2f, r = (float)rng.NextDouble() * (4.6f - k * .9f);
                float size = .55f + (float)rng.NextDouble() * .65f;
                Vector3 at = new Vector3(-12.6f + Mathf.Cos(a) * r, FloorTop + k * .72f + size * .5f, -93.5f + Mathf.Sin(a) * r);
                Present(b, at, size, (float)rng.NextDouble() * 90f, rng.Next(Mats.Gifts.Length));
            }
        }
        Solid(new Vector3(-12.6f, 1.8f, -93.5f), new Vector3(9f, 3.6f, 9f));
        for (int i = 0; i < 70; i++)
        {
            float a = (float)rng.NextDouble() * Mathf.PI * 2f, r = Mathf.Sqrt((float)rng.NextDouble()) * 4.2f;
            float size = .35f + (float)rng.NextDouble() * .5f;
            Vector3 at = new Vector3(12.8f + Mathf.Cos(a) * r, FloorTop + (4.2f - r) * .55f, -93.5f + Mathf.Sin(a) * r);
            b.Add(Shapes.Ball, at, new Vector3(size, size * .7f, size * .9f), Mats.Coal, new Vector3(0f, a * 57f, 0f));
        }
        Solid(new Vector3(12.8f, 1.1f, -93.5f), new Vector3(8f, 2.2f, 8f));
        b.Box(new Vector3(12.8f, 1.6f, -88.6f), new Vector3(.18f, 3.2f, .18f), Mats.Timber);
        b.Box(new Vector3(12.8f, 3f, -88.55f), new Vector3(3.2f, .9f, .1f), Mats.Timber);
        Sign("NAUGHTY", new Vector3(12.8f, 3f, -88.48f), 180f, .62f, new Color(.92f, .9f, .82f), 3.2f);

        // Rules for the workers, between the benches.
        string[] rules =
        {
            "NO TALKING.\nNO STOPPING.", "SMILE.\nHE IS WATCHING.", "QUOTA\nBEFORE\nCOCOA.", "IDLE HANDS\nGO ON THE\nNAUGHTY LIST.",
            "THE NICE LIST\nIS SHORT.", "REPORT\nSAD ELVES.", "WRAP\nFASTER.", "HE KNOWS\nWHEN YOU\nARE SLOW."
        };
        for (int i = 0; i < rules.Length; i++)
        {
            int s = (i & 1) == 0 ? -1 : 1;
            float z = Back + 14f + (i / 2) * 16f + (s > 0 ? 8f : 0f);
            float x = s * (HalfWidth - .6f);
            b.Box(new Vector3(x, 2.65f, z), new Vector3(.04f, 2.2f, 1.6f), Mats.Paper);
            b.Box(new Vector3(x - s * .01f, 3.62f, z), new Vector3(.04f, .26f, 1.6f), Mats.Cloth);
            Sign(rules[i], new Vector3(x - s * .04f, 2.55f, z), s < 0 ? -90f : 90f, .26f, new Color(.42f, .04f, .04f), 1.45f);
        }
    }

    // The partition between the workshop and the mech bay, with Santa watching over its gate.
    private static void BuildGate(Batch b)
    {
        float side = HalfWidth - DoorHalfWidth;
        for (int s = -1; s <= 1; s += 2)
        {
            Vector3 at = new Vector3(s * (DoorHalfWidth + side * .5f), Height * .5f, Gate);
            b.Box(at, new Vector3(side, Height, .6f), Mats.Timber);
            Solid(at, new Vector3(side, Height, .6f));
        }
        Vector3 lintel = new Vector3(0f, (Height + DoorHeight) * .5f, Gate);
        b.Box(lintel, new Vector3(DoorHalfWidth * 2f, Height - DoorHeight, .6f), Mats.Timber);
        Solid(lintel, new Vector3(DoorHalfWidth * 2f, Height - DoorHeight, .6f));

        // The portrait: a cut-out Santa over a dark red ground in a gold frame, lit from below like any picture in a house.
        const float w = 4.3f, h = 5.6f, y = 13f;
        float face = Gate - .31f;
        b.Box(new Vector3(0f, y, face - .02f), new Vector3(w + .3f, h + .3f, .04f), Mats.Backdrop);
        for (int s = -1; s <= 1; s += 2)
        {
            b.Box(new Vector3(0f, y + s * (h * .5f + .3f), face - .08f), new Vector3(w + 1f, .32f, .16f), Mats.Gold);
            b.Box(new Vector3(s * (w * .5f + .32f), y, face - .08f), new Vector3(.32f, h + .9f, .16f), Mats.Gold);
        }
        GameObject portrait = GameObject.CreatePrimitive(PrimitiveType.Quad);
        Object.Destroy(portrait.GetComponent<Collider>());
        portrait.name = "Santa Portrait";
        portrait.transform.SetParent(root, false);
        portrait.transform.localPosition = new Vector3(0f, y, face - .06f);
        portrait.transform.localScale = new Vector3(w, h, 1f);
        MeshRenderer art = portrait.GetComponent<MeshRenderer>();
        art.sharedMaterial = Portrait();
        art.shadowCastingMode = ShadowCastingMode.Off;
        Spot(new Vector3(0f, 3.2f, Gate - 9f), new Vector3(0f, y, Gate), 30f, 38f, 140f, new Color(1f, .82f, .6f));

        b.Box(new Vector3(0f, DoorHeight - .62f, Gate - .36f), new Vector3(11f, 1.15f, .05f), Mats.Cloth);
        Sign("HE SEES YOU WORKING", new Vector3(0f, DoorHeight - .64f, Gate - .4f), 0f, .62f, new Color(.95f, .9f, .78f), 10.5f);

        // Boards either side of the gate: the quota, and the lists.
        b.Box(new Vector3(-12.5f, 5.6f, Gate - .35f), new Vector3(6.4f, 3.2f, .08f), Mats.Board);
        quota = Sign("", new Vector3(-12.5f, 5.6f, Gate - .4f), 0f, .5f, new Color(1f, .66f, .22f), 6f);
        b.Box(new Vector3(12.5f, 5.6f, Gate - .35f), new Vector3(6.4f, 3.2f, .08f), Mats.Board);
        Sign("NICE LIST\n3 NAMES\n\nNAUGHTY LIST\nEVERYONE ELSE", new Vector3(12.5f, 5.6f, Gate - .4f), 0f, .4f, new Color(.9f, .92f, .95f), 6f);

        // Hazard stripes across the gate threshold, bay side.
        for (int i = 0; i < 14; i++)
            b.Box(new Vector3(-DoorHalfWidth + .5f + i, FloorTop + .01f, Gate + .9f), new Vector3(1f, .02f, .9f), (i & 1) == 0 ? Mats.Hazard : Mats.Iron);

        Voice(new Vector3(0f, 11f, Gate - 1f), CueMusicBox, true, .32f, 5f, 75f);
    }

    private static Material Portrait()
    {
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        var m = Own(new Material(lit != null ? lit : Shader.Find("Sprites/Default")) { name = "Christmas portrait" });
        Texture2D face = ChristmasArt.SantaFace();
        m.mainTexture = face;
        if (m.HasProperty(ShaderIds.BaseMap)) m.SetTexture(ShaderIds.BaseMap, face);
        if (m.HasProperty(ShaderIds.BaseColor)) m.SetColor(ShaderIds.BaseColor, Color.white);
        if (m.HasProperty(ShaderIds.Smoothness)) m.SetFloat(ShaderIds.Smoothness, .08f);
        if (m.HasProperty(ShaderIds.AlphaClip))
        {
            m.SetFloat(ShaderIds.AlphaClip, 1f);
            m.SetFloat(CutoffId, .45f);
            m.EnableKeyword("_ALPHATEST_ON");
            m.renderQueue = (int)RenderQueue.AlphaTest;
        }
        return m;
    }

    // Benches against both walls, an elf at each - working until the pilot comes near, then watching.
    private static void BuildBenches(Batch b)
    {
        ArtModel elf = ChristmasArt.Model(ChristmasArt.Elf);
        benchWork = elf.Clip("work");
        var rng = new System.Random(2512);
        int n = 0;
        for (int s = -1; s <= 1; s += 2)
        {
            for (float z = Back + 10f; z <= Gate - 10f; z += 8f, n++)
            {
                float x = s * 12.8f;
                b.Box(new Vector3(x, 1.02f, z), new Vector3(1.9f, .14f, 6.2f), Mats.Timber);
                for (int cx = -1; cx <= 1; cx += 2)
                    for (int cz = -1; cz <= 1; cz += 2)
                        b.Box(new Vector3(x + cx * .8f, .5f, z + cz * 2.95f), new Vector3(.14f, .95f, .14f), Mats.Timber);
                b.Box(new Vector3(x, .35f, z), new Vector3(1.6f, .06f, 5.8f), Mats.Timber);
                b.Box(new Vector3(x + s * .92f, 2f, z), new Vector3(.06f, 1.95f, 6.2f), Mats.Peg);
                for (int t = 0; t < 4; t++)
                    b.Box(new Vector3(x + s * .86f, 1.75f + (t & 1) * .6f, z - 2.2f + t * 1.4f), new Vector3(.08f, .45f, .12f), Mats.Iron);
                Solid(new Vector3(x, .55f, z), new Vector3(1.9f, 1.1f, 6.2f));
                for (int g = 0; g < 3; g++)
                {
                    float size = .3f + (float)rng.NextDouble() * .3f;
                    Present(b, new Vector3(x + (float)(rng.NextDouble() - .5) * 1.1f, 1.09f + size * .5f, z + (float)(rng.NextDouble() - .5) * 5f), size,
                        (float)rng.NextDouble() * 90f, rng.Next(Mats.Gifts.Length));
                }

                // A lamp on an arm from the back panel, over the bench; every other one lit.
                Vector3 bulb = new Vector3(x + s * .05f, 2.75f, z);
                b.Box(new Vector3(x + s * .5f, 3f, z), new Vector3(.9f, .08f, .08f), Mats.Iron);
                b.Add(Shapes.Cone, bulb + Vector3.up * .18f, new Vector3(.55f, .3f, .55f), Mats.Iron);
                b.Add(Shapes.Ball, bulb, Vector3.one * .2f, (n & 1) == 0 ? Mats.BulbWarm : Mats.Iron);
                if ((n & 1) == 0) Lamp(bulb + Vector3.down * .25f, 9f, 3.5f, new Color(1f, .7f, .4f));

                var go = new GameObject("Bench Elf");
                go.transform.SetParent(root, false);
                float yaw = s < 0 ? -90f : 90f;
                go.transform.localPosition = new Vector3(s * 11.2f, FloorTop, z + (float)(rng.NextDouble() - .5) * 2f);
                go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
                watchers.Add(new Watcher
                {
                    Body = go.transform,
                    Player = ChristmasArt.Dress(go, elf),
                    Yaw = yaw,
                    Look = yaw,
                    Phase = (float)rng.NextDouble(),
                    Clock = (float)rng.NextDouble() * 4f,
                    Rate = .85f + (float)rng.NextDouble() * .3f
                });
            }
        }
    }

    // Two conveyors down the hall, presents riding them through stamping presses.
    private static void BuildLines(Batch b)
    {
        float mid = (BeltStart + BeltEnd) * .5f, length = BeltEnd - BeltStart;
        var rng = new System.Random(77);
        belt = Mats.Belt;
        beltHasBaseMap = belt != null && belt.HasProperty(ShaderIds.BaseMap);
        Mesh strip = Own(Strip(1.4f, length));
        for (int s = -1; s <= 1; s += 2)
        {
            float x = s * BeltX;
            b.Long(new Vector3(x, BeltTop - .16f, mid), new Vector3(1.5f, .3f, length), Mats.Iron);
            for (int o = -1; o <= 1; o += 2)
                b.Long(new Vector3(x + o * .8f, BeltTop + .05f, mid), new Vector3(.1f, .26f, length), Mats.Steel);
            for (float z = BeltStart + 1f; z < BeltEnd; z += 4f)
                for (int o = -1; o <= 1; o += 2)
                    b.Box(new Vector3(x + o * .62f, (BeltTop - .3f) * .5f, z), new Vector3(.12f, BeltTop - .3f, .12f), Mats.Iron);
            Solid(new Vector3(x, (BeltTop + .25f) * .5f, mid), new Vector3(1.8f, BeltTop + .25f, length));

            var top = new GameObject("Belt", typeof(MeshFilter), typeof(MeshRenderer));
            top.transform.SetParent(root, false);
            top.transform.localPosition = new Vector3(x, BeltTop + .005f, mid);
            top.GetComponent<MeshFilter>().sharedMesh = strip;
            top.GetComponent<MeshRenderer>().sharedMaterial = belt;

            // Hopper at the head of the line, outbound crate at its end.
            b.Box(new Vector3(x, BeltTop + 1.2f, BeltStart - .4f), new Vector3(2.6f, 2.6f, 2.4f), Mats.Timber);
            Solid(new Vector3(x, (BeltTop + 2.5f) * .5f, BeltStart - .4f), new Vector3(2.6f, BeltTop + 2.5f, 2.4f));
            b.Box(new Vector3(x, 1.05f, BeltEnd + 1.3f), new Vector3(2.6f, 2.1f, 2.4f), Mats.Timber);
            b.Box(new Vector3(x, 2.12f, BeltEnd + 1.3f), new Vector3(2.7f, .08f, 2.5f), Mats.Iron);
            Solid(new Vector3(x, 1.05f, BeltEnd + 1.3f), new Vector3(2.6f, 2.1f, 2.4f));

            const int count = 14;
            float loop = length + 1.6f;
            for (int i = 0; i < count; i++)
            {
                float size = .38f + (float)rng.NextDouble() * .17f;
                var parcel = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Object.Destroy(parcel.GetComponent<Collider>());
                parcel.name = "Parcel";
                parcel.transform.SetParent(root, false);
                parcel.transform.localPosition = new Vector3(x + (float)(rng.NextDouble() - .5) * .5f, BeltTop + size * .5f + .01f, BeltStart - .8f + i * loop / count);
                parcel.transform.localRotation = Quaternion.Euler(0f, (float)rng.NextDouble() * 40f - 20f, 0f);
                parcel.transform.localScale = Vector3.one * size;
                MeshRenderer pr = parcel.GetComponent<MeshRenderer>();
                pr.sharedMaterial = Mats.Gifts[rng.Next(Mats.Gifts.Length)];
                pr.shadowCastingMode = ShadowCastingMode.Off;
                GameObject ribbon = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Object.Destroy(ribbon.GetComponent<Collider>());
                ribbon.transform.SetParent(parcel.transform, false);
                ribbon.transform.localScale = new Vector3(1.04f, 1.04f, .18f);
                MeshRenderer rr = ribbon.GetComponent<MeshRenderer>();
                rr.sharedMaterial = Mats.Ribbon;
                rr.shadowCastingMode = ShadowCastingMode.Off;
                parcels.Add(parcel.transform);
            }

            foreach (float z in new[] { -70f, -40f })
            {
                for (int o = -1; o <= 1; o += 2)
                {
                    b.Box(new Vector3(x + o * 1.25f, 2.75f, z), new Vector3(.45f, 5.5f, .45f), Mats.Iron);
                    Solid(new Vector3(x + o * 1.25f, 2.75f, z), new Vector3(.45f, 5.5f, .45f));
                }
                b.Box(new Vector3(x, 5.6f, z), new Vector3(3f, .8f, 1.1f), Mats.Iron);
                b.Box(new Vector3(x + .9f, 6.05f, z), new Vector3(.5f, .12f, .5f), Mats.Hazard);
                var press = new Press { Phase = (float)rng.NextDouble() * PressCycle };
                press.Head = Moving(PrimitiveType.Cube, "Press Head", new Vector3(x, PressUp, z), new Vector3(1.6f, .7f, 1.4f), Mats.Steel);
                press.Ram = Moving(PrimitiveType.Cylinder, "Press Ram", new Vector3(x, 4.8f, z), new Vector3(.34f, .4f, .34f), Mats.Steel);
                press.Warn = Moving(PrimitiveType.Sphere, "Press Warning", new Vector3(x - .9f, 6.15f, z), Vector3.one * .3f, warnOff).GetComponent<MeshRenderer>();
                press.Voice = Voice(new Vector3(x, 2f, z), CuePress, false, .75f, 4f, 70f);
                presses.Add(press);
            }
        }
        Voice(new Vector3(0f, 5f, -50f), CueHum, true, .42f, 30f, 170f);
    }

    private static Transform Moving(PrimitiveType type, string name, Vector3 at, Vector3 size, Material material)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        Object.Destroy(go.GetComponent<Collider>());
        go.name = name;
        go.transform.SetParent(root, false);
        go.transform.localPosition = at;
        go.transform.localScale = size;
        MeshRenderer r = go.GetComponent<MeshRenderer>();
        r.sharedMaterial = material;
        r.shadowCastingMode = ShadowCastingMode.Off;
        return go.transform;
    }

    // Lamps on chains down the aisle; three of them failing.
    private static void BuildLamps(Batch b)
    {
        int i = 0;
        for (float z = Back + 8f; z < Gate - 2f; z += 12f, i++)
        {
            b.Box(new Vector3(0f, (Height + 10.7f) * .5f, z), new Vector3(.06f, Height - 10.7f, .06f), Mats.Iron);
            b.Add(Shapes.Cone, new Vector3(0f, 10.45f, z), new Vector3(1.5f, .55f, 1.5f), Mats.Iron);
            b.Add(Shapes.Ball, new Vector3(0f, 10.12f, z), Vector3.one * .34f, Mats.BulbWarm);
            Light light = Lamp(new Vector3(0f, 9.9f, z), 30f, 60f, new Color(1f, .72f, .42f));
            if (i == 1 || i == 4 || i == 6) flickers.Add((light, light.intensity, i * 7.31f));
        }

        // String lights under the eaves, the one cheerful thing in here.
        Material[] bulbs = { Mats.BulbRed, Mats.BulbGreen, Mats.BulbGold };
        int k = 0;
        for (float z = Back + 2f; z < Front - 1f; z += 2.5f, k++)
            for (int s = -1; s <= 1; s += 2)
                b.Add(Shapes.Ball, new Vector3(s * (HalfWidth - 1.1f), Height - 3.2f - .3f * Mathf.Abs(Mathf.Sin(z * .63f)), z), Vector3.one * .22f,
                    bulbs[(k + (s > 0 ? 1 : 0)) % 3]);
    }

    // The mech bay: grating, hazard paint, cold spotlights on the TW-7, drums and crates, the tree, the shutter.
    private static void BuildBay(Batch b)
    {
        Vector3 pad = new Vector3(NorthPole.MechStart.x, 0f, NorthPole.MechStart.z);
        for (int edge = 0; edge < 4; edge++)
        {
            for (int i = 0; i < 11; i++)
            {
                float t = -5.5f + i + .5f;
                Vector3 at = edge < 2 ? new Vector3(t, 0f, (edge == 0 ? -1 : 1) * 5.5f) : new Vector3((edge == 2 ? -1 : 1) * 5.5f, 0f, t);
                Vector3 size = edge < 2 ? new Vector3(1f, .02f, .4f) : new Vector3(.4f, .02f, 1f);
                b.Box(pad + at + Vector3.up * (FloorTop + .01f), size, (i & 1) == 0 ? Mats.Hazard : Mats.Iron);
            }
        }
        for (int s = -1; s <= 1; s += 2)
            Spot(new Vector3(s * 11f, Height - 1f, Gate + 4f), pad + Vector3.up * 3.5f, 42f, 52f, 300f, new Color(.82f, .9f, 1f));
        Lamp(new Vector3(0f, 12f, 12f), 30f, 45f, new Color(.75f, .85f, 1f));

        // Gantry with a hook over the bay.
        b.Box(new Vector3(0f, Height - 2.2f, 10f), new Vector3(HalfWidth * 2f - 1.5f, .6f, .8f), Mats.Hazard);
        b.Box(new Vector3(7f, Height - 2.9f, 10f), new Vector3(1.2f, .8f, 1.2f), Mats.Iron);
        b.Box(new Vector3(7f, Height - 5.5f, 10f), new Vector3(.05f, 4.4f, .05f), Mats.Iron);
        b.Add(Shapes.Cone, new Vector3(7f, Height - 7.9f, 10f), new Vector3(.6f, .5f, .6f), Mats.Steel, new Vector3(180f, 0f, 0f));

        var rng = new System.Random(4242);
        for (int i = 0; i < 7; i++)
        {
            Vector3 at = new Vector3(15.6f - (i % 2) * 1.1f, FloorTop + .65f, Gate + 3f + i * 1.15f);
            b.Add(Shapes.Drum, at, new Vector3(.95f, .65f, .95f), (i % 3) == 0 ? Mats.DrumBlue : Mats.DrumRed);
            Solid(at, new Vector3(.95f, 1.3f, .95f));
        }
        for (int i = 0; i < 6; i++)
        {
            Vector3 at = new Vector3(-15.4f + (i % 2) * 1.6f, FloorTop + .45f + (i / 4) * .9f, 14f + (i % 4 / 2) * 1.3f);
            b.Box(at, new Vector3(1.5f, .9f, 1.2f), Mats.Olive, new Vector3(0f, (float)rng.NextDouble() * 8f, 0f));
            Solid(at, new Vector3(1.5f, .9f, 1.2f));
        }
        b.Box(new Vector3(-(HalfWidth - .44f), 8.4f, 2f), new Vector3(.05f, 1.4f, 7f), Mats.Hazard);
        Sign("VOLOT BAY   KEEP CLEAR", new Vector3(-(HalfWidth - .48f), 8.4f, 2f), -90f, .6f, new Color(.08f, .07f, .05f), 6.8f);

        Tree(b, new Vector3(-11f, FloorTop, 10f), 1f, indoor: true);

        // The roller shutter over the bay door, its drum above it, the beacon that turns on when it rolls.
        b.Add(Shapes.Drum, new Vector3(0f, DoorHeight + .45f, Front - .7f), new Vector3(.9f, DoorHalfWidth + .2f, .9f), Mats.Iron, new Vector3(0f, 0f, 90f));
        GameObject door = GameObject.CreatePrimitive(PrimitiveType.Cube);
        door.name = "Bay Shutter";
        door.layer = PhysicsLayers.Statics;
        door.transform.SetParent(root, false);
        door.transform.localPosition = new Vector3(0f, DoorHeight * .5f, Front - .7f);
        door.transform.localScale = new Vector3(DoorHalfWidth * 2f, DoorHeight, .25f);
        door.GetComponent<MeshRenderer>().sharedMaterial = Mats.Shutter;
        door.GetComponent<BoxCollider>().sharedMaterial = grateFloor;
        shutter = door.transform;
        shutterVoice = Voice(new Vector3(0f, DoorHeight, Front - 1f), CueShutter, false, 1f, 12f, 220f);
        beacon = Lamp(new Vector3(0f, DoorHeight + 1.4f, Front - 1.6f), 24f, 0f, new Color(1f, .55f, .1f));
        beacon.enabled = false;
        b.Add(Shapes.Ball, new Vector3(0f, DoorHeight + 1.25f, Front - .55f), new Vector3(.5f, .35f, .5f), Mats.BulbGold);
    }

    // Outside: chimney smoke, the neon sign, candy canes, path and arena lamps, pines on the dunes.
    private static void BuildYard(Batch b)
    {
        float chimneyX = 10f, chimneyZ = -60f, roofY = Height + Ridge * (1f - chimneyX / HalfWidth);
        b.Box(new Vector3(chimneyX, roofY + 2.6f, chimneyZ), new Vector3(2f, 6.2f, 2f), Mats.Brick);
        b.Box(new Vector3(chimneyX, roofY + 5.8f, chimneyZ), new Vector3(2.5f, .35f, 2.5f), Mats.Snow);
        Smoke(new Vector3(chimneyX, roofY + 6.2f, chimneyZ));

        for (int s = -1; s <= 1; s += 2)
            for (int w = 0; w < 2; w++)
            {
                float x = s * (DoorHalfWidth + 2.6f + w * 4.6f);
                b.Box(new Vector3(x, 6.5f, Front + .42f), new Vector3(1.8f, 2.6f, .04f), Mats.WindowWarm);
                b.Box(new Vector3(x, 6.5f, Front - .42f), new Vector3(1.8f, 2.6f, .04f), Mats.WindowNight);
                b.Box(new Vector3(x, 6.5f, Front + .46f), new Vector3(.1f, 2.6f, .07f), Mats.Trim);
                b.Box(new Vector3(x, 6.5f, Front + .46f), new Vector3(1.8f, .1f, .07f), Mats.Trim);
                b.Box(new Vector3(x, 5.15f, Front + .5f), new Vector3(2.2f, .14f, .16f), Mats.Trim);
                b.Box(new Vector3(x, 7.85f, Front + .48f), new Vector3(2.1f, .12f, .1f), Mats.Trim);
            }
        Material[] gableBulbs = { Mats.BulbRed, Mats.BulbGreen, Mats.BulbGold };
        for (int s = -1; s <= 1; s += 2)
            for (int i = 0; i <= 16; i++)
            {
                // Hung just under the roof slab's edge (the slab's centre line rises Ridge/HalfWidth per metre in from the eave).
                float x = s * (HalfWidth + .9f) * (1f - i / 16f);
                float y = Height + Ridge * .5f + .35f + (HalfWidth * .5f - Mathf.Abs(x)) * (Ridge / HalfWidth) - .65f;
                b.Add(Shapes.Ball, new Vector3(x, y, Front + .9f), Vector3.one * .45f, gableBulbs[i % 3]);
            }
        b.Box(new Vector3(0f, Height + 2.3f, Front + .48f), new Vector3(19f, 2.5f, .16f), Mats.Board);
        neon = Sign("SANTA'S WORKSHOP", new Vector3(0f, Height + 2.3f, Front + .58f), 180f, 1.7f, new Color(1f, .3f, .2f), 18.5f);

        Material red = Mats.CaneRed;
        for (int s = -1; s <= 1; s += 2)
            for (int k = 0; k < 12; k++)
                b.Add(Shapes.Drum, new Vector3(s * (DoorHalfWidth + 1.6f), .25f + k * .5f, Front + 1.5f), new Vector3(.45f, .25f, .45f), (k & 1) == 0 ? red : Mats.Trim);

        for (int s = -1; s <= 1; s += 2) LampPost(b, new Vector3(s * 9f, 0f, Front + 16f), 7f, 22f, 30f);
        for (int i = 0; i < 6; i++)
        {
            float a = i * 60f * Mathf.Deg2Rad; // none in front of the door
            LampPost(b, NorthPole.ArenaCenter + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 85f, 10f, 50f, 90f);
        }
        BuildGrounds(b);

        var rng = new System.Random(1999);
        int placed = 0;
        for (int tries = 0; tries < 400 && placed < 38; tries++)
        {
            float a = (float)rng.NextDouble() * Mathf.PI * 2f, r = 45f + (float)rng.NextDouble() * 560f;
            Vector3 at = new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
            if (Mathf.Abs(at.x) < 32f && at.z > Back - 18f && at.z < Front + 200f) continue;
            if ((at - NorthPole.ArenaCenter).sqrMagnitude < 115f * 115f || KeptOut(at, 6f)) continue;
            at.y = NorthPole.SnowHeight(at.x, at.z) - .3f;
            Tree(b, at, .9f + (float)rng.NextDouble() * 1.1f, indoor: false);
            placed++;
        }
        BuildForest(b);
    }

    private static void LampPost(Batch b, Vector3 at, float height, float range, float intensity)
    {
        at.y = NorthPole.SnowHeight(at.x, at.z);
        b.Add(Shapes.Drum, at + Vector3.up * height * .5f, new Vector3(.32f, height * .5f, .32f), Mats.Iron);
        b.Add(Shapes.Ball, at + Vector3.up * (height + .4f), Vector3.one * 1f, Mats.LampGlobe);
        Lamp(at + Vector3.up * height, range, intensity, new Color(1f, .82f, .55f));
    }

    private static void Tree(Batch b, Vector3 at, float scale, bool indoor)
    {
        b.Add(Shapes.Drum, at + new Vector3(0f, .8f, 0f) * scale, new Vector3(.7f, .8f, .7f) * scale, Mats.Trunk);
        for (int i = 0; i < 4; i++)
        {
            float w = (5.4f - i * 1.15f) * scale, y = (1.4f + i * 1.7f) * scale;
            b.Add(Shapes.Cone, at + new Vector3(0f, y + 1.4f * scale, 0f), new Vector3(w, 2.8f * scale, w), Mats.Needles);
            if (!indoor) b.Add(Shapes.Cone, at + new Vector3(0f, y + 2.25f * scale, 0f), new Vector3(w * .42f, 1.1f * scale, w * .42f), Mats.Snow);
        }
        if (!indoor) return;
        b.Add(Shapes.Ball, at + new Vector3(0f, 9.4f, 0f), Vector3.one * .7f, Mats.Star);
        Material[] baubles = { Mats.BulbRed, Mats.BulbGold, Mats.BulbGreen };
        for (int i = 0; i < 22; i++)
        {
            float h = .25f + (i % 7) / 7f * .75f;
            float y = 1.9f + h * 6.6f, r = (1f - h) * 2.5f + .35f, a = i * 2.39996f;
            b.Add(Shapes.Ball, at + new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r), Vector3.one * .3f, baubles[i % 3]);
        }
        Lamp(at + new Vector3(0f, 6f, 3f), 14f, 18f, new Color(1f, .82f, .5f));
    }

    private static void Present(Batch b, Vector3 at, float size, float yaw, int colour)
    {
        Vector3 euler = new Vector3(0f, yaw, 0f);
        b.Box(at, Vector3.one * size, Mats.Gifts[colour], euler);
        b.Box(at, new Vector3(size * 1.03f, size * 1.03f, size * .16f), Mats.Ribbon, euler);
        b.Box(at, new Vector3(size * .16f, size * 1.03f, size * 1.03f), Mats.Ribbon, euler);
    }

    private static void Smoke(Vector3 at)
    {
        var go = new GameObject("Chimney Smoke");
        go.SetActive(false);
        go.transform.SetParent(root, false);
        go.transform.localPosition = at;
        ParticleSystem ps = go.AddComponent<ParticleSystem>();
        ParticleSystem.MainModule main = ps.main;
        main.loop = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(7f, 10f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(1.2f, 2f);
        main.startSize = new ParticleSystem.MinMaxCurve(2f, 3.5f);
        main.startColor = new Color(.32f, .32f, .35f, .55f);
        main.maxParticles = 90;
        if (Datum.origin != null)
        {
            main.simulationSpace = ParticleSystemSimulationSpace.Custom; // rides the floating origin with the pocket
            main.customSimulationSpace = Datum.origin;
        }
        else main.simulationSpace = ParticleSystemSimulationSpace.World;
        ParticleSystem.EmissionModule emission = ps.emission;
        emission.rateOverTime = 7f;
        ParticleSystem.ShapeModule shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 8f;
        shape.radius = .5f;
        shape.rotation = new Vector3(-90f, 0f, 0f);
        ParticleSystem.SizeOverLifetimeModule grow = ps.sizeOverLifetime;
        grow.enabled = true;
        grow.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, .6f, 1f, 2.4f));
        ParticleSystem.ColorOverLifetimeModule fade = ps.colorOverLifetime;
        fade.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, .12f), new GradientAlphaKey(0f, 1f) });
        fade.color = g;
        ParticleSystem.VelocityOverLifetimeModule drift = ps.velocityOverLifetime;
        drift.enabled = true;
        drift.space = ParticleSystemSimulationSpace.World;
        drift.x = new ParticleSystem.MinMaxCurve(.6f, 1.4f);
        drift.y = new ParticleSystem.MinMaxCurve(0f, 0f);
        drift.z = new ParticleSystem.MinMaxCurve(.2f, .6f);
        ParticleSystemRenderer renderer = go.GetComponent<ParticleSystemRenderer>();
        SmokeFx.Bind(renderer, SmokeFx.Puff);
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        go.SetActive(true);
        ps.Play();
    }

    // ---------------------------------------------------------------- moving parts

    private static void MoveBelts(float dt)
    {
        beltOffset = Mathf.Repeat(beltOffset - BeltSpeed * dt * .5f, 1f);
        if (belt != null)
        {
            Vector2 offset = new Vector2(0f, beltOffset);
            belt.mainTextureOffset = offset;
            if (beltHasBaseMap) belt.SetTextureOffset(ShaderIds.BaseMap, offset);
        }
        float loop = BeltEnd - BeltStart + 1.6f;
        foreach (Transform p in parcels)
        {
            if (p == null) continue;
            Vector3 at = p.localPosition;
            at.z += BeltSpeed * dt;
            if (at.z > BeltEnd + .8f) at.z -= loop;
            p.localPosition = at;
        }
    }

    // Warning light, slam, hold, slow climb, rest.
    private static void Stamp(Press p, float now)
    {
        if (p.Head == null) return;
        float c = Mathf.Repeat(now + p.Phase, PressCycle);
        float y;
        if (c < .35f) y = PressUp;
        else if (c < .5f) y = Mathf.Lerp(PressUp, PressDown, Sq((c - .35f) / .15f));
        else if (c < .8f) y = PressDown;
        else if (c < 2f) y = Mathf.Lerp(PressDown, PressUp, Mathf.SmoothStep(0f, 1f, (c - .8f) / 1.2f));
        else y = PressUp;
        Vector3 at = p.Head.localPosition;
        at.y = y;
        p.Head.localPosition = at;
        float beam = 5.2f, top = y + .35f;
        p.Ram.localPosition = new Vector3(at.x, (beam + top) * .5f, at.z);
        p.Ram.localScale = new Vector3(.34f, Mathf.Max(.05f, (beam - top) * .5f), .34f);
        if (p.Warn != null)
        {
            Material want = c < .5f ? warnOn : warnOff;
            if (p.Warn.sharedMaterial != want) p.Warn.sharedMaterial = want;
        }
        bool down = c >= .5f && c < .8f;
        if (down && !p.Struck)
        {
            if (p.Voice != null && p.Voice.clip != null)
            {
                p.Voice.pitch = Random.Range(.93f, 1.05f);
                p.Voice.PlayOneShot(p.Voice.clip);
            }
            WorldEffectCamera.Shake(p.Head.position, 14f, .12f);
        }
        p.Struck = down;
    }

    private static float Sq(float x) => x * x;

    // Elves keep hammering until the pilot is near, then stop mid-swing and turn to watch them go by.
    private static void Stare(float now, float dt)
    {
        if (watchers.Count == 0) return;
        Camera cam = WorldEffectCamera.Main;
        if (cam == null) return;
        Vector3 eye = root.InverseTransformPoint(cam.transform.position);
        foreach (Watcher w in watchers)
        {
            if (w.Body == null) continue;
            Vector3 to = eye - w.Body.localPosition;
            to.y = 0f;
            float distance = to.magnitude;
            bool watching = distance < StareReach && distance > .2f;
            float want = watching ? Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg : w.Yaw;
            w.Look = Mathf.MoveTowardsAngle(w.Look, want, dt * (watching ? 140f : 60f));
            if (!watching) w.Clock += dt * w.Rate;
            bool animated = w.Player != null && w.Player.Model.Shipped;
            if (animated) w.Player.Play(benchWork, w.Clock);
            float rock = watching || animated ? 0f : Mathf.Sin(now * 5.2f + w.Phase * 6.3f) * 4f;
            w.Body.localRotation = Quaternion.Euler(rock, w.Look, 0f);
        }
    }

    private static void RollShutter(float now)
    {
        if (shutter == null || openedAt < 0f) return;
        float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((now - openedAt) / ShutterSeconds));
        float height = Mathf.Lerp(DoorHeight, .4f, t);
        shutter.localScale = new Vector3(DoorHalfWidth * 2f, height, .25f);
        shutter.localPosition = new Vector3(0f, DoorHeight - height * .5f, Front - .7f);
        if (beacon != null) beacon.intensity = now - openedAt < 9f && Mathf.Repeat(now * 2.2f, 1f) < .5f ? 70f : 0f;
    }

    // ---------------------------------------------------------------- helpers

    private static BoxCollider Solid(Vector3 at, Vector3 size, PhysicsMaterial material = null)
    {
        var go = new GameObject("Workshop Solid") { layer = PhysicsLayers.Statics };
        go.transform.SetParent(root, false);
        go.transform.localPosition = at;
        BoxCollider box = go.AddComponent<BoxCollider>();
        box.size = size;
        box.sharedMaterial = material != null ? material : woodFloor;
        return box;
    }

    private static Light Lamp(Vector3 at, float range, float intensity, Color color)
    {
        var go = new GameObject("Workshop Lamp");
        go.transform.SetParent(root, false);
        go.transform.localPosition = at;
        Light light = go.AddComponent<Light>();
        light.type = LightType.Point;
        light.range = range;
        light.intensity = intensity;
        light.color = color;
        light.shadows = LightShadows.None;
        return light;
    }

    private static void Spot(Vector3 at, Vector3 target, float range, float angle, float intensity, Color color)
    {
        var go = new GameObject("Workshop Spot");
        go.transform.SetParent(root, false);
        go.transform.localPosition = at;
        go.transform.localRotation = Quaternion.LookRotation(target - at, Vector3.up);
        Light light = go.AddComponent<Light>();
        light.type = LightType.Spot;
        light.range = range;
        light.spotAngle = angle;
        light.innerSpotAngle = angle * .55f;
        light.intensity = intensity;
        light.color = color;
        light.shadows = LightShadows.None;
    }

    // World text: size is the line height in metres; yaw turns its readable side (by default toward -z).
    private static TextMeshPro Sign(string text, Vector3 at, float yaw, float size, Color color, float width)
    {
        var go = new GameObject("Workshop Sign", typeof(RectTransform), typeof(TextMeshPro));
        go.transform.SetParent(root, false);
        go.transform.localPosition = at;
        go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
        TextMeshPro tmp = go.GetComponent<TextMeshPro>();
        TMP_FontAsset face = AvType.Face(AvFace.CondStrong);
        if (face != null) tmp.font = face;
        tmp.rectTransform.sizeDelta = new Vector2(width, size * 8f);
        tmp.fontSize = size * 10f;
        tmp.enableAutoSizing = false;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.richText = false;
        tmp.color = color;
        tmp.text = text;
        tmp.renderer.shadowCastingMode = ShadowCastingMode.Off;
        tmp.renderer.receiveShadows = false;
        return tmp;
    }

    private static AudioSource Voice(Vector3 at, string cue, bool loop, float volume, float near, float far)
    {
        AudioClip clip = SfxClips.Get(cue);
        if (clip == null) return null;
        var go = new GameObject("Workshop Sound");
        go.transform.SetParent(root, false);
        go.transform.localPosition = at;
        AudioSource source = go.AddComponent<AudioSource>();
        source.clip = clip;
        source.loop = loop;
        source.volume = volume;
        source.playOnAwake = false;
        source.spatialBlend = 1f;
        source.rolloffMode = AudioRolloffMode.Linear;
        source.minDistance = near;
        source.maxDistance = far;
        source.dopplerLevel = 0f;
        AudioKit.Route(source, AudioMixerKind.Effects);
        if (loop)
        {
            source.time = Random.value * clip.length * .8f;
            source.Play();
        }
        return source;
    }

    // A flat strip, normal up, v running along its length one repeat per 2 m.
    private static Mesh Strip(float width, float length)
    {
        float x = width * .5f, z = length * .5f;
        var mesh = new Mesh { name = "Workshop Belt" };
        mesh.SetVertices(new[] { new Vector3(-x, 0f, -z), new Vector3(x, 0f, -z), new Vector3(-x, 0f, z), new Vector3(x, 0f, z) });
        mesh.SetNormals(new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up });
        mesh.SetUVs(0, new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, length * .5f), new Vector2(1f, length * .5f) });
        mesh.SetTriangles(new[] { 0, 2, 1, 1, 2, 3 }, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    // ---------------------------------------------------------------- materials, shapes, batching

    private static class Mats
    {
        internal static Material Wood, Grate, Barn, Timber, Roof, Trim, Snow, Ice, Iron, Steel, Belt, Paper, Cloth, Board, Gold, Backdrop, Peg;
        internal static Material Hazard, Coal, Olive, DrumRed, DrumBlue, Brick, Trunk, Needles, CaneRed, Shutter, Ribbon;
        internal static Material WindowWarm, WindowNight, BulbWarm, BulbRed, BulbGreen, BulbGold, Star, LampGlobe;
        internal static Material[] Gifts;

        internal static void Make()
        {
            Texture2D planks = Own(Planks()), grate = Own(Grid(64, 8, 2, 205, 30)), rubber = Own(Grid(64, 16, 3, 70, 26)), slats = Own(Grid(64, 64, 6, 120, 200));
            Wood = Textured("wood-floor", new Color(.52f, .36f, .22f), .18f, planks);
            Barn = Textured("barn-boards", new Color(.5f, .12f, .09f), .1f, planks);
            Timber = Textured("timber", new Color(.36f, .23f, .14f), .12f, planks);
            Peg = Textured("timber-peg", new Color(.62f, .48f, .32f), .1f, planks);
            Grate = Textured("metal-grate", new Color(.55f, .57f, .6f), .45f, grate, .55f);
            Belt = Textured("belt", new Color(.5f, .5f, .5f), .25f, rubber);
            Shutter = Textured("metal-shutter", new Color(.5f, .52f, .55f), .4f, slats, .5f);
            Shutter.mainTextureScale = new Vector2(1f, 6f);
            if (Shutter.HasProperty(ShaderIds.BaseMap)) Shutter.SetTextureScale(ShaderIds.BaseMap, new Vector2(1f, 6f));
            Roof = ChristmasArt.Plain("roof", new Color(.3f, .05f, .06f), .2f);
            Trim = ChristmasArt.Plain("trim", new Color(.93f, .94f, .96f), .3f);
            Snow = ChristmasArt.Plain("snow", new Color(.86f, .9f, .96f), .35f);
            Ice = ChristmasArt.Plain("ice", new Color(.72f, .86f, 1f), .9f);
            Iron = ChristmasArt.Plain("iron", new Color(.11f, .11f, .12f), .45f);
            Steel = ChristmasArt.Plain("steel", new Color(.42f, .44f, .47f), .6f);
            Paper = ChristmasArt.Plain("paper", new Color(.86f, .8f, .66f), .05f);
            Cloth = ChristmasArt.Plain("cloth", new Color(.5f, .03f, .04f), .1f);
            Board = ChristmasArt.Plain("board", new Color(.05f, .06f, .05f), .2f);
            Gold = ChristmasArt.Plain("gold", new Color(.85f, .62f, .16f), .7f);
            Backdrop = ChristmasArt.Plain("backdrop", new Color(.22f, .02f, .03f), .1f);
            Hazard = ChristmasArt.Plain("hazard", new Color(.95f, .7f, .05f), .3f);
            Coal = ChristmasArt.Plain("coal", new Color(.04f, .04f, .045f), .55f);
            Olive = ChristmasArt.Plain("olive", new Color(.24f, .27f, .14f), .2f);
            DrumRed = ChristmasArt.Plain("drum-red", new Color(.55f, .08f, .06f), .35f);
            DrumBlue = ChristmasArt.Plain("drum-blue", new Color(.1f, .2f, .42f), .35f);
            Brick = ChristmasArt.Plain("brick", new Color(.35f, .13f, .1f), .1f);
            Trunk = ChristmasArt.Plain("trunk", new Color(.3f, .18f, .08f), .1f);
            Needles = ChristmasArt.Plain("needles", new Color(.09f, .27f, .16f), .1f);
            CaneRed = ChristmasArt.Plain("cane-red", new Color(.75f, .05f, .07f), .5f);
            Ribbon = ChristmasArt.Plain("ribbon", new Color(.95f, .78f, .2f), .7f);
            Gifts = new[]
            {
                ChristmasArt.Plain("gift-red", new Color(.7f, .06f, .08f), .4f), ChristmasArt.Plain("gift-green", new Color(.08f, .42f, .16f), .4f),
                ChristmasArt.Plain("gift-gold", new Color(.85f, .62f, .16f), .6f), ChristmasArt.Plain("gift-white", new Color(.92f, .92f, .95f), .4f)
            };
            WindowWarm = ChristmasArt.Glow("window-warm", new Color(1f, .58f, .26f));
            WindowNight = ChristmasArt.Glow("window-night", new Color(.05f, .08f, .16f));
            BulbWarm = ChristmasArt.Glow("bulb-warm", new Color(1f, .8f, .5f));
            BulbRed = ChristmasArt.Glow("bulb-red", new Color(1f, .15f, .12f));
            BulbGreen = ChristmasArt.Glow("bulb-green", new Color(.2f, 1f, .3f));
            BulbGold = ChristmasArt.Glow("bulb-gold", new Color(1f, .8f, .3f));
            Star = ChristmasArt.Glow("star", new Color(1f, .85f, .35f));
            LampGlobe = ChristmasArt.Glow("lamp", new Color(1f, .86f, .62f));
            warnOn = ChristmasArt.Glow("warn-on", new Color(1f, .12f, .08f));
            warnOff = ChristmasArt.Plain("warn-off", new Color(.25f, .03f, .03f), .6f);
        }

        private static Material Textured(string name, Color color, float smoothness, Texture2D texture, float metallic = 0f)
        {
            Material m = ChristmasArt.Plain(name, color, smoothness);
            m.mainTexture = texture;
            if (m.HasProperty(ShaderIds.BaseMap)) m.SetTexture(ShaderIds.BaseMap, texture);
            if (m.HasProperty(ShaderIds.Metallic)) m.SetFloat(ShaderIds.Metallic, metallic);
            return m;
        }

        // Boards across u (8 to a 2 m repeat): gaps, per-board tone, grain, staggered butt joints.
        private static Texture2D Planks()
        {
            const int size = 128, boards = 8, wide = size / boards;
            var px = new Color32[size * size];
            var rng = new System.Random(77);
            var tone = new float[boards];
            var joint = new int[boards];
            for (int i = 0; i < boards; i++)
            {
                tone[i] = .8f + (float)rng.NextDouble() * .32f;
                joint[i] = rng.Next(size);
            }
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int board = x / wide, across = x % wide;
                    float v = tone[board] * (.88f + .12f * Mathf.Sin(y * .31f + board * 7.1f + Mathf.Sin(x * .83f + y * .05f) * 2.3f));
                    if (across == 0) v *= .3f;
                    else if (across == 1 || across == wide - 1) v *= .8f;
                    if (y == joint[board]) v *= .4f;
                    byte c = (byte)Mathf.Clamp(v * 225f, 0f, 255f);
                    px[y * size + x] = new Color32(c, c, c, 255);
                }
            return MakeTexture("Christmas planks", size, px);
        }

        // Bars every `pitch` texels, `bar` wide; on/off brightness.
        private static Texture2D Grid(int size, int pitch, int bar, byte on, byte off)
        {
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    bool lit = pitch == size ? y % (size / 8) < bar : x % pitch < bar || y % pitch < bar;
                    byte c = lit ? on : off;
                    px[y * size + x] = new Color32(c, c, c, 255);
                }
            return MakeTexture("Christmas grid", size, px);
        }

        private static Texture2D MakeTexture(string name, int size, Color32[] px)
        {
            var t = new Texture2D(size, size, TextureFormat.RGBA32, true)
                { name = name, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
            t.SetPixels32(px);
            t.Apply(true, true);
            return t;
        }
    }

    private sealed class Shape
    {
        internal Vector3[] V, N;
        internal int[] T;
    }

    private static class Shapes
    {
        internal static readonly Shape Cube = FromPrimitive(PrimitiveType.Cube);
        internal static readonly Shape Drum = FromPrimitive(PrimitiveType.Cylinder);
        internal static readonly Shape Ball = MakeSphere(10, 7);
        internal static readonly Shape Cone = MakeCone(16);
        internal static readonly Shape Spike = MakeCone(6);
        internal static readonly Shape Gable = MakePrism();

        private static Shape FromPrimitive(PrimitiveType type)
        {
            GameObject probe = GameObject.CreatePrimitive(type);
            Mesh mesh = probe.GetComponent<MeshFilter>().sharedMesh;
            var shape = new Shape { V = mesh.vertices, N = mesh.normals, T = mesh.triangles };
            Object.DestroyImmediate(probe);
            return shape;
        }

        // Unit sphere of radius .5.
        private static Shape MakeSphere(int slices, int stacks)
        {
            var v = new List<Vector3>();
            var t = new List<int>();
            for (int j = 0; j <= stacks; j++)
            {
                float lat = Mathf.PI * j / stacks - Mathf.PI * .5f;
                for (int i = 0; i <= slices; i++)
                {
                    float lon = Mathf.PI * 2f * i / slices;
                    v.Add(new Vector3(Mathf.Cos(lat) * Mathf.Cos(lon), Mathf.Sin(lat), Mathf.Cos(lat) * Mathf.Sin(lon)) * .5f);
                }
            }
            for (int j = 0; j < stacks; j++)
                for (int i = 0; i < slices; i++)
                {
                    int a = j * (slices + 1) + i, c = a + slices + 1;
                    t.AddRange(new[] { a, c, a + 1, a + 1, c, c + 1 });
                }
            var n = new Vector3[v.Count];
            for (int i = 0; i < n.Length; i++) n[i] = v[i].normalized;
            return new Shape { V = v.ToArray(), N = n, T = t.ToArray() };
        }

        // Unit-height cone, base radius .5 on y = -.5, apex at y = +.5: drops into a cube's transform.
        private static Shape MakeCone(int sides)
        {
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var t = new List<int>();
            for (int i = 0; i < sides; i++)
            {
                float a0 = i * Mathf.PI * 2f / sides, a1 = (i + 1) * Mathf.PI * 2f / sides, am = (a0 + a1) * .5f;
                Vector3 p0 = new Vector3(Mathf.Cos(a0) * .5f, -.5f, Mathf.Sin(a0) * .5f), p1 = new Vector3(Mathf.Cos(a1) * .5f, -.5f, Mathf.Sin(a1) * .5f);
                Vector3 side = new Vector3(Mathf.Cos(am), .5f, Mathf.Sin(am)).normalized;
                int b = v.Count;
                v.Add(p0); v.Add(new Vector3(0f, .5f, 0f)); v.Add(p1);
                n.Add(side); n.Add(side); n.Add(side);
                t.Add(b); t.Add(b + 1); t.Add(b + 2);
                b = v.Count;
                v.Add(p0); v.Add(p1); v.Add(new Vector3(0f, -.5f, 0f));
                n.Add(Vector3.down); n.Add(Vector3.down); n.Add(Vector3.down);
                t.Add(b); t.Add(b + 1); t.Add(b + 2);
            }
            return new Shape { V = v.ToArray(), N = n.ToArray(), T = t.ToArray() };
        }

        // Gable end: triangle with its base on y = 0 from x = -.5 to .5, apex at (0, 1), z from -.5 to .5.
        private static Shape MakePrism()
        {
            Vector3 l0 = new Vector3(-.5f, 0f, -.5f), r0 = new Vector3(.5f, 0f, -.5f), a0 = new Vector3(0f, 1f, -.5f);
            Vector3 l1 = new Vector3(-.5f, 0f, .5f), r1 = new Vector3(.5f, 0f, .5f), a1 = new Vector3(0f, 1f, .5f);
            Vector3 left = new Vector3(-1f, .5f, 0f).normalized, right = new Vector3(1f, .5f, 0f).normalized;
            var v = new[] { l0, a0, r0, l1, r1, a1, l0, l1, a1, a0, r0, a0, a1, r1 };
            var n = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.forward, Vector3.forward, Vector3.forward, left, left, left, left, right, right, right, right };
            var t = new[] { 0, 1, 2, 3, 4, 5, 6, 8, 7, 6, 9, 8, 10, 12, 11, 10, 13, 12 };
            return new Shape { V = v, N = n, T = t };
        }
    }

    // Static pieces merged by material and hall slice (yard cell outside, so huts and trees keep their own lamps too), in the root's space, UVs box-mapped at one repeat per 2 m.
    private sealed class Batch
    {
        private sealed class Part
        {
            internal readonly List<Vector3> V = new List<Vector3>(), N = new List<Vector3>();
            internal readonly List<Vector2> U = new List<Vector2>();
            internal readonly List<int> T = new List<int>();
        }

        private readonly Dictionary<(Material, int), Part> parts = new Dictionary<(Material, int), Part>();

        internal void Box(Vector3 at, Vector3 size, Material material, Vector3 euler = default) => Add(Shapes.Cube, at, size, material, euler);

        // A piece long along z, cut at the slice lines so each slice keeps its own lamps.
        internal void Long(Vector3 at, Vector3 size, Material material, Vector3 euler = default)
        {
            float from = at.z - size.z * .5f, to = at.z + size.z * .5f;
            while (from < to - .01f)
            {
                float edge = Mathf.Min(to, Back + (Mathf.Floor((from - Back) / Slice + 1e-4f) + 1f) * Slice);
                Add(Shapes.Cube, new Vector3(at.x, at.y, (from + edge) * .5f), new Vector3(size.x, size.y, edge - from), material, euler);
                from = edge;
            }
        }

        internal void Add(Shape shape, Vector3 at, Vector3 size, Material material, Vector3 euler = default)
        {
            if (material == null) return;
            int slice = at.z < Back - 12f || at.z > Front + 12f || Mathf.Abs(at.x) > HalfWidth + 12f ? NorthPole.Cell(at) : Mathf.FloorToInt((at.z - Back) / Slice);
            if (!parts.TryGetValue((material, slice), out Part p)) parts[(material, slice)] = p = new Part();
            Matrix4x4 m = Matrix4x4.TRS(at, Quaternion.Euler(euler), size);
            int b = p.V.Count;
            for (int i = 0; i < shape.V.Length; i++)
            {
                Vector3 v = m.MultiplyPoint3x4(shape.V[i]);
                Vector3 n = m.MultiplyVector(shape.N[i]).normalized;
                float ax = Mathf.Abs(n.x), ay = Mathf.Abs(n.y), az = Mathf.Abs(n.z);
                Vector2 uv = ax >= ay && ax >= az ? new Vector2(v.z, v.y) : ay >= az ? new Vector2(v.x, v.z) : new Vector2(v.x, v.y);
                p.V.Add(v);
                p.N.Add(n);
                p.U.Add(uv * .5f);
            }
            foreach (int t in shape.T) p.T.Add(b + t);
        }

        internal void Build(Transform parent)
        {
            foreach (KeyValuePair<(Material, int), Part> kv in parts)
            {
                Part p = kv.Value;
                var mesh = new Mesh { name = "Workshop " + kv.Key.Item1.name };
                if (p.V.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
                mesh.SetVertices(p.V);
                mesh.SetNormals(p.N);
                mesh.SetUVs(0, p.U);
                mesh.SetTriangles(p.T, 0);
                mesh.RecalculateBounds();
                Own(mesh);
                var go = new GameObject(mesh.name, typeof(MeshFilter), typeof(MeshRenderer)) { layer = PhysicsLayers.Statics };
                go.transform.SetParent(parent, false);
                go.GetComponent<MeshFilter>().sharedMesh = mesh;
                MeshRenderer r = go.GetComponent<MeshRenderer>();
                r.sharedMaterial = kv.Key.Item1;
                r.shadowCastingMode = kv.Key.Item2 >= NorthPole.FarCell || kv.Key.Item1.name.Contains("barn") || kv.Key.Item1.name.Contains("roof") ? ShadowCastingMode.On : ShadowCastingMode.Off;
            }
        }
    }
}
