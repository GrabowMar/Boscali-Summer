using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Mission.Runtime;

// The grounds around the workshop, all built in code: the North Pole itself at the arena's heart, elf huts on the arena's
// rim whose doors swing open as elves pour out, guard towers sweeping searchlights, the reindeer stable, a frozen lake, a
// giant tree, candy canes, string lights, ice spires on the dunes, and snowmen that only move while nobody looks at them.
internal static partial class NorthPoleWorkshop
{
    private const float HutRing = 200f, CaneRing = 150f, LakeRadius = 28f;
    private const float SnowmanStop = 25f, SnowmanLeash = 90f, SnowmanSpeed = 2.4f, DoorSwing = 100f;
    private static readonly float[] HutBearings = { -110f, -60f, -15f, 30f, 75f, 120f };
    private static readonly string[] HutNames = { "WRAPPING", "COAL", "NAUGHTY LIST", "TOY DEPT", "CANDY", "REINDEER FEED" };
    private static readonly Vector3[] TowerSites = { new Vector3(-45f, 0f, 48f), new Vector3(45f, 0f, 48f), new Vector3(0f, 0f, 268f) };
    private static readonly Vector3 StableSite = new Vector3(110f, 0f, 90f), LakeSite = new Vector3(-110f, 0f, 125f);
    private static readonly Vector3 GiantTreeSite = new Vector3(0f, 0f, 190f);

    private sealed class Hut
    {
        internal Transform Door;
        internal Light Glow;
        internal Vector3 Out, Facing;
        internal float Yaw, OpenUntil, Swing;
    }

    private sealed class Searchlight
    {
        internal Transform Head, Beam;
        internal Light Lamp;
        internal float Yaw, Rate, Phase;
    }

    private const float SpotIntensity = 1600f;
    private static Vector3? spotTarget;

    // The searchlights leave their sweep to hold a point (root-local), or go back to sweeping with null: Santa when he is up.
    internal static void Spotlight(Vector3? world) =>
        spotTarget = world.HasValue && root != null ? root.InverseTransformPoint(world.Value) : (Vector3?)null;

    private sealed class Snowman
    {
        internal Transform Body;
        internal Vector3 Home;
    }

    private sealed class Grazer
    {
        internal ArtPlayer Player;
        internal ArtClip Clip;
        internal float Rate, Phase;
    }

    private static readonly List<Hut> huts = new List<Hut>();
    private static readonly List<Searchlight> searchlights = new List<Searchlight>();
    private static readonly List<Snowman> snowmen = new List<Snowman>();
    private static readonly List<Grazer> grazers = new List<Grazer>();
    private static readonly List<(Vector2 At, float Radius)> keepOut = new List<(Vector2, float)>();

    internal static int HutCount => huts.Count;

    // Where elves step out of hut i (on the snow, a little in front of its door) and the way they face.
    internal static Vector3 HutDoor(int i) => root != null ? root.TransformPoint(huts[i].Out) : Vector3.zero;

    internal static Vector3 HutFacing(int i) => root != null ? root.TransformDirection(huts[i].Facing) : Vector3.forward;

    // Swings hut i's door open with the warm light behind it; it shuts by itself `seconds` later.
    internal static void OpenHut(int i, float now, float seconds)
    {
        if (i < 0 || i >= huts.Count) return;
        huts[i].OpenUntil = Mathf.Max(huts[i].OpenUntil, now + seconds);
    }

    private static void ClearYard()
    {
        huts.Clear();
        searchlights.Clear();
        snowmen.Clear();
        grazers.Clear();
        keepOut.Clear();
        spotTarget = null;
        beamMesh = null; // destroyed with the rest of `owned`
    }

    private static bool KeptOut(Vector3 at, float margin)
    {
        foreach ((Vector2 c, float r) in keepOut)
            if (new Vector2(at.x - c.x, at.z - c.y).sqrMagnitude < (r + margin) * (r + margin)) return true;
        return false;
    }

    private static void Keep(Vector3 at, float radius) => keepOut.Add((new Vector2(at.x, at.z), radius));

    // ---------------------------------------------------------------- building

    private static void BuildGrounds(Batch b)
    {
        Material packed = ChristmasArt.Plain("packed-snow", new Color(.7f, .75f, .83f), .55f);
        float pathEnd = NorthPole.ArenaCenter.z - 7f, pathStart = Front + 2f;
        b.Box(new Vector3(0f, .02f, (pathStart + pathEnd) * .5f), new Vector3(7f, .04f, pathEnd - pathStart), packed);

        BuildMarker(b);
        for (int i = 0; i < HutBearings.Length; i++)
        {
            float a = HutBearings[i] * Mathf.Deg2Rad;
            BuildHut(b, NorthPole.ArenaCenter + new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * HutRing, HutNames[i]);
        }
        foreach (Vector3 site in TowerSites) BuildTower(b, site);
        BuildStable(b, StableSite);
        BuildLake(b, LakeSite);
        BuildGiantTree(b, GiantTreeSite, 3.2f);
        BuildCanes(b);
        BuildStringLights(b);
        BuildSpires(b);
        BuildLanes(b);
        BuildDrifts(b);
        BuildSnowmen();
    }

    // A piece of a structure turned by `yaw` about its site; offset and euler are in the structure's own frame.
    private static void Part(Batch b, Shape shape, Vector3 site, float yaw, Vector3 offset, Vector3 size, Material material, Vector3 euler = default)
    {
        Quaternion turn = Quaternion.Euler(0f, yaw, 0f);
        b.Add(shape, site + turn * offset, size, material, (turn * Quaternion.Euler(euler)).eulerAngles);
    }

    private static float Facing(Vector3 from, Vector3 to) => Mathf.Atan2(to.x - from.x, to.z - from.z) * Mathf.Rad2Deg;

    private static BoxCollider TurnedSolid(Vector3 site, float yaw, Vector3 offset, Vector3 size)
    {
        BoxCollider box = Solid(site + Quaternion.Euler(0f, yaw, 0f) * offset, size);
        box.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
        return box;
    }

    // The striped pole with its gold ball and sign, in the middle of the arena.
    private static void BuildMarker(Batch b)
    {
        Vector3 c = NorthPole.ArenaCenter;
        c.y = NorthPole.SnowHeight(c.x, c.z);
        b.Add(Shapes.Ball, c, new Vector3(4f, 1.2f, 4f), Mats.Snow);
        for (int k = 0; k < 14; k++)
            b.Add(Shapes.Drum, c + Vector3.up * (.25f + k * .5f), new Vector3(.55f, .25f, .55f), (k & 1) == 0 ? Mats.CaneRed : Mats.Trim);
        b.Add(Shapes.Drum, c + Vector3.up * 7.1f, new Vector3(.8f, .06f, .8f), Mats.Gold);
        b.Add(Shapes.Ball, c + Vector3.up * 7.75f, Vector3.one * 1.3f, Mats.BulbGold);
        Lamp(c + Vector3.up * 7.75f, 28f, 40f, new Color(1f, .78f, .35f));
        b.Box(c + new Vector3(0f, 3.4f, -.36f), new Vector3(3f, .7f, .08f), Mats.Board);
        b.Box(c + new Vector3(0f, 3.4f, -.3f), new Vector3(3.2f, .9f, .05f), Mats.Gold);
        Sign("NORTH POLE", c + new Vector3(0f, 3.4f, -.42f), 0f, .5f, new Color(1f, .9f, .7f), 3f);
        Solid(c + Vector3.up * 3.6f, new Vector3(.9f, 7.2f, .9f));
        Keep(c, 7f);
    }

    // A log hut with its door to the arena, warm windows, bulbs on the eaves and a name over the door.
    private static void BuildHut(Batch b, Vector3 site, string name)
    {
        site.y = NorthPole.SnowHeight(site.x, site.z);
        float yaw = Facing(site, NorthPole.ArenaCenter);
        void P(Shape s, Vector3 o, Vector3 size, Material m, Vector3 e = default) => Part(b, s, site, yaw, o, size, m, e);

        P(Shapes.Cube, new Vector3(0f, .15f, 0f), new Vector3(6.6f, .3f, 5.6f), Mats.Timber);
        P(Shapes.Cube, new Vector3(0f, 1.8f, 0f), new Vector3(6f, 3f, 5f), Mats.Barn);
        for (int sx = -1; sx <= 1; sx += 2)
            for (int sz = -1; sz <= 1; sz += 2)
                P(Shapes.Cube, new Vector3(sx * 3f, 1.8f, sz * 2.5f), new Vector3(.34f, 3.1f, .34f), Mats.Trim);
        P(Shapes.Gable, new Vector3(0f, 3.3f, 2.5f), new Vector3(6.2f, 2.4f, .2f), Mats.Barn);
        P(Shapes.Gable, new Vector3(0f, 3.3f, -2.5f), new Vector3(6.2f, 2.4f, .2f), Mats.Barn);
        for (int s = -1; s <= 1; s += 2)
        {
            P(Shapes.Cube, new Vector3(s * 1.55f, 4.6f, 0f), new Vector3(4.4f, .22f, 6f), Mats.Roof, new Vector3(0f, 0f, -s * 37.7f));
            P(Shapes.Cube, new Vector3(s * 1.5f, 4.76f, 0f), new Vector3(4.1f, .16f, 5.8f), Mats.Snow, new Vector3(0f, 0f, -s * 37.7f));
            P(Shapes.Cube, new Vector3(s * 2.05f, 1.95f, 2.52f), new Vector3(1f, .85f, .04f), Mats.WindowWarm);
            P(Shapes.Cube, new Vector3(s * 2.05f, 1.95f, 2.55f), new Vector3(.08f, .85f, .05f), Mats.Trim);
            P(Shapes.Cube, new Vector3(s * 2.05f, 1.95f, 2.55f), new Vector3(1f, .08f, .05f), Mats.Trim);
            P(Shapes.Cube, new Vector3(s * 2.05f, 1.48f, 2.6f), new Vector3(1.2f, .1f, .2f), Mats.Trim);
            P(Shapes.Cube, new Vector3(s * .88f, 1.4f, 2.55f), new Vector3(.14f, 2.3f, .1f), Mats.Trim);
            P(Shapes.Ball, new Vector3(s * 3.3f, .1f, 1.4f), new Vector3(2f, .9f, 1.6f), Mats.Snow);
        }
        P(Shapes.Cube, new Vector3(0f, 2.6f, 2.55f), new Vector3(1.9f, .14f, .1f), Mats.Trim);
        P(Shapes.Cube, new Vector3(0f, 1.4f, 2.51f), new Vector3(1.5f, 2.1f, .04f), ChristmasArt.Glow("hut-inside", new Color(1f, .62f, .3f)));
        P(Shapes.Cube, new Vector3(1.7f, 5.3f, -1.2f), new Vector3(.7f, 1.6f, .7f), Mats.Brick);
        P(Shapes.Cube, new Vector3(1.7f, 6.15f, -1.2f), new Vector3(.9f, .12f, .9f), Mats.Snow);
        P(Shapes.Cube, new Vector3(1.35f, 2.55f, 2.7f), new Vector3(.08f, .3f, .3f), Mats.Iron);
        P(Shapes.Ball, new Vector3(1.35f, 2.35f, 2.85f), Vector3.one * .22f, Mats.BulbWarm);
        Material[] bulbs = { Mats.BulbRed, Mats.BulbGreen, Mats.BulbGold };
        for (int s = -1; s <= 1; s += 2)
            for (int k = 0; k <= 8; k++)
            {
                float t = k / 8f;
                P(Shapes.Ball, new Vector3(s * 3.25f * (1f - t), 3.15f + t * 2.45f, 2.95f), Vector3.one * .26f, bulbs[(k + (s > 0 ? 1 : 0)) % 3]);
            }
        P(Shapes.Cube, new Vector3(0f, 2.95f, 2.58f), new Vector3(2.6f, .5f, .06f), Mats.Board);
        Quaternion turn = Quaternion.Euler(0f, yaw, 0f);
        Sign(name, site + turn * new Vector3(0f, 2.95f, 2.63f), yaw + 180f, .3f, new Color(1f, .88f, .7f), 2.5f);
        TurnedSolid(site, yaw, new Vector3(0f, 1.8f, 0f), new Vector3(6.6f, 3.6f, 5.6f));

        // The door turns on its left hinge; the light behind it spills onto the snow while it is open.
        var hinge = new GameObject("Hut Door");
        hinge.transform.SetParent(root, false);
        hinge.transform.localPosition = site + turn * new Vector3(-.8f, .3f, 2.56f);
        hinge.transform.localRotation = turn;
        GameObject panel = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Object.Destroy(panel.GetComponent<Collider>());
        panel.transform.SetParent(hinge.transform, false);
        panel.transform.localPosition = new Vector3(.8f, 1.1f, .06f);
        panel.transform.localScale = new Vector3(1.6f, 2.2f, .1f);
        MeshRenderer pr = panel.GetComponent<MeshRenderer>();
        pr.sharedMaterial = Mats.Gifts[1];
        pr.shadowCastingMode = ShadowCastingMode.Off;
        Light glow = Lamp(site + turn * new Vector3(0f, 1.8f, 3.4f), 11f, 0f, new Color(1f, .66f, .34f));
        huts.Add(new Hut { Door = hinge.transform, Glow = glow, Yaw = yaw, Out = site + turn * new Vector3(0f, 0f, 2.1f), Facing = turn * Vector3.forward });
        Keep(site, 12f);
    }

    // A timber tower on iron legs with a searchlight sweeping the arena and its beam showing in the cold air.
    private static void BuildTower(Batch b, Vector3 site)
    {
        site.y = NorthPole.SnowHeight(site.x, site.z);
        for (int sx = -1; sx <= 1; sx += 2)
            for (int sz = -1; sz <= 1; sz += 2)
            {
                b.Box(site + new Vector3(sx * 1.7f, 5.6f, sz * 1.7f), new Vector3(.32f, 11.2f, .32f), Mats.Iron);
                b.Box(site + new Vector3(sx * 2.1f, 12.6f, sz * 2.1f), new Vector3(.14f, 2.6f, .14f), Mats.Timber);
            }
        foreach (float y in new[] { 3.6f, 7.6f })
            for (int s = -1; s <= 1; s += 2)
            {
                b.Box(site + new Vector3(0f, y, s * 1.7f), new Vector3(3.4f, .18f, .18f), Mats.Iron);
                b.Box(site + new Vector3(s * 1.7f, y, 0f), new Vector3(.18f, .18f, 3.4f), Mats.Iron);
            }
        b.Box(site + new Vector3(0f, 11.2f, 0f), new Vector3(4.8f, .3f, 4.8f), Mats.Timber);
        for (int s = -1; s <= 1; s += 2)
        {
            b.Box(site + new Vector3(0f, 12.2f, s * 2.3f), new Vector3(4.8f, .1f, .1f), Mats.Timber);
            b.Box(site + new Vector3(s * 2.3f, 12.2f, 0f), new Vector3(.1f, .1f, 4.8f), Mats.Timber);
        }
        b.Add(Shapes.Spike, site + new Vector3(0f, 14.6f, 0f), new Vector3(6.2f, 1.6f, 6.2f), Mats.Roof);
        b.Add(Shapes.Spike, site + new Vector3(0f, 14.85f, 0f), new Vector3(4.4f, 1.1f, 4.4f), Mats.Snow);
        for (int s = -1; s <= 1; s += 2) b.Box(site + new Vector3(s * .35f, 5.6f, -1.95f), new Vector3(.08f, 11.2f, .08f), Mats.Timber);
        for (float y = .4f; y < 11f; y += .45f) b.Box(site + new Vector3(0f, y, -1.95f), new Vector3(.7f, .06f, .06f), Mats.Timber);
        Solid(site + Vector3.up * 5.6f, new Vector3(3.8f, 11.2f, 3.8f));

        var head = new GameObject("Searchlight");
        head.transform.SetParent(root, false);
        head.transform.localPosition = site + Vector3.up * 12.9f;
        GameObject housing = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        Object.Destroy(housing.GetComponent<Collider>());
        housing.transform.SetParent(head.transform, false);
        housing.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        housing.transform.localScale = new Vector3(.9f, .5f, .9f);
        housing.GetComponent<MeshRenderer>().sharedMaterial = Mats.Iron;
        GameObject lens = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Object.Destroy(lens.GetComponent<Collider>());
        lens.transform.SetParent(head.transform, false);
        lens.transform.localPosition = new Vector3(0f, 0f, .42f);
        lens.transform.localScale = new Vector3(.8f, .8f, .3f);
        lens.GetComponent<MeshRenderer>().sharedMaterial = ChristmasArt.Glow("searchlight", new Color(1f, .96f, .85f));
        var lamp = new GameObject("Searchlight Lamp");
        lamp.transform.SetParent(head.transform, false);
        lamp.transform.localPosition = new Vector3(0f, 0f, .6f);
        Light spot = lamp.AddComponent<Light>();
        spot.type = LightType.Spot;
        spot.range = 160f;
        spot.spotAngle = 16f;
        spot.innerSpotAngle = 9f;
        spot.intensity = SpotIntensity;
        spot.color = new Color(1f, .95f, .85f);
        spot.shadows = LightShadows.None;
        var beam = new GameObject("Searchlight Beam", typeof(MeshFilter), typeof(MeshRenderer));
        beam.transform.SetParent(head.transform, false);
        beam.transform.localPosition = new Vector3(0f, 0f, .5f);
        beam.GetComponent<MeshFilter>().sharedMesh = BeamMesh();
        MeshRenderer br = beam.GetComponent<MeshRenderer>();
        br.sharedMaterial = ChristmasArt.Haze("searchlight-beam", new Color(1f, .96f, .86f, .05f));
        br.shadowCastingMode = ShadowCastingMode.Off;
        br.receiveShadows = false;
        searchlights.Add(new Searchlight
        {
            Head = head.transform,
            Beam = beam.transform,
            Lamp = spot,
            Yaw = Facing(site, NorthPole.ArenaCenter),
            Rate = .3f + searchlights.Count * .07f,
            Phase = searchlights.Count * 2.1f
        });
        Keep(site, 8f);
    }

    private static Mesh beamMesh;

    // An open cone along +z from its apex: 8 degrees half-angle, 30 m (it ends in the snow below the tower).
    private static Mesh BeamMesh()
    {
        if (beamMesh != null) return beamMesh;
        const int sides = 16;
        const float length = 30f;
        float r = length * Mathf.Tan(8f * Mathf.Deg2Rad);
        var v = new Vector3[sides + 1];
        var c = new Color[sides + 1];
        var t = new int[sides * 3];
        v[0] = Vector3.zero;
        c[0] = Color.white;
        for (int i = 0; i < sides; i++)
        {
            float a = i * Mathf.PI * 2f / sides;
            v[i + 1] = new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, length);
            c[i + 1] = new Color(1f, 1f, 1f, 0f); // fades out along its length instead of ending in a hard edge
            t[i * 3] = 0;
            t[i * 3 + 1] = 1 + i;
            t[i * 3 + 2] = 1 + (i + 1) % sides;
        }
        beamMesh = Own(new Mesh { name = "Searchlight Beam", vertices = v, colors = c, triangles = t });
        beamMesh.RecalculateNormals();
        beamMesh.RecalculateBounds();
        return beamMesh;
    }

    // An open shed with hay, a trough and four of Santa's reindeer standing about, a paddock fence in front.
    private static void BuildStable(Batch b, Vector3 site)
    {
        site.y = NorthPole.SnowHeight(site.x, site.z);
        float yaw = Facing(site, NorthPole.ArenaCenter);
        void P(Shape s, Vector3 o, Vector3 size, Material m, Vector3 e = default) => Part(b, s, site, yaw, o, size, m, e);
        Material hay = ChristmasArt.Plain("hay", new Color(.74f, .6f, .3f), .05f);

        P(Shapes.Cube, new Vector3(0f, 1.7f, -2.2f), new Vector3(12f, 3.4f, .3f), Mats.Barn);
        for (int s = -1; s <= 1; s += 2) P(Shapes.Cube, new Vector3(s * 6f, 1.7f, 0f), new Vector3(.3f, 3.4f, 4.7f), Mats.Barn);
        P(Shapes.Cube, new Vector3(0f, 3.75f, -.1f), new Vector3(12.8f, .25f, 5.6f), Mats.Roof, new Vector3(-10f, 0f, 0f));
        P(Shapes.Cube, new Vector3(0f, 3.92f, -.1f), new Vector3(12.4f, .14f, 5.2f), Mats.Snow, new Vector3(-10f, 0f, 0f));
        foreach (float x in new[] { -6f, -2f, 2f, 6f }) P(Shapes.Cube, new Vector3(x, 1.85f, 2.3f), new Vector3(.25f, 3.7f, .25f), Mats.Timber);
        P(Shapes.Cube, new Vector3(-4.6f, .35f, -1.5f), new Vector3(1.3f, .7f, .9f), hay);
        P(Shapes.Cube, new Vector3(-4.6f, 1.05f, -1.6f), new Vector3(1.2f, .7f, .85f), hay, new Vector3(0f, 10f, 0f));
        P(Shapes.Cube, new Vector3(4.7f, .35f, -1.4f), new Vector3(1.3f, .7f, .9f), hay, new Vector3(0f, -6f, 0f));
        P(Shapes.Cube, new Vector3(0f, .4f, 1.6f), new Vector3(3.2f, .5f, .6f), Mats.Timber);
        P(Shapes.Cube, new Vector3(0f, .66f, 1.6f), new Vector3(3f, .1f, .45f), hay);
        for (float x = -6.5f; x <= 6.6f; x += 2.6f)
            P(Shapes.Cube, new Vector3(x, .7f, 8.5f), new Vector3(.18f, 1.4f, .18f), Mats.Timber);
        for (float z = 3.5f; z <= 8.6f; z += 2.5f)
            for (int s = -1; s <= 1; s += 2)
                P(Shapes.Cube, new Vector3(s * 6.5f, .7f, z), new Vector3(.18f, 1.4f, .18f), Mats.Timber);
        foreach (float y in new[] { .65f, 1.2f })
        {
            P(Shapes.Cube, new Vector3(0f, y, 8.5f), new Vector3(13f, .1f, .1f), Mats.Timber);
            for (int s = -1; s <= 1; s += 2) P(Shapes.Cube, new Vector3(s * 6.5f, y, 6f), new Vector3(.1f, .1f, 5f), Mats.Timber);
        }
        P(Shapes.Cube, new Vector3(0f, 3.25f, 2.42f), new Vector3(3.4f, .55f, .06f), Mats.Board);
        Quaternion turn = Quaternion.Euler(0f, yaw, 0f);
        Sign("REINDEER", site + turn * new Vector3(0f, 3.25f, 2.48f), yaw + 180f, .36f, new Color(1f, .88f, .7f), 3.2f);
        P(Shapes.Ball, new Vector3(0f, 3f, 1.9f), Vector3.one * .3f, Mats.BulbWarm);
        Lamp(site + turn * new Vector3(0f, 2.8f, 2.2f), 14f, 16f, new Color(1f, .72f, .42f));
        TurnedSolid(site, yaw, new Vector3(0f, 1.7f, -.1f), new Vector3(12.6f, 3.4f, 4.8f));

        ArtModel deer = ChristmasArt.Model(ChristmasArt.Reindeer);
        ArtClip idle = deer.Clip("idle");
        (Vector3 At, float Yaw)[] stalls = { (new Vector3(-3.6f, 0f, .4f), 15f), (new Vector3(-1.2f, 0f, 1.1f), -8f), (new Vector3(1.4f, 0f, .2f), 160f), (new Vector3(3.8f, 0f, 4.8f), -35f) };
        var rng = new System.Random(1225);
        foreach ((Vector3 at, float turnBy) in stalls)
        {
            var go = new GameObject("Stable Reindeer");
            go.transform.SetParent(root, false);
            go.transform.localPosition = site + turn * at;
            go.transform.localRotation = Quaternion.Euler(0f, yaw + turnBy, 0f);
            grazers.Add(new Grazer
            {
                Player = ChristmasArt.Dress(go, deer, shadows: true),
                Clip = idle,
                Rate = .85f + (float)rng.NextDouble() * .3f,
                Phase = (float)rng.NextDouble() * 9f
            });
        }
        Keep(site, 16f);
    }

    // A frozen lake with a ragged shore, snow banked around it and a warning nobody heeds.
    private static void BuildLake(Batch b, Vector3 site)
    {
        const int sides = 64;
        var v = new Vector3[sides + 1];
        var uv = new Vector2[sides + 1];
        var t = new int[sides * 3];
        var shore = new float[sides];
        v[0] = new Vector3(site.x, .06f, site.z);
        uv[0] = new Vector2(site.x, site.z) * .05f;
        for (int i = 0; i < sides; i++)
        {
            float a = i * Mathf.PI * 2f / sides;
            shore[i] = LakeRadius * (.82f + .3f * Mathf.PerlinNoise(Mathf.Cos(a) * 1.4f + 5f, Mathf.Sin(a) * 1.4f + 9f));
            v[i + 1] = new Vector3(site.x + Mathf.Cos(a) * shore[i], .06f, site.z + Mathf.Sin(a) * shore[i]);
            uv[i + 1] = new Vector2(v[i + 1].x, v[i + 1].z) * .05f;
            t[i * 3] = 0;
            t[i * 3 + 1] = 1 + (i + 1) % sides;
            t[i * 3 + 2] = 1 + i;
        }
        Mesh mesh = Own(new Mesh { name = "Frozen Lake", vertices = v, uv = uv, triangles = t });
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        var go = new GameObject("Frozen Lake", typeof(MeshFilter), typeof(MeshRenderer));
        go.transform.SetParent(root, false);
        go.GetComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer r = go.GetComponent<MeshRenderer>();
        r.sharedMaterial = Mats.Ice;
        r.shadowCastingMode = ShadowCastingMode.Off;

        var rng = new System.Random(31);
        for (int i = 0; i < sides; i += 4)
        {
            float a = i * Mathf.PI * 2f / sides;
            Vector3 at = site + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (shore[i] + 1.5f);
            at.y = -.25f;
            b.Add(Shapes.Ball, at, new Vector3(3.5f + (float)rng.NextDouble() * 3f, 1f + (float)rng.NextDouble() * .9f, 3f + (float)rng.NextDouble() * 2f),
                Mats.Snow, new Vector3(0f, a * -Mathf.Rad2Deg, 0f));
        }
        Vector3 post = site + (NorthPole.ArenaCenter - site).normalized * (LakeRadius + 3f);
        post.y = 0f;
        float yaw = Facing(post, NorthPole.ArenaCenter);
        b.Box(post + Vector3.up * .9f, new Vector3(.14f, 1.8f, .14f), Mats.Timber);
        Part(b, Shapes.Cube, post, yaw, new Vector3(0f, 1.6f, .1f), new Vector3(1.6f, .5f, .05f), Mats.Paper, new Vector3(0f, 0f, 6f));
        Sign("THIN ICE", post + Quaternion.Euler(0f, yaw, 0f) * new Vector3(0f, 1.6f, .14f), yaw + 180f, .3f, new Color(.5f, .05f, .05f), 1.5f);
        Keep(site, LakeRadius + 6f);
    }

    // The big tree beyond the pole: tiers of snowy boughs, a spiral of lights, baubles, a star that lights the snow.
    private static void BuildGiantTree(Batch b, Vector3 at, float scale)
    {
        at.y = NorthPole.SnowHeight(at.x, at.z);
        b.Add(Shapes.Drum, at + new Vector3(0f, .8f, 0f) * scale, new Vector3(.7f, .8f, .7f) * scale, Mats.Trunk);
        for (int i = 0; i < 4; i++)
        {
            float w = (5.4f - i * 1.15f) * scale, y = (1.4f + i * 1.7f) * scale;
            b.Add(Shapes.Cone, at + new Vector3(0f, y + 1.4f * scale, 0f), new Vector3(w, 2.8f * scale, w), Mats.Needles);
            b.Add(Shapes.Cone, at + new Vector3(0f, y + 2.25f * scale, 0f), new Vector3(w * .42f, 1.1f * scale, w * .42f), Mats.Snow);
        }
        // The lights wind three times round the boughs, a little outside the cone at each height.
        Material[] bulbs = { Mats.BulbRed, Mats.BulbGold, Mats.BulbGreen, Mats.BulbWarm };
        const int lights = 180;
        float bottom = 1.6f * scale, top = 8.8f * scale;
        for (int i = 0; i < lights; i++)
        {
            float h = i / (float)lights, y = Mathf.Lerp(bottom, top, h), a = h * Mathf.PI * 2f * 3f;
            float r = Mathf.Lerp(2.6f, .25f, h) * scale + .3f;
            b.Add(Shapes.Ball, at + new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r), Vector3.one * .42f, bulbs[i % bulbs.Length]);
        }
        Material[] baubles = { Mats.CaneRed, Mats.Gold, Mats.Gifts[1], Mats.Gifts[3] };
        var rng = new System.Random(2412);
        for (int i = 0; i < 34; i++)
        {
            float h = (float)rng.NextDouble(), y = Mathf.Lerp(bottom, top - scale, h), a = (float)rng.NextDouble() * Mathf.PI * 2f;
            float r = Mathf.Lerp(2.4f, .5f, h) * scale;
            b.Add(Shapes.Ball, at + new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r), Vector3.one * (.7f + (float)rng.NextDouble() * .5f), baubles[i % baubles.Length]);
        }
        Vector3 star = at + Vector3.up * 9.7f * scale;
        b.Add(Shapes.Ball, star, Vector3.one * 2.4f, Mats.Star);
        for (int k = 0; k < 5; k++)
            b.Add(Shapes.Spike, star + Quaternion.Euler(0f, 0f, k * 72f) * Vector3.up * 1.5f, new Vector3(.8f, 1.6f, .5f), Mats.Star, new Vector3(0f, 0f, k * 72f));
        Lamp(star, 60f, 160f, new Color(1f, .82f, .45f));
        for (int i = 0; i < 10; i++)
        {
            float a = (float)rng.NextDouble() * Mathf.PI * 2f, r = 3.2f + (float)rng.NextDouble() * 3.5f, size = 1f + (float)rng.NextDouble() * 1.2f;
            Present(b, at + new Vector3(Mathf.Cos(a) * r, size * .5f, Mathf.Sin(a) * r), size, (float)rng.NextDouble() * 90f, i % Mats.Gifts.Length);
        }
        Solid(at + Vector3.up * 6f, new Vector3(4f, 12f, 4f));
        Keep(at, 20f);
    }

    // Candy canes as tall as the huts, hooked over, ringing the arena (no colliders: elves and the mech pass between them).
    private static void BuildCanes(Batch b)
    {
        for (int k = 0; k < 8; k++)
        {
            float bearing = (22.5f + k * 45f) * Mathf.Deg2Rad;
            Vector3 at = NorthPole.ArenaCenter + new Vector3(Mathf.Sin(bearing), 0f, Mathf.Cos(bearing)) * CaneRing;
            if (Mathf.Abs(at.x) < 30f && at.z < Front + 40f) continue;
            at.y = NorthPole.SnowHeight(at.x, at.z);
            Vector3 hook = Quaternion.Euler(0f, k * 67f, 0f) * Vector3.forward;
            int segment = 0;
            for (; segment < 16; segment++)
                b.Add(Shapes.Drum, at + Vector3.up * (.3f + segment * .6f), new Vector3(.55f, .3f, .55f), (segment & 1) == 0 ? Mats.CaneRed : Mats.Trim);
            Vector3 top = at + Vector3.up * 9.6f;
            for (int j = 0; j <= 7; j++, segment++)
            {
                float phi = Mathf.PI - j * Mathf.PI / 6f;
                Vector3 p = top + hook * (1.3f + 1.3f * Mathf.Cos(phi)) + Vector3.up * (1.3f * Mathf.Sin(phi));
                Vector3 tangent = hook * -Mathf.Sin(phi) + Vector3.up * Mathf.Cos(phi);
                b.Add(Shapes.Drum, p, new Vector3(.55f, .3f, .55f), (segment & 1) == 0 ? Mats.CaneRed : Mats.Trim,
                    Quaternion.FromToRotation(Vector3.up, -tangent).eulerAngles);
            }
            Keep(at, 4f);
        }
    }

    // Bulbs on sagging wires between the six arena lamp posts.
    private static void BuildStringLights(Batch b)
    {
        Material[] bulbs = { Mats.BulbRed, Mats.BulbGreen, Mats.BulbGold };
        var posts = new Vector3[6];
        for (int i = 0; i < 6; i++)
        {
            float a = i * 60f * Mathf.Deg2Rad; // as the lamp posts stand
            Vector3 p = NorthPole.ArenaCenter + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 85f;
            p.y = NorthPole.SnowHeight(p.x, p.z) + 9.4f;
            posts[i] = p;
        }
        const int n = 26;
        for (int i = 0; i < 6; i++)
        {
            if (i == 4) continue; // the way out of the hall stays open
            Vector3 a = posts[i], c = posts[(i + 1) % 6];
            Vector3 last = a;
            for (int k = 1; k <= n; k++)
            {
                float t = k / (float)n;
                Vector3 p = Vector3.Lerp(a, c, t) + Vector3.down * (2.6f * 4f * t * (1f - t));
                Vector3 span = p - last;
                b.Box((p + last) * .5f, new Vector3(.04f, .04f, span.magnitude), Mats.Iron, Quaternion.LookRotation(span, Vector3.up).eulerAngles);
                if (k < n) b.Add(Shapes.Ball, p + Vector3.down * .18f, Vector3.one * .34f, bulbs[(i + k) % 3]);
                last = p;
            }
        }
    }

    // Trodden lanes from the pole to every hut and the stable: low banks of thrown-up snow on either side.
    private static void BuildLanes(Batch b)
    {
        var rng = new System.Random(77);
        for (int i = 0; i <= huts.Count; i++)
        {
            Vector3 from = NorthPole.ArenaCenter, to = i < huts.Count ? huts[i].Out : StableSite;
            Vector3 along = to - from;
            along.y = 0f;
            float length = along.magnitude;
            along /= length;
            Vector3 side = new Vector3(along.z, 0f, -along.x);
            for (float d = 12f; d < length - 10f; d += 3.4f)
                for (int s = -1; s <= 1; s += 2)
                {
                    if (rng.NextDouble() < .18) continue;
                    Vector3 at = from + along * (d + (float)rng.NextDouble() * 1.5f) + side * (s * (2.3f + (float)rng.NextDouble() * .5f));
                    at.y = NorthPole.SnowHeight(at.x, at.z);
                    Mound(b, rng, at, 3f + (float)rng.NextDouble() * 2.5f, .35f + (float)rng.NextDouble() * .3f, 1.3f, Mathf.Atan2(along.x, along.z) * Mathf.Rad2Deg);
                }
        }
    }

    // Wind-laid drifts, all lying the way the wind blows, so the open snow is not a flat sheet.
    private static void BuildDrifts(Batch b)
    {
        var rng = new System.Random(505);
        for (int i = 0; i < 150; i++)
        {
            float a = (float)rng.NextDouble() * Mathf.PI * 2f, r = 25f + 270f * Mathf.Sqrt((float)rng.NextDouble());
            Vector3 at = NorthPole.ArenaCenter + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r;
            if (KeptOut(at, 5f) || Mathf.Abs(at.x) < HalfWidth + 14f && at.z > Back - 14f && at.z < Front + 40f) continue;
            at.y = NorthPole.SnowHeight(at.x, at.z);
            float length = 8f + (float)rng.NextDouble() * 16f;
            Mound(b, rng, at, length, .5f + length * .035f, length * .35f, 68f);
        }
    }

    // A bank of snow sunk to its shoulders: length along yaw, height above the ground (no collider: feet and mech wade it).
    private static void Mound(Batch b, System.Random rng, Vector3 at, float length, float height, float width, float yaw) =>
        b.Add(Shapes.Ball, at - Vector3.up * height * .4f, new Vector3(width, height * 2.8f, length), Mats.Snow,
            new Vector3(0f, yaw + ((float)rng.NextDouble() - .5f) * 16f, 0f));

    // The treeline: a dark belt of snow-laden firs behind the huts that closes the arena in.
    private static void BuildForest(Batch b)
    {
        var rng = new System.Random(3112);
        for (int i = 0; i < 520; i++)
        {
            float a = (float)rng.NextDouble() * Mathf.PI * 2f, r = 222f + 120f * (float)rng.NextDouble();
            Vector3 at = NorthPole.ArenaCenter + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r;
            // Clearings, so it reads as woods and not as a hedge.
            if (Mathf.PerlinNoise(at.x * .017f + 31f, at.z * .017f + 57f) < .42f || KeptOut(at, 5f)) continue;
            if (Mathf.Abs(at.x) < HalfWidth + 12f && at.z > Back - 12f && at.z < Front) continue;
            at.y = NorthPole.SnowHeight(at.x, at.z) - .4f;
            float scale = 1.3f + (float)rng.NextDouble() * 1.7f;
            b.Add(Shapes.Spike, at + Vector3.up * scale, new Vector3(.8f, 2f, .8f) * scale, Mats.Trunk);
            for (int k = 0; k < 3; k++)
            {
                float w = (4.6f - k * 1.25f) * scale, y = (2.6f + k * 2f) * scale;
                Vector3 turn = new Vector3(0f, (float)rng.NextDouble() * 60f, 0f);
                b.Add(Shapes.Spike, at + Vector3.up * y, new Vector3(w, 3.2f * scale, w), Mats.Needles, turn);
                b.Add(Shapes.Spike, at + Vector3.up * (y + .5f * scale), new Vector3(w * .72f, 2.4f * scale, w * .72f), Mats.Snow, turn);
            }
        }
    }

    // Clusters of ice spires out on the dunes, where the snowfield climbs toward the rim.
    private static void BuildSpires(Batch b)
    {
        var rng = new System.Random(4242);
        for (int c = 0; c < 14; c++)
        {
            float a = (float)rng.NextDouble() * Mathf.PI * 2f, r = 420f + (float)rng.NextDouble() * 280f;
            Vector3 centre = new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
            int count = 3 + rng.Next(3);
            for (int s = 0; s < count; s++)
            {
                Vector3 at = centre + new Vector3((float)rng.NextDouble() - .5f, 0f, (float)rng.NextDouble() - .5f) * 14f;
                at.y = NorthPole.SnowHeight(at.x, at.z) - 1.5f;
                float h = 10f + (float)rng.NextDouble() * 18f, w = 3f + (float)rng.NextDouble() * 4f;
                Vector3 tilt = new Vector3(((float)rng.NextDouble() - .5f) * 24f, (float)rng.NextDouble() * 360f, ((float)rng.NextDouble() - .5f) * 24f);
                b.Add(Shapes.Spike, at + Quaternion.Euler(tilt) * Vector3.up * (h * .5f), new Vector3(w, h, w), Mats.Ice, tilt);
            }
        }
    }

    // Eight snowmen with red eyes; they turn and creep closer only while off screen, never nearer than SnowmanStop.
    private static void BuildSnowmen()
    {
        var b = new Batch();
        Material eyes = ChristmasArt.Glow("snowman-eyes", new Color(1f, .08f, .04f));
        Material carrot = ChristmasArt.Plain("carrot", new Color(.9f, .38f, .05f), .2f);
        b.Add(Shapes.Ball, new Vector3(0f, .65f, 0f), new Vector3(1.6f, 1.4f, 1.6f), Mats.Snow);
        b.Add(Shapes.Ball, new Vector3(0f, 1.75f, 0f), Vector3.one * 1.15f, Mats.Snow);
        b.Add(Shapes.Ball, new Vector3(0f, 2.6f, 0f), Vector3.one * .8f, Mats.Snow);
        b.Add(Shapes.Drum, new Vector3(0f, 2.22f, 0f), new Vector3(.95f, .08f, .95f), Mats.CaneRed);
        for (int s = -1; s <= 1; s += 2)
        {
            b.Add(Shapes.Ball, new Vector3(s * .15f, 2.7f, .34f), Vector3.one * .12f, eyes);
            b.Box(new Vector3(s * 1f, 1.9f, 0f), new Vector3(1.2f, .07f, .07f), Mats.Trunk, new Vector3(0f, 0f, s * -25f));
        }
        for (int k = -2; k <= 2; k++) b.Add(Shapes.Ball, new Vector3(k * .08f, 2.43f - Mathf.Abs(k) * .03f + .03f, .37f), Vector3.one * .07f, Mats.Coal);
        b.Add(Shapes.Spike, new Vector3(0f, 2.58f, .55f), new Vector3(.1f, .45f, .1f), carrot, new Vector3(90f, 0f, 0f));
        b.Add(Shapes.Drum, new Vector3(0f, 3.12f, 0f), new Vector3(.52f, .3f, .52f), Mats.Coal);
        b.Add(Shapes.Drum, new Vector3(0f, 2.86f, 0f), new Vector3(.82f, .02f, .82f), Mats.Coal);

        var rng = new System.Random(666);
        GameObject first = null;
        for (int tries = 0; tries < 200 && snowmen.Count < 8; tries++)
        {
            float a = (float)rng.NextDouble() * Mathf.PI * 2f, r = 130f + (float)rng.NextDouble() * 120f;
            Vector3 at = NorthPole.ArenaCenter + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r;
            if (KeptOut(at, 6f) || Mathf.Abs(at.x) < 30f && at.z < Front + 30f) continue;
            at.y = NorthPole.SnowHeight(at.x, at.z) - .1f;
            GameObject go;
            if (first == null)
            {
                go = first = new GameObject("Snowman");
                go.transform.SetParent(root, false);
                b.Build(go.transform);
            }
            else go = Object.Instantiate(first, root, false);
            go.name = "Snowman";
            go.transform.localPosition = at;
            go.transform.localRotation = Quaternion.Euler(0f, Facing(at, Vector3.zero), 0f);
            snowmen.Add(new Snowman { Body = go.transform, Home = at });
        }
    }

    // ---------------------------------------------------------------- moving parts

    private static void YardFrame(float now, float dt)
    {
        foreach (Hut h in huts)
        {
            if (h.Door == null) continue;
            float want = now < h.OpenUntil ? 1f : 0f;
            h.Swing = Mathf.MoveTowards(h.Swing, want, dt * (want > h.Swing ? 2.4f : .8f));
            h.Door.localRotation = Quaternion.Euler(0f, h.Yaw - DoorSwing * Mathf.SmoothStep(0f, 1f, h.Swing), 0f);
            if (h.Glow != null) h.Glow.intensity = 3.5f + 20.5f * h.Swing; // a warm porch light, flooding out while the door is open
        }
        foreach (Searchlight s in searchlights)
        {
            if (s.Head == null) continue;
            Vector3 to = spotTarget.HasValue ? spotTarget.Value - s.Head.localPosition : Vector3.zero;
            bool holding = to.sqrMagnitude > 1f;
            Quaternion want = holding ? Quaternion.LookRotation(to) : Quaternion.Euler(28f, s.Yaw + Mathf.Sin(now * s.Rate + s.Phase) * 65f, 0f);
            s.Head.localRotation = Quaternion.RotateTowards(s.Head.localRotation, want, dt * (holding ? 120f : 45f));
            // Lit from up to ~150 m away the target needs the 1/d² falloff made up; the beam stretches out to it.
            if (s.Lamp != null) s.Lamp.intensity = holding ? Mathf.Clamp(to.sqrMagnitude * 2.5f, SpotIntensity, 60000f) : SpotIntensity;
            if (s.Lamp != null) s.Lamp.range = holding ? Mathf.Max(160f, to.magnitude + 20f) : 160f;
            if (s.Beam != null) s.Beam.localScale = Vector3.one * (holding ? Mathf.Clamp(to.magnitude / 30f, 1f, 4f) : 1f);
        }
        foreach (Grazer g in grazers) g.Player.Play(g.Clip, now * g.Rate + g.Phase);
        CreepSnowmen(dt);
    }

    private static void CreepSnowmen(float dt)
    {
        if (snowmen.Count == 0) return;
        Camera cam = WorldEffectCamera.Main;
        if (cam == null) return;
        Vector3 eye = root.InverseTransformPoint(cam.transform.position);
        foreach (Snowman s in snowmen)
        {
            if (s.Body == null) continue;
            Vector3 vp = cam.WorldToViewportPoint(s.Body.position + Vector3.up * 1.6f);
            if (vp.z > 0f && vp.x > -.15f && vp.x < 1.15f && vp.y > -.15f && vp.y < 1.15f) continue;
            Vector3 at = s.Body.localPosition, to = eye - at;
            to.y = 0f;
            float distance = to.magnitude;
            if (distance < .1f) continue;
            s.Body.localRotation = Quaternion.Euler(0f, Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg, 0f);
            if (distance <= SnowmanStop) continue;
            Vector3 next = at + to / distance * Mathf.Min(SnowmanSpeed * dt, distance - SnowmanStop);
            if (new Vector2(next.x - s.Home.x, next.z - s.Home.z).sqrMagnitude > SnowmanLeash * SnowmanLeash) continue;
            next.y = NorthPole.SnowHeight(next.x, next.z) - .1f;
            s.Body.localPosition = next;
        }
    }
}
