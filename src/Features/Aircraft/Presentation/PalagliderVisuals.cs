using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Presentation;

// The Palaglider's shapes and materials: palaglider.mesh and palaglider.bundle (kit aircraft/palaglider/tools: build.py, PalagliderAuthor.cs).
internal static class PalagliderVisuals
{
    private const string Shapes = "BoscaliSummer.Palaglider.palaglider.mesh", Bundle = "BoscaliSummer.Palaglider.palaglider.bundle";
    private static readonly List<Object> owned = new List<Object>();

    // For the way down on foot: the wing's cloth in the colours of the suit and of the small canopy, its lines, and the suit itself.
    internal static Material JumpSuit { get; private set; }
    internal static Material JumpCanopy { get; private set; }
    internal static Material Line { get; private set; }
    internal static Material Suit { get; private set; }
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
        byte[] blob = AssetStore.Bytes(Shapes) ?? throw new FileNotFoundException(Shapes);
        AssetBundle bundle = AssetStore.Bundle(Bundle);
        if (bundle == null) throw new FileNotFoundException(Bundle);
        Material Load(string name)
        {
            Material m = bundle.LoadAsset<Material>("Palaglider_" + name);
            if (m == null) throw new FileNotFoundException("Palaglider_" + name + " in " + Bundle);
            AssetStore.UseGameShader(m); // the game's own URP/Lit; the glider's shaders stay
            return m;
        }
        Material machine = Load("Machine"), suit = Load("Suit"), cloth = Load("Cloth"), line = Load("Line"), blur = Load("Blur"), screen = Load("Screen");
        Suit = suit;
        Line = line;
        JumpCanopy = Dyed(cloth, "canopy", new Color(.80f, .78f, .71f), new Color(.045f, .20f, .42f), 1.15f);
        JumpSuit = Dyed(cloth, "suit", new Color(.21f, .23f, .26f), new Color(.24f, .33f, .44f), .55f);

        var model = new Model();
        var order = new List<Transform>();
        using (var reader = new BinaryReader(new MemoryStream(blob)))
        {
            if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "PGM2") throw new InvalidDataException(Shapes);
            for (int n = reader.ReadUInt16(); n > 0; n--)
            {
                string name = Name(reader);
                Transform node = Child("Palaglider_" + name, parent, Point(reader));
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
                var mesh = new Mesh { name = "Palaglider_" + name };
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
                model.Parts.Add(name, Show(mesh, node, name == "lines" ? line : layout == 1 ? cloth : name == "pilot_far" ? suit : machine, name != "lines"));
            }
        }
        model.Parts.Add("disc", Show(Quad("disc", 1.44f, 1.44f, true), model.Nodes["rotor"].parent, blur, false));
        model.Parts["disc"].transform.localPosition = model.Nodes["rotor"].localPosition;
        // the live display, on the glass of machine.vario()
        MeshRenderer display = Show(Quad("screen", .088f, .052f, false), model.Nodes["vario"], screen, false);
        display.transform.SetLocalPositionAndRotation(new Vector3(.004f, .0172f, 0f), Quaternion.LookRotation(Vector3.down, Vector3.right));
        model.Parts.Add("screen", display);
        model.Pilot = Dress(parent, suit, bundle.LoadAsset<Mesh>("Palaglider_Pilot"));
        Seat = model.Points["pelvis"];
        return model;
    }

    private static readonly int PanelsId = Shader.PropertyToID("_Panels");
    private static readonly int BaseId = Shader.PropertyToID("_Base");
    private static readonly int BlueId = Shader.PropertyToID("_Blue");
    private static readonly int InkId = Shader.PropertyToID("_Ink");
    private static readonly int ThroughId = Shader.PropertyToID("_Through");

    // The wing's cloth with other panels (tools/jumpart.py). through: how much light two skins of it let pass.
    private static Material Dyed(Material cloth, string name, Color ground, Color blue, float through)
    {
        var dyed = new Material(cloth) { name = "Palaglider_jump_" + name };
        owned.Add(dyed);
        dyed.SetTexture(PanelsId, AssetStore.Texture("BoscaliSummer.Palaglider.palaglider-jump-" + name + ".png", true, true));
        dyed.SetColor(BaseId, ground);
        dyed.SetColor(BlueId, blue);
        dyed.SetColor(InkId, new Color(.80f, .78f, .71f));
        dyed.SetFloat(ThroughId, through);
        return dyed;
    }

    // tools/icons.py draws these from the model.
    internal static Sprite Picture(string name) => AssetStore.Sprite("BoscaliSummer.Palaglider.palaglider-" + name + ".png");

    internal static Mesh Shell()
    {
        Vector3[] corners = PalagliderDomain.Outline();
        var triangles = new int[corners.Length * 3]; // any that use every corner: the physics wraps its own skin round them
        for (int i = 0; i < triangles.Length; i++) triangles[i] = (i / 3 + i % 3) % corners.Length;
        var mesh = new Mesh { name = "Palaglider_shell", vertices = corners, triangles = triangles };
        owned.Add(mesh);
        return mesh;
    }

    private static int Take(BinaryReader reader, int bytes)
    {
        int at = (int)reader.BaseStream.Position;
        reader.BaseStream.Position = at + bytes;
        return at;
    }

    // The mod's own cockpit body without the jet harness, on sixteen bones of its own, all side by side, so PalagliderRig can put each where it belongs.
    internal static SkinnedMeshRenderer Dress(Transform parent, Material suit, Mesh mesh)
    {
        if (mesh == null) { ModLog.WarnOnce("Palaglider.Pilot", "no pilot body in the pack; the seat stays empty"); return null; }
        Transform root = Child("Palaglider_pilot", parent, Vector3.zero);
        var bones = new Transform[mesh.bindposes.Length];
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
        AssetStore.ReleaseBundle(Bundle);
    }
}
