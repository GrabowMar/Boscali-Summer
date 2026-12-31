using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Presentation;

// The Palaglider's shapes and materials: palaglider.mesh and palaglider.bundle (kit aircraft/palaglider/tools: build.py, PalagliderAuthor.cs).
internal static class PalagliderVisuals
{
    private const string Shapes = "BoscaliSummer.Palaglider.palaglider.mesh", Bundle = "BoscaliSummer.Palaglider.palaglider.bundle";
    private const int PilotBoneCount = 16;
    private static readonly List<Object> owned = new List<Object>();

    // Everything one side sews, paints and wears. The last ones are for the way down: the wing's cloth in the colours of the wingsuit
    // and of the small canopy, and the plain colours of their lines, risers and pack.
    internal sealed class Outfit
    {
        internal Material Machine, Cloth, Line, Suit, JumpSuit, JumpCanopy, Pack;
        internal Mesh Pilot;
        internal Color Cords, Risers, Bridle;
    }

    private static readonly Outfit[] outfits = new Outfit[2]; // BDF, PALA

    internal static Outfit Side(int side) => outfits[side == 1 ? 1 : 0];

    internal static Vector3 Seat { get; private set; } // the pilot's pelvis, against the trike

    // build.py's MACHINE and CLOTH rows
    private static readonly VertexAttributeDescriptor[][] Layouts =
    {
        new[]
        {
            new VertexAttributeDescriptor(VertexAttribute.Position),
            new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.SNorm16, 4),
            new VertexAttributeDescriptor(VertexAttribute.Tangent, VertexAttributeFormat.SNorm16, 4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.UNorm16, 2),
        },
        new[]
        {
            new VertexAttributeDescriptor(VertexAttribute.Position),
            new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.SNorm16, 4),
            new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord2, VertexAttributeFormat.SNorm16, 4),
        },
    };
    private static readonly int[] RowBytes = { 32, 64 };
    private static readonly Bounds Swept = new Bounds(new Vector3(0f, 2.2f, -3.2f), new Vector3(13f, 9f, 9.5f)); // wing and lines, from the grass to overhead

    internal sealed class Model
    {
        internal readonly Dictionary<string, Transform> Nodes = new Dictionary<string, Transform>();
        internal readonly Dictionary<string, Vector3> Points = new Dictionary<string, Vector3>();
        internal readonly Dictionary<string, MeshRenderer> Parts = new Dictionary<string, MeshRenderer>();
        internal SkinnedMeshRenderer Pilot;
    }

    // Builds the model under the parent, its origin midway between the hang points.
    internal static Model Build(Transform parent)
    {
        AssetBundle bundle = AssetStore.Bundle(Bundle, 256 * 1024 * 1024);
        if (bundle == null) throw new FileNotFoundException(Bundle);
        Material Load(string name)
        {
            Material m = bundle.LoadAsset<Material>("Palaglider_" + name);
            if (m == null) throw new FileNotFoundException("Palaglider_" + name + " in " + Bundle);
            AssetStore.UseGameShader(m); // the game's own URP/Lit; the glider's shaders stay
            return m;
        }
        Material machine = Load("Machine_BDF"), cloth = Load("Cloth_BDF"), line = Load("Line_BDF"), blur = Load("Blur");
        outfits[0] = Dressed(false, machine, cloth, line);
        outfits[1] = Dressed(true, Load("Machine_PALA"), Load("Cloth_PALA"), Load("Line_PALA"));
        Material suit = outfits[0].Suit;

        Model model = Read(Shapes, "Palaglider_", parent, (name, layout) =>
            name == "lines" ? line : layout == 1 ? cloth : name == "pilot_far" ? suit : name == "pilot_pala_far" ? outfits[1].Suit : machine);
        model.Parts["lines"].shadowCastingMode = ShadowCastingMode.Off;
        model.Parts.Add("disc", Show(Quad("disc", 1.44f, 1.44f, true), model.Nodes["rotor"].parent, blur, false));
        model.Parts["disc"].transform.localPosition = model.Nodes["rotor"].localPosition;
        // where CockpitGlass draws, on the glass of machine.vario(): forward into the glass, up towards the knee
        Transform screen = Child("Palaglider_screen", model.Nodes["vario"], new Vector3(.008f, .0016f, 0f));
        screen.localRotation = Quaternion.LookRotation(Vector3.down, Vector3.right);
        model.Nodes.Add("screen", screen);
        model.Pilot = DressDeferred(parent, suit);
        Seat = model.Points["pelvis"];
        return model;
    }

    // A file of the kit's build.py scripts: nodes, points and meshes. wear: the material of a mesh, by its name and layout.
    internal static Model Read(string shapes, string prefix, Transform parent, System.Func<string, int, Material> wear)
    {
        byte[] blob = AssetStore.Bytes(shapes) ?? throw new FileNotFoundException(shapes);
        var model = new Model();
        var order = new List<Transform>();
        using (var reader = new BinaryReader(new MemoryStream(blob)))
        {
            if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "PGM2") throw new InvalidDataException(shapes);
            for (int n = reader.ReadUInt16(); n > 0; n--)
            {
                string name = Name(reader);
                Transform node = Child(prefix + name, parent, Point(reader));
                model.Nodes.Add(name, node);
                order.Add(node);
            }
            for (int n = reader.ReadUInt16(); n > 0; n--) model.Points.Add(Name(reader), Point(reader));
            for (int n = reader.ReadUInt16(); n > 0; n--)
            {
                string name = Name(reader);
                Transform node = order[reader.ReadByte()];
                int layout = reader.ReadByte(), vertices = reader.ReadInt32(), indices = reader.ReadInt32();
                IndexFormat width = vertices < 65536 ? IndexFormat.UInt16 : IndexFormat.UInt32;
                var mesh = new Mesh { name = prefix + name };
                owned.Add(mesh);
                mesh.SetVertexBufferParams(vertices, Layouts[layout]);
                mesh.SetVertexBufferData(blob, Take(reader, vertices * RowBytes[layout]), 0, vertices * RowBytes[layout]);
                mesh.SetIndexBufferParams(indices, width);
                int bytes = indices * (width == IndexFormat.UInt16 ? 2 : 4);
                mesh.SetIndexBufferData(blob, Take(reader, bytes), 0, bytes);
                mesh.SetSubMesh(0, new SubMeshDescriptor(0, indices));
                if (layout == 1) mesh.bounds = Swept;
                else mesh.RecalculateBounds();
                mesh.UploadMeshData(true);
                model.Parts.Add(name, Show(mesh, node, wear(name, layout), true));
            }
        }
        return model;
    }

    private static readonly int PanelsId = Shader.PropertyToID("_Panels"), ThroughId = Shader.PropertyToID("_Through"), PaleId = Shader.PropertyToID("_Pale"),
        MarkSizeId = Shader.PropertyToID("_MarkSize"), AccentId = Shader.PropertyToID("_Accent"), InkId = Shader.PropertyToID("_Ink"), InkBelowId = Shader.PropertyToID("_InkBelow");
    private static readonly int[] ToneIds = { Shader.PropertyToID("_Tone0"), Shader.PropertyToID("_Tone1"), Shader.PropertyToID("_Tone2"), Shader.PropertyToID("_Tone3") };

    // One side's wear: its own sheets out of the bundle, the mod's own pilot of that side, and the cloth of the wingsuit and the small canopy.
    private static Outfit Dressed(bool pala, Material machine, Material cloth, Material line)
    {
        Color accent = cloth.GetColor(AccentId), light = pala ? new Color(.73f, .66f, .53f) : new Color(.55f, .58f, .58f), dark = cloth.GetColor(ToneIds[pala ? 3 : 1]), main = cloth.GetColor(ToneIds[pala ? 1 : 0]);
        var outfit = new Outfit
        {
            Machine = machine, Cloth = cloth, Line = line, Cords = light, Risers = accent, Bridle = dark,
            JumpCanopy = Dyed(cloth, pala, "canopy", light, main, accent, light, 1.15f),
            JumpSuit = Dyed(cloth, pala, "suit", dark, main, accent, light, .55f),
            Suit = Like(machine, "Palaglider_Suit_" + (pala ? "PALA" : "BDF")), Pack = Like(machine, "Palaglider_Pack_" + (pala ? "PALA" : "BDF")),
        };
        foreach (int map in new[] { ShaderIds.BaseMap, ShaderIds.BumpMap, ShaderIds.MetallicGlossMap, ShaderIds.OcclusionMap }) outfit.Pack.SetTexture(map, null);
        foreach (string word in new[] { "_NORMALMAP", "_METALLICSPECGLOSSMAP", "_OCCLUSIONMAP" }) outfit.Pack.DisableKeyword(word);
        outfit.Pack.SetColor(ShaderIds.BaseColor, dark);
        outfit.Pack.SetFloat(ShaderIds.Metallic, 0f);
        outfit.Pack.SetFloat(ShaderIds.Smoothness, .15f);
        ClearSuitTextures(outfit.Suit);
        return outfit;
    }

    // Loads pilot-models.bundle lazily on live spawn / livery switch so boot never pays its 89.6 MiB cost.
    internal static Outfit EnsurePilot(int side)
    {
        int idx = side == 1 ? 1 : 0;
        Outfit outfit = outfits[idx];
        if (outfit == null) return null;
        if (outfit.Pilot == null && outfit.Suit != null)
            outfit.Pilot = Clothe(outfit.Suit, idx == 1);
        return outfit;
    }

    // Runs at MenuReturnCleanup order 10, strictly before PilotAssets.Release() at order 50.
    internal static void ClearPilotClothing()
    {
        for (int i = 0; i < outfits.Length; i++)
        {
            Outfit outfit = outfits[i];
            if (outfit == null) continue;
            outfit.Pilot = null;
            ClearSuitTextures(outfit.Suit);
        }
    }

    internal static void ClearSuitTextures(Material suit)
    {
        if (suit == null) return;
        suit.SetTexture(ShaderIds.BaseMap, null);
        suit.SetTexture(ShaderIds.BumpMap, null);
        suit.SetTexture(ShaderIds.MetallicGlossMap, null);
        suit.SetTexture(ShaderIds.OcclusionMap, null);
    }

    // Puts the sheets of one side's pilot on foot on a suit's material. Gives the body that wears it, or null without the pack.
    internal static Mesh Clothe(Material suit, bool pala)
    {
        PilotAssets.Suit pilot = PilotAssets.OnFoot(pala ? PilotLook.Pala : PilotLook.Bdf);
        if (pilot == null) return null;
        suit.SetTexture(ShaderIds.BaseMap, pilot.Albedo);
        suit.SetTexture(ShaderIds.BumpMap, pilot.Normal);
        suit.SetTexture(ShaderIds.MetallicGlossMap, pilot.Mask);
        suit.SetTexture(ShaderIds.OcclusionMap, pilot.Mask);
        suit.SetFloat(ShaderIds.Cull, 0f); // a raised arm folds the cloth under it over: seen from both sides it leaves no hole
        return pilot.Mesh;
    }

    // The machine's material for something else: its shader and its way of reading the maps (red metal, green shade, alpha smoothness).
    internal static Material Like(Material machine, string name)
    {
        var made = new Material(machine) { name = name };
        owned.Add(made);
        return made;
    }

    // The wing's cloth with other panels (tools/jumpart.py). through: how much light two skins of it let pass.
    private static Material Dyed(Material cloth, bool pala, string name, Color ground, Color panels, Color accent, Color ink, float through)
    {
        var dyed = new Material(cloth) { name = "Palaglider_jump_" + name + (pala ? "_PALA" : "_BDF") };
        owned.Add(dyed);
        dyed.SetTexture(PanelsId, AssetStore.Texture("BoscaliSummer.Palaglider.palaglider-jump-" + name + ".png", true, true));
        dyed.SetColor(ToneIds[0], ground);
        dyed.SetColor(ToneIds[1], panels);
        dyed.SetColor(AccentId, accent);
        dyed.SetColor(InkId, ink);
        dyed.SetColor(InkBelowId, ink);
        dyed.SetFloat(PaleId, 0f);
        dyed.SetFloat(MarkSizeId, 0f);
        dyed.SetFloat(ThroughId, through);
        return dyed;
    }

    // tools/icons.py draws these from the model.
    internal static Sprite Picture(string name) => AssetStore.Sprite("BoscaliSummer.Palaglider.palaglider-" + name + ".png");

    internal static Mesh Shell(string name, Vector3[] corners)
    {
        var triangles = new int[corners.Length * 3]; // any that use every corner: the physics wraps its own skin round them
        for (int i = 0; i < triangles.Length; i++) triangles[i] = (i / 3 + i % 3) % corners.Length;
        var mesh = new Mesh { name = name, vertices = corners, triangles = triangles };
        owned.Add(mesh);
        return mesh;
    }

    private static int Take(BinaryReader reader, int bytes)
    {
        int at = (int)reader.BaseStream.Position;
        reader.BaseStream.Position = at + bytes;
        return at;
    }

    // The mod's own pilot on foot, on sixteen bones of its own, all side by side, so PalagliderRig can put each where it belongs.
    internal static SkinnedMeshRenderer Dress(Transform parent, Material suit, Mesh mesh)
    {
        if (mesh == null) { ModLog.WarnOnce("Palaglider.Pilot", "no pilot body in the pack; the seat stays empty"); return null; }
        return BuildRig(parent, suit, mesh, mesh.bindposes.Length);
    }

    // Builds the 16-bone pilot SkinnedMeshRenderer with sharedMesh = null for DontDestroyOnLoad templates;
    // live instances bind PilotAssets.OnFoot(...) lazily in Awake / OnFallbackPaint.
    internal static SkinnedMeshRenderer DressDeferred(Transform parent, Material suit) =>
        BuildRig(parent, suit, null, PilotBoneCount);

    private static SkinnedMeshRenderer BuildRig(Transform parent, Material suit, Mesh mesh, int boneCount)
    {
        Transform root = Child("Palaglider_pilot", parent, Vector3.zero);
        var bones = new Transform[boneCount];
        for (int i = 0; i < bones.Length; i++)
        {
            bones[i] = Child("bone" + i, root, Vector3.zero);
            bones[i].localScale = Vector3.one * PilotSkeleton.Scale;
        }
        var body = root.gameObject.AddComponent<SkinnedMeshRenderer>();
        body.sharedMesh = mesh;
        body.bones = bones;
        body.rootBone = root;
        body.localBounds = new Bounds(new Vector3(0f, -.45f, .25f), new Vector3(1.3f, 2f, 1.9f));
        body.sharedMaterial = suit;
        body.skinnedMotionVectors = false;
        return body;
    }

    internal static void Keep(Object made) => owned.Add(made);

    // A lamp's lit glass in another colour.
    internal static Material Glowing(Material lit, string name, Color light)
    {
        var made = new Material(lit) { name = name };
        made.SetColor(ShaderIds.BaseColor, Color.white);
        made.SetColor(ShaderIds.EmissionColor, light);
        owned.Add(made);
        return made;
    }

    // A flat sheet facing back along z; its UV in metres from the middle, or 0 to 1 over it.
    private static Mesh Quad(string name, float width, float height, bool metres)
    {
        float x = width / 2f, y = height / 2f;
        var mesh = new Mesh
        {
            name = "Palaglider_" + name,
            vertices = new[] { new Vector3(-x, -y), new Vector3(-x, y), new Vector3(x, y), new Vector3(x, -y) },
            normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back },
            uv = metres ? new[] { new Vector2(-x, -y), new Vector2(-x, y), new Vector2(x, y), new Vector2(x, -y) }
                : new[] { Vector2.zero, Vector2.up, Vector2.one, Vector2.right },
            triangles = new[] { 0, 1, 2, 0, 2, 3 },
        };
        owned.Add(mesh);
        return mesh;
    }

    // A cord whose ends move: brake lines below the pulleys, throttle cable.
    internal static LineRenderer Cord(Transform parent, string name, float thick, int points)
    {
        if (rubber == null)
        {
            rubber = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Palaglider_Cord", color = new Color(.12f, .12f, .13f) };
            owned.Add(rubber);
        }
        var cord = Child("Palaglider_" + name, parent, Vector3.zero).gameObject.AddComponent<LineRenderer>();
        cord.sharedMaterial = rubber;
        cord.useWorldSpace = false;
        cord.generateLightingData = true;
        cord.widthMultiplier = thick;
        cord.positionCount = points;
        cord.numCornerVertices = 2;
        cord.shadowCastingMode = ShadowCastingMode.Off;
        return cord;
    }

    private static Material rubber;

    internal static MeshRenderer Show(Mesh mesh, Transform node, Material material, bool shadow)
    {
        GameObject part = Child(mesh.name, node, Vector3.zero).gameObject;
        part.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer show = part.AddComponent<MeshRenderer>();
        show.sharedMaterial = material;
        show.shadowCastingMode = shadow ? ShadowCastingMode.On : ShadowCastingMode.Off;
        return show;
    }

    internal static Transform Child(string name, Transform parent, Vector3 at)
    {
        var child = new GameObject(name) { layer = parent.gameObject.layer };
        child.transform.SetParent(parent, false);
        child.transform.localPosition = at;
        return child.transform;
    }

    private static string Name(BinaryReader reader) => Encoding.ASCII.GetString(reader.ReadBytes(reader.ReadByte()));

    private static Vector3 Point(BinaryReader reader) => new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

    internal static void Release()
    {
        foreach (Object o in owned) if (o != null) Object.Destroy(o);
        owned.Clear();
        outfits[0] = outfits[1] = null;
        AssetStore.ReleaseBundle(Bundle);
    }
}

// Puts trike, wing and pilot into the colours of the livery the player picked, or else of the pilot's side.
internal sealed class PalagliderLiverySwapper : AirframeLiverySwapper<int>
{
    [SerializeField] private Renderer[] machine, cloth, lines, far; // far: the distant pilots, BDF and PALA
    [SerializeField] private SkinnedMeshRenderer pilot;

    internal static void Install(GameObject prefab, PalagliderVisuals.Model model)
    {
        PalagliderLiverySwapper swapper = prefab.AddComponent<PalagliderLiverySwapper>();
        var painted = new List<Renderer>();
        foreach (KeyValuePair<string, MeshRenderer> part in model.Parts)
            if (part.Value.sharedMaterial == PalagliderVisuals.Side(0).Machine) painted.Add(part.Value);
        swapper.machine = painted.ToArray();
        swapper.cloth = new Renderer[] { model.Parts["wing"], model.Parts["wing_far"] };
        swapper.lines = new Renderer[] { model.Parts["lines"] };
        swapper.far = new Renderer[] { model.Parts["pilot_far"], model.Parts["pilot_pala_far"] };
        swapper.pilot = model.Pilot;
        swapper.far[1].enabled = false;
    }

    protected override int ResolveKind(string factionName, string liveryName) => PalagliderDomain.LiveryIndex(factionName, liveryName);

    protected override Texture2D ResolveTexture(int kind) => null; // more than one sheet changes

    protected override void OnFallbackPaint(int kind)
    {
        PalagliderVisuals.Outfit side = PalagliderVisuals.EnsurePilot(kind);
        if (side == null) return;
        foreach (Renderer r in machine) r.sharedMaterial = side.Machine;
        foreach (Renderer r in cloth) r.sharedMaterial = side.Cloth;
        foreach (Renderer r in lines) r.sharedMaterial = side.Line;
        for (int i = 0; i < far.Length; i++) far[i].enabled = i == (kind == 1 ? 1 : 0);
        if (pilot == null || side.Pilot == null) return;
        pilot.sharedMesh = side.Pilot;
        pilot.sharedMaterial = side.Suit;
        if (TryGetComponent(out PalagliderRig rig)) rig.Wear();
    }
}
