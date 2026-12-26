using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Assets;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Mission.Runtime;

// One clip of a model: frames First .. First + Count - 1 at Fps, looping or held on its last frame.
internal readonly struct ArtClip
{
    internal readonly string Name;
    internal readonly int First, Count;
    internal readonly float Fps;
    internal readonly bool Loop;

    internal ArtClip(string name, int first, int count, float fps, bool loop)
    {
        Name = name;
        First = first;
        Count = count;
        Fps = fps;
        Loop = loop;
    }

    // Seconds a one-shot clip takes to reach its last frame; a loop's period.
    internal float Length => Fps <= 0f || Count <= 1 ? 0f : (Loop ? Count : Count - 1) / Fps;
}

// A Christmas model: one mesh whose later frames are its blend shapes, the clips over those frames, and its skin.
internal sealed class ArtModel
{
    internal Mesh Mesh;
    internal ArtClip[] Clips;
    internal Material Skin;
    internal bool Shipped;
    internal Bounds Bounds;   // over every frame, in the model's space (feet on y = 0, facing +z)
    internal Vector3[] Front; // per frame: the front-most point of the head (Rudolph's nose)

    internal ArtClip Clip(string name)
    {
        foreach (ArtClip clip in Clips)
            if (clip.Name == name) return clip;
        return Clips[0];
    }
}

// Plays a model's clips on one renderer: frame 0 is the mesh and frame g its blend shape g - 1, so neighbouring frames
// blend into smooth motion from few keys, and a new clip fades in over the old one. Stand-ins have no frames to play.
internal sealed class ArtPlayer
{
    internal readonly ArtModel Model;
    internal readonly Renderer Renderer;
    private readonly SkinnedMeshRenderer skin;
    private readonly int[] on = new int[4], next = new int[4];
    private readonly float[] weight = new float[4];
    private int onCount, nextCount, shownA, shownB;
    private float shownT;

    internal ArtPlayer(ArtModel model, Renderer renderer)
    {
        Model = model;
        Renderer = renderer;
        skin = renderer as SkinnedMeshRenderer;
    }

    internal void Play(in ArtClip clip, float time) => Play(clip, time, clip, 0f, 1f);

    // `clip` at `time`, faded in over `from` at `fromTime`: fade 0 shows only `from`, 1 only `clip`.
    internal void Play(in ArtClip clip, float time, in ArtClip from, float fromTime, float fade)
    {
        fade = Mathf.Clamp01(fade);
        Frames(clip, time, out shownA, out shownB, out shownT);
        if (skin == null) return;
        nextCount = 0;
        Add(shownA, fade * (1f - shownT));
        Add(shownB, fade * shownT);
        if (fade < 1f)
        {
            Frames(from, fromTime, out int a, out int b, out float t);
            Add(a, (1f - fade) * (1f - t));
            Add(b, (1f - fade) * t);
        }
        for (int i = 0; i < onCount; i++)
            if (Array.IndexOf(next, on[i], 0, nextCount) < 0) skin.SetBlendShapeWeight(on[i], 0f);
        for (int i = 0; i < nextCount; i++)
        {
            skin.SetBlendShapeWeight(next[i], weight[i]);
            on[i] = next[i];
        }
        onCount = nextCount;
    }

    // Where a per-frame point of the model (ArtModel.Front) is in the pose the last Play showed, in the model's space.
    internal Vector3 Follow(Vector3[] perFrame)
    {
        if (perFrame == null || perFrame.Length == 0) return Vector3.zero;
        int last = perFrame.Length - 1;
        return Vector3.LerpUnclamped(perFrame[Mathf.Clamp(shownA, 0, last)], perFrame[Mathf.Clamp(shownB, 0, last)], shownT);
    }

    internal static void Frames(in ArtClip clip, float time, out int a, out int b, out float t)
    {
        if (clip.Count <= 1 || clip.Fps <= 0f)
        {
            a = b = clip.First;
            t = 0f;
            return;
        }
        float f = time * clip.Fps;
        int i, j;
        if (clip.Loop)
        {
            f = Mathf.Repeat(f, clip.Count);
            i = Mathf.Min((int)f, clip.Count - 1);
            j = (i + 1) % clip.Count;
        }
        else
        {
            f = Mathf.Clamp(f, 0f, clip.Count - 1);
            i = Mathf.Min((int)f, clip.Count - 2);
            j = i + 1;
        }
        t = Mathf.Clamp01(f - i);
        a = clip.First + i;
        b = clip.First + j;
    }

    private void Add(int frame, float share)
    {
        if (frame <= 0 || share <= .001f) return;
        int shape = frame - 1;
        for (int k = 0; k < nextCount; k++)
        {
            if (next[k] != shape) continue;
            weight[k] += share * 100f;
            return;
        }
        if (nextCount == next.Length) return;
        next[nextCount] = shape;
        weight[nextCount++] = share * 100f;
    }
}

// Christmas art, sealed in the mission-christmas pack and loaded only while the anomaly runs: the sleigh, the reindeer, the
// elf and the giant as XMS2 meshes (nomodkit tools/Christmas/bake_xms.py) with JPEG skins, and Santa's face. Pictures are
// decoded here rather than through AssetStore.Texture, which keeps everything it loads; Release drops all of it, the
// anomaly's sound cues included. A missing or broken piece gets a stand-in built from primitives.
internal static class ChristmasArt
{
    private const string Prefix = "BoscaliSummer.Christmas.";
    internal const string Santa = "santa", Sleigh = "sleigh", Reindeer = "reindeer", Elf = "elf", Claus = "claus";
    private const int MaxModelBytes = 4 * 1024 * 1024, MaxSkinBytes = 2 * 1024 * 1024, MaxFaceBytes = 4 * 1024 * 1024;

    // The anomaly's own cues (Sfx/xmas-*.wav in its pack), decoded on first use and dropped by Release.
    private static readonly string[] Cues =
    {
        "xmas-bells", "xmas-hoho", "xmas-chase", "xmas-giggle", "xmas-pop", "xmas-bell",
        "xmas-workshop-hum", "xmas-press", "xmas-musicbox", "xmas-shutter", "xmas-heal", "xmas-ammo"
    };

    private static readonly Dictionary<string, ArtModel> models = new Dictionary<string, ArtModel>(StringComparer.Ordinal);
    private static readonly Dictionary<string, Material> materials = new Dictionary<string, Material>(StringComparer.Ordinal);
    private static readonly List<Object> made = new List<Object>();
    private static Texture2D palette, face;

    // Palette cells for the stand-ins.
    private const int Red = 0, Green = 1, Skin = 2, Gold = 3, Brown = 4, White = 5, Black = 6, Wood = 7;
    private static readonly Color32[] Swatches =
    {
        new Color32(170, 18, 22, 255), new Color32(24, 92, 40, 255), new Color32(214, 204, 196, 255), new Color32(214, 164, 46, 255),
        new Color32(92, 58, 34, 255), new Color32(236, 236, 240, 255), new Color32(12, 10, 12, 255), new Color32(120, 76, 44, 255)
    };

    internal static bool Loaded => models.Count > 0 || face != null;

    // The shipped model with its skin, or a stand-in; never null.
    internal static ArtModel Model(string name)
    {
        if (models.TryGetValue(name, out ArtModel model) && model.Mesh != null) return model;
        model = Load(name) ?? StandIn(name);
        model.Skin = SkinOf(name, model.Shipped);
        models[name] = model;
        return model;
    }

    // Puts the model on `go` - a skinned renderer when it has frames to blend, a plain one otherwise - and returns its player.
    internal static ArtPlayer Dress(GameObject go, ArtModel model, Material skin = null, bool shadows = false)
    {
        Renderer renderer;
        if (model.Mesh.blendShapeCount > 0)
        {
            SkinnedMeshRenderer smr = go.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = model.Mesh;
            smr.localBounds = model.Bounds;
            smr.updateWhenOffscreen = false;
            smr.skinnedMotionVectors = false;
            renderer = smr;
        }
        else
        {
            go.AddComponent<MeshFilter>().sharedMesh = model.Mesh;
            renderer = go.AddComponent<MeshRenderer>();
        }
        renderer.sharedMaterial = skin != null ? skin : model.Skin;
        renderer.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
        return new ArtPlayer(model, renderer);
    }

    internal static Texture2D SantaFace()
    {
        if (face != null) return face;
        face = Decode(Prefix + Santa + ".png", MaxFaceBytes, compress: false);
        if (face == null) face = SantaStandIn();
        return face;
    }

    internal static Material Plain(string name, Color color, float smoothness = 0.2f)
    {
        if (materials.TryGetValue(name, out Material cached) && cached != null) return cached;
        Shader shader = FirstShader("Universal Render Pipeline/Lit", "Universal Render Pipeline/Unlit", "Sprites/Default");
        var material = new Material(shader) { name = "Christmas " + name, color = color };
        if (material.HasProperty(ShaderIds.BaseColor)) material.SetColor(ShaderIds.BaseColor, color);
        if (material.HasProperty(ShaderIds.Smoothness)) material.SetFloat(ShaderIds.Smoothness, smoothness);
        materials[name] = material;
        return material;
    }

    internal static Material Variant(string name, Material source, Color tint)
    {
        if (materials.TryGetValue(name, out Material cached) && cached != null) return cached;
        var material = new Material(source) { name = "Christmas " + name, color = tint };
        if (material.HasProperty(ShaderIds.BaseColor)) material.SetColor(ShaderIds.BaseColor, tint);
        materials[name] = material;
        return material;
    }

    internal static Material Glow(string name, Color color)
    {
        if (materials.TryGetValue(name, out Material cached) && cached != null) return cached;
        Shader shader = FirstShader("Universal Render Pipeline/Unlit", "Sprites/Default");
        var material = new Material(shader) { name = "Christmas " + name, color = color };
        if (material.HasProperty(ShaderIds.BaseColor)) material.SetColor(ShaderIds.BaseColor, color);
        materials[name] = material;
        return material;
    }

    // See-through, unlit and unshadowed (the searchlight beams): alpha in the colour.
    internal static Material Haze(string name, Color color)
    {
        if (materials.TryGetValue(name, out Material cached) && cached != null) return cached;
        Shader shader = FirstShader("Sprites/Default", "Universal Render Pipeline/Unlit");
        var material = new Material(shader) { name = "Christmas " + name, color = color, renderQueue = (int)RenderQueue.Transparent + 10 };
        if (material.HasProperty(ShaderIds.BaseColor)) material.SetColor(ShaderIds.BaseColor, color);
        materials[name] = material;
        return material;
    }

    private static Shader FirstShader(params string[] names)
    {
        foreach (string name in names)
        {
            Shader shader = Shader.Find(name);
            if (shader != null) return shader;
        }
        return null;
    }

    // Everything the anomaly loaded or made here, its sound cues included; the next run loads it again.
    internal static void Release()
    {
        foreach (Material m in materials.Values) if (m != null) Object.Destroy(m);
        foreach (Object o in made) if (o != null) Object.Destroy(o);
        materials.Clear();
        models.Clear();
        made.Clear();
        palette = face = null;
        foreach (string cue in Cues) SfxClips.Forget(cue);
    }

    private static Material SkinOf(string name, bool shipped)
    {
        string key = "skin " + name;
        if (materials.TryGetValue(key, out Material cached) && cached != null) return cached;
        Texture2D texture = shipped ? Decode(Prefix + name + ".jpg", MaxSkinBytes, compress: true) : null;
        Shader shader = FirstShader("Universal Render Pipeline/Lit", "Universal Render Pipeline/Unlit", "Sprites/Default");
        var material = new Material(shader) { name = "Christmas " + name };
        Texture2D map = texture != null ? texture : Palette();
        if (material.HasProperty(ShaderIds.BaseMap)) material.SetTexture(ShaderIds.BaseMap, map);
        material.mainTexture = map;
        if (material.HasProperty(ShaderIds.BaseColor)) material.SetColor(ShaderIds.BaseColor, Color.white);
        if (material.HasProperty(ShaderIds.Smoothness)) material.SetFloat(ShaderIds.Smoothness, .2f);
        materials[key] = material;
        return material;
    }

    // A picture from the pack, compressed (DXT1 for the JPEG skins) when its size allows it.
    private static Texture2D Decode(string logicalName, int maxBytes, bool compress)
    {
        byte[] data = AssetStore.Bytes(logicalName, maxBytes);
        if (data == null) return null;
        if (AssetStore.TryLoadBsc3(data, logicalName, false, out Texture2D bsc3, TextureWrapMode.Clamp, FilterMode.Trilinear, 2))
        {
            made.Add(bsc3);
            return bsc3;
        }
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true)
            { name = logicalName, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 2 };
        if (!ImageConversion.LoadImage(texture, data, false) || texture.width < 4 || texture.height < 4)
        {
            Object.Destroy(texture);
            Plugin.Logger.LogWarning("[Christmas] " + logicalName + " unreadable; using a stand-in.");
            return null;
        }
        if (compress && (texture.width & 3) == 0 && (texture.height & 3) == 0 && SystemInfo.SupportsTextureFormat(TextureFormat.DXT1))
            texture.Compress(false);
        texture.Apply(false, true);
        made.Add(texture);
        return texture;
    }

    private static ArtModel Load(string name)
    {
        byte[] data = AssetStore.Bytes(Prefix + name + ".xms", MaxModelBytes);
        if (data == null) return null;
        try
        {
            ArtModel model = Read(name, data);
            made.Add(model.Mesh);
            return model;
        }
        catch (Exception e)
        {
            Plugin.Logger.LogWarning("[Christmas] " + name + ".xms unreadable, using the stand-in: " + e.Message);
            return null;
        }
    }

    // XMS2: "XMS2", i32 vertices, indices, frames, clips; f32 min xyz and span xyz over every frame; clips {u8 name length,
    // name, u16 first frame, u16 frames, f32 fps, u8 flags (1 = loop)}; half UVs; zigzag LEB128 delta indices; then each
    // frame's u16 positions and octahedral normals.
    private static ArtModel Read(string name, byte[] data)
    {
        using var reader = new BinaryReader(new MemoryStream(data));
        if (new string(reader.ReadChars(4)) != "XMS2") throw new InvalidDataException("not XMS2");
        int vertexCount = reader.ReadInt32(), indexCount = reader.ReadInt32(), frameCount = reader.ReadInt32(), clipCount = reader.ReadInt32();
        if (vertexCount <= 0 || vertexCount > 65535 || indexCount <= 0 || indexCount % 3 != 0 || frameCount <= 0 || frameCount > 256
            || clipCount <= 0 || clipCount > 16)
            throw new InvalidDataException("bad header");
        float minX = reader.ReadSingle(), minY = reader.ReadSingle(), minZ = reader.ReadSingle();
        float spanX = reader.ReadSingle(), spanY = reader.ReadSingle(), spanZ = reader.ReadSingle();
        var clips = new ArtClip[clipCount];
        for (int c = 0; c < clipCount; c++)
        {
            string clipName = new string(reader.ReadChars(reader.ReadByte()));
            int first = reader.ReadUInt16(), count = reader.ReadUInt16();
            float fps = reader.ReadSingle();
            bool loop = (reader.ReadByte() & 1) != 0;
            if (count <= 0 || first + count > frameCount || float.IsNaN(fps) || fps < 0f) throw new InvalidDataException("bad clip " + clipName);
            clips[c] = new ArtClip(clipName, first, count, fps, loop);
        }
        CompactMeshCodec.ReadHalfUvs(reader, vertexCount, out float[] u, out float[] v);
        int[] indices = CompactMeshCodec.ReadDeltaIndices(reader, indexCount);
        foreach (int index in indices)
            if ((uint)index >= (uint)vertexCount) throw new InvalidDataException("index out of range");

        // The nose is picked in a standing pose (the idle clip's first frame, else frame 0): mid-gallop a hoof or the chest
        // can be further forward. Frames are fixed size, so that one is read ahead and the stream rewound.
        long framesStart = reader.BaseStream.Position;
        int pose = 0;
        foreach (ArtClip clip in clips)
            if (clip.Name == "idle") pose = clip.First;
        reader.BaseStream.Position = framesStart + (long)pose * vertexCount * 8;
        CompactMeshCodec.ReadQuantizedPositions(reader, vertexCount, minX, minY, minZ, spanX, spanY, spanZ, out float[] px, out float[] py, out float[] pz);
        var posed = new Vector3[vertexCount];
        for (int i = 0; i < vertexCount; i++) posed[i] = new Vector3(px[i], py[i], pz[i]);
        int nose = FrontVertex(posed);
        reader.BaseStream.Position = framesStart;

        var mesh = new Mesh { name = "Christmas " + name };
        var basePositions = new Vector3[vertexCount];
        var baseNormals = new Vector3[vertexCount];
        var deltaPositions = new Vector3[vertexCount];
        var deltaNormals = new Vector3[vertexCount];
        var front = new Vector3[frameCount];
        for (int f = 0; f < frameCount; f++)
        {
            CompactMeshCodec.ReadQuantizedPositions(reader, vertexCount, minX, minY, minZ, spanX, spanY, spanZ, out float[] x, out float[] y, out float[] z);
            CompactMeshCodec.ReadOctNormals(reader, vertexCount, out float[] nx, out float[] ny, out float[] nz);
            if (f == 0)
            {
                var uv = new Vector2[vertexCount];
                for (int i = 0; i < vertexCount; i++)
                {
                    basePositions[i] = new Vector3(x[i], y[i], z[i]);
                    baseNormals[i] = new Vector3(nx[i], ny[i], nz[i]);
                    uv[i] = new Vector2(u[i], v[i]);
                }
                mesh.vertices = basePositions;
                mesh.normals = baseNormals;
                mesh.uv = uv;
                mesh.SetTriangles(indices, 0, false);
            }
            else
            {
                for (int i = 0; i < vertexCount; i++)
                {
                    deltaPositions[i] = new Vector3(x[i] - basePositions[i].x, y[i] - basePositions[i].y, z[i] - basePositions[i].z);
                    deltaNormals[i] = new Vector3(nx[i] - baseNormals[i].x, ny[i] - baseNormals[i].y, nz[i] - baseNormals[i].z);
                }
                mesh.AddBlendShapeFrame("f" + f, 100f, deltaPositions, deltaNormals, null);
            }
            front[f] = new Vector3(x[nose], y[nose], z[nose]);
        }
        if (reader.BaseStream.Position != data.Length) throw new InvalidDataException("trailing bytes");
        var bounds = new Bounds(new Vector3(minX + spanX * .5f, minY + spanY * .5f, minZ + spanZ * .5f), new Vector3(spanX, spanY, spanZ));
        mesh.bounds = bounds;
        return new ArtModel { Mesh = mesh, Clips = clips, Shipped = true, Bounds = bounds, Front = front };
    }

    // The front-most vertex near the centre line above mid-height: a standing reindeer's nose (antlers sit off the line).
    private static int FrontVertex(Vector3[] positions)
    {
        float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
        foreach (Vector3 p in positions)
        {
            minX = Mathf.Min(minX, p.x);
            maxX = Mathf.Max(maxX, p.x);
            minY = Mathf.Min(minY, p.y);
            maxY = Mathf.Max(maxY, p.y);
        }
        float centre = (minX + maxX) * .5f, band = (maxX - minX) * .08f, low = minY + (maxY - minY) * .45f;
        int best = 0;
        float bestZ = float.MinValue;
        for (int i = 0; i < positions.Length; i++)
        {
            Vector3 p = positions[i];
            if (p.y < low || Mathf.Abs(p.x - centre) > band || p.z <= bestZ) continue;
            bestZ = p.z;
            best = i;
        }
        return best;
    }

    private static ArtModel StandIn(string name)
    {
        Mesh mesh = name switch
        {
            Elf => StandInElf(),
            Sleigh => StandInSleigh(),
            Reindeer => StandInReindeer(),
            Claus => StandInClaus(),
            _ => new Kit().Add(PrimitiveType.Cube, new Vector3(0f, .5f, 0f), Vector3.one, Red).Build("Christmas stand-in")
        };
        Vector3[] vertices = mesh.vertices;
        return new ArtModel
        {
            Mesh = mesh,
            Clips = new[] { new ArtClip("static", 0, 1, 0f, true) },
            Shipped = false,
            Bounds = mesh.bounds,
            Front = new[] { vertices[FrontVertex(vertices)] }
        };
    }

    private static Texture2D Palette()
    {
        if (palette != null) return palette;
        palette = new Texture2D(Swatches.Length, 1, TextureFormat.RGBA32, false) { name = "Christmas palette", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        palette.SetPixels32(Swatches);
        palette.Apply(false, true);
        made.Add(palette);
        return palette;
    }

    // Combines primitive pieces into one mesh, each piece sampling one palette cell.
    private sealed class Kit
    {
        private readonly List<Vector3> vertices = new List<Vector3>();
        private readonly List<Vector3> normals = new List<Vector3>();
        private readonly List<Vector2> uvs = new List<Vector2>();
        private readonly List<int> triangles = new List<int>();

        public Kit Add(PrimitiveType type, Vector3 at, Vector3 size, int swatch, Vector3 euler = default)
        {
            Mesh source = Primitive(type);
            Matrix4x4 m = Matrix4x4.TRS(at, Quaternion.Euler(euler), size);
            int baseIndex = vertices.Count;
            Vector2 cell = new Vector2((swatch + .5f) / Swatches.Length, .5f);
            Vector3[] v = source.vertices;
            Vector3[] n = source.normals;
            for (int i = 0; i < v.Length; i++)
            {
                vertices.Add(m.MultiplyPoint3x4(v[i]));
                normals.Add(m.MultiplyVector(n[i]).normalized);
                uvs.Add(cell);
            }
            int[] t = source.triangles;
            for (int i = 0; i < t.Length; i++) triangles.Add(baseIndex + t[i]);
            return this;
        }

        public Mesh Build(string name)
        {
            var mesh = new Mesh { name = name };
            if (vertices.Count > 65535) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            made.Add(mesh);
            return mesh;
        }
    }

    private static readonly Dictionary<PrimitiveType, Mesh> primitives = new Dictionary<PrimitiveType, Mesh>();

    private static Mesh Primitive(PrimitiveType type)
    {
        if (primitives.TryGetValue(type, out Mesh mesh) && mesh != null) return mesh;
        GameObject probe = GameObject.CreatePrimitive(type);
        mesh = probe.GetComponent<MeshFilter>().sharedMesh;
        Object.Destroy(probe);
        primitives[type] = mesh;
        return mesh;
    }

    // 1.4 m, feet at the origin, facing +Z.
    private static Mesh StandInElf() => new Kit()
        .Add(PrimitiveType.Capsule, new Vector3(0f, .62f, 0f), new Vector3(.42f, .36f, .34f), Green)
        .Add(PrimitiveType.Cube, new Vector3(0f, .5f, 0f), new Vector3(.46f, .06f, .38f), Red)
        .Add(PrimitiveType.Cylinder, new Vector3(-.1f, .14f, 0f), new Vector3(.1f, .14f, .1f), Red)
        .Add(PrimitiveType.Cylinder, new Vector3(.1f, .14f, 0f), new Vector3(.1f, .14f, .1f), White)
        .Add(PrimitiveType.Sphere, new Vector3(0f, 1.08f, 0f), new Vector3(.36f, .38f, .34f), Skin)
        .Add(PrimitiveType.Cube, new Vector3(-.22f, 1.12f, 0f), new Vector3(.2f, .05f, .03f), Skin, new Vector3(0f, 0f, 25f))
        .Add(PrimitiveType.Cube, new Vector3(.22f, 1.12f, 0f), new Vector3(.2f, .05f, .03f), Skin, new Vector3(0f, 0f, -25f))
        .Add(PrimitiveType.Sphere, new Vector3(-.08f, 1.12f, .15f), new Vector3(.07f, .08f, .04f), Black)
        .Add(PrimitiveType.Sphere, new Vector3(.08f, 1.12f, .15f), new Vector3(.07f, .08f, .04f), Black)
        .Add(PrimitiveType.Cube, new Vector3(0f, 1.0f, .16f), new Vector3(.18f, .04f, .03f), Black)
        .Add(PrimitiveType.Capsule, new Vector3(0f, 1.36f, -.04f), new Vector3(.24f, .2f, .24f), Green, new Vector3(-20f, 0f, 0f))
        .Add(PrimitiveType.Sphere, new Vector3(0f, 1.5f, -.14f), new Vector3(.08f, .08f, .08f), Gold)
        .Build("Christmas elf stand-in");

    // The sleigh alone, 4.2 m long, centred, runners on y = 0, its front at +Z: the reindeer are their own models.
    private static Mesh StandInSleigh() => new Kit()
        .Add(PrimitiveType.Cube, new Vector3(0f, .9f, -.3f), new Vector3(1.3f, 1f, 2.8f), Red)
        .Add(PrimitiveType.Cube, new Vector3(0f, 1.55f, -1.55f), new Vector3(1.3f, 1.1f, .3f), Red)
        .Add(PrimitiveType.Cube, new Vector3(0f, 1.35f, 1.2f), new Vector3(1.35f, .25f, .25f), Gold)
        .Add(PrimitiveType.Cube, new Vector3(-.6f, .1f, 0f), new Vector3(.12f, .12f, 4.2f), Gold)
        .Add(PrimitiveType.Cube, new Vector3(.6f, .1f, 0f), new Vector3(.12f, .12f, 4.2f), Gold)
        .Add(PrimitiveType.Cube, new Vector3(-.6f, .35f, 1.5f), new Vector3(.1f, .6f, .1f), Gold, new Vector3(30f, 0f, 0f))
        .Add(PrimitiveType.Cube, new Vector3(.6f, .35f, 1.5f), new Vector3(.1f, .6f, .1f), Gold, new Vector3(30f, 0f, 0f))
        .Add(PrimitiveType.Sphere, new Vector3(0f, 1.9f, -1.1f), new Vector3(1.2f, 1.1f, 1.1f), Brown)
        .Add(PrimitiveType.Capsule, new Vector3(0f, 1.75f, .1f), new Vector3(.75f, .5f, .65f), Red)
        .Add(PrimitiveType.Sphere, new Vector3(0f, 2.4f, .2f), new Vector3(.42f, .42f, .42f), Skin)
        .Add(PrimitiveType.Sphere, new Vector3(0f, 2.22f, .4f), new Vector3(.42f, .38f, .26f), White)
        .Add(PrimitiveType.Capsule, new Vector3(0f, 2.7f, .15f), new Vector3(.38f, .26f, .38f), Red, new Vector3(-25f, 0f, 0f))
        .Build("Christmas sleigh stand-in");

    // One reindeer, 1.9 m to the antler tips, facing +Z, hooves on y = 0.
    private static Mesh StandInReindeer() => new Kit()
        .Add(PrimitiveType.Capsule, new Vector3(0f, 1.05f, 0f), new Vector3(.55f, .75f, .55f), Brown, new Vector3(90f, 0f, 0f))
        .Add(PrimitiveType.Capsule, new Vector3(0f, 1.3f, .62f), new Vector3(.26f, .3f, .26f), Brown, new Vector3(35f, 0f, 0f))
        .Add(PrimitiveType.Sphere, new Vector3(0f, 1.5f, .9f), new Vector3(.28f, .3f, .46f), Brown)
        .Add(PrimitiveType.Sphere, new Vector3(0f, 1.46f, 1.12f), new Vector3(.1f, .1f, .1f), Black)
        .Add(PrimitiveType.Cube, new Vector3(-.16f, 1.78f, .8f), new Vector3(.05f, .5f, .05f), Wood, new Vector3(-15f, 0f, 30f))
        .Add(PrimitiveType.Cube, new Vector3(.16f, 1.78f, .8f), new Vector3(.05f, .5f, .05f), Wood, new Vector3(-15f, 0f, -30f))
        .Add(PrimitiveType.Cube, new Vector3(0f, 1.12f, .5f), new Vector3(.6f, .12f, .22f), Red)
        .Add(PrimitiveType.Cube, new Vector3(-.17f, .42f, .48f), new Vector3(.1f, .85f, .1f), Brown)
        .Add(PrimitiveType.Cube, new Vector3(.17f, .42f, .48f), new Vector3(.1f, .85f, .1f), Brown)
        .Add(PrimitiveType.Cube, new Vector3(-.17f, .42f, -.5f), new Vector3(.1f, .85f, .1f), Brown)
        .Add(PrimitiveType.Cube, new Vector3(.17f, .42f, -.5f), new Vector3(.1f, .85f, .1f), Brown)
        .Build("Christmas reindeer stand-in");

    // The giant at its model size (2.4 m; the game scales it up), facing +Z.
    private static Mesh StandInClaus() => new Kit()
        .Add(PrimitiveType.Cube, new Vector3(-.17f, .5f, 0f), new Vector3(.22f, 1f, .22f), Black)
        .Add(PrimitiveType.Cube, new Vector3(.17f, .5f, 0f), new Vector3(.22f, 1f, .22f), Black)
        .Add(PrimitiveType.Capsule, new Vector3(0f, 1.42f, 0f), new Vector3(.72f, .52f, .5f), Red)
        .Add(PrimitiveType.Cube, new Vector3(0f, 1.2f, 0f), new Vector3(.74f, .1f, .52f), Black)
        .Add(PrimitiveType.Cube, new Vector3(-.5f, 1.25f, .05f), new Vector3(.15f, 1.1f, .15f), Red, new Vector3(-10f, 0f, 8f))
        .Add(PrimitiveType.Cube, new Vector3(.5f, 1.25f, .05f), new Vector3(.15f, 1.1f, .15f), Red, new Vector3(-10f, 0f, -8f))
        .Add(PrimitiveType.Sphere, new Vector3(0f, 2.05f, .02f), new Vector3(.42f, .44f, .4f), Skin)
        .Add(PrimitiveType.Sphere, new Vector3(0f, 1.88f, .14f), new Vector3(.46f, .4f, .3f), White)
        .Add(PrimitiveType.Sphere, new Vector3(-.09f, 2.1f, .2f), new Vector3(.08f, .09f, .05f), Black)
        .Add(PrimitiveType.Sphere, new Vector3(.09f, 2.1f, .2f), new Vector3(.08f, .09f, .05f), Black)
        .Add(PrimitiveType.Capsule, new Vector3(0f, 2.35f, -.06f), new Vector3(.36f, .26f, .36f), Red, new Vector3(-30f, 0f, 0f))
        .Add(PrimitiveType.Sphere, new Vector3(0f, 2.45f, -.32f), new Vector3(.12f, .12f, .12f), White)
        .Build("Christmas giant stand-in");

    // A crude Santa face on transparency when santa.png is missing.
    private static Texture2D SantaStandIn()
    {
        const int n = 128;
        var pixels = new Color32[n * n];
        for (int y = 0; y < n; y++)
        {
            for (int x = 0; x < n; x++)
            {
                float fx = (x - n * .5f) / (n * .5f), fy = (y - n * .5f) / (n * .5f);
                Color32 c = new Color32(0, 0, 0, 0);
                float head = fx * fx / .5f + (fy + .05f) * (fy + .05f) / .6f;
                if (head < 1f) c = new Color32(222, 190, 176, 255);
                if (fy < -.15f && fx * fx / .6f + (fy + .55f) * (fy + .55f) / .25f < 1f) c = new Color32(236, 236, 236, 255);
                if (fy > .45f && fy < .95f && Mathf.Abs(fx) < (.95f - fy) * 1.1f) c = new Color32(176, 16, 20, 255);
                if (fy > .38f && fy < .5f && Mathf.Abs(fx) < .62f) c = new Color32(240, 240, 240, 255);
                float eye = Mathf.Min((fx + .3f) * (fx + .3f) + (fy - .15f) * (fy - .15f) * 1.6f, (fx - .3f) * (fx - .3f) + (fy - .15f) * (fy - .15f) * 1.6f);
                if (eye < .008f) c = new Color32(60, 110, 170, 255);
                // Brows pulled down to the nose.
                if (Mathf.Abs(fy - .16f - Mathf.Abs(fx) * .4f) < .035f && Mathf.Abs(Mathf.Abs(fx) - .3f) < .2f) c = new Color32(240, 240, 240, 255);
                pixels[y * n + x] = c;
            }
        }
        var texture = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "Christmas santa stand-in", wrapMode = TextureWrapMode.Clamp };
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        made.Add(texture);
        return texture;
    }
}
