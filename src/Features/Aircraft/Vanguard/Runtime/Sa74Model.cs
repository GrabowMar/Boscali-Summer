using System.IO;
using System.IO.Compression;
using UnityEngine;
using BoscaliSummer.Core.Assets;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal static class Sa74Model
    {
        private const string LodResource = "BoscaliSummer.Vanguard.sa74n.lods.gz";
        private const uint LodMagic = 0x4C374153;
        private static readonly float[] LodHeights = { 0.06f, 0.015f, 0.002f };
        private static GameObject template;
        private static LodMesh[][] distantMeshes;

        private readonly struct LodMesh
        {
            public readonly string Part;
            public readonly Mesh Geometry;

            public LodMesh(string part, Mesh geometry)
            {
                Part = part;
                Geometry = geometry;
            }
        }

        public static GameObject Attach(Transform parent)
        {
            if (template == null) template = Load();
            GameObject copy = UnityEngine.Object.Instantiate(template, parent, false);
            copy.name = "VanguardVisual";
            copy.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            copy.transform.localScale = Vector3.one;
            AttachLods(copy);
            foreach (Transform child in copy.GetComponentsInChildren<Transform>(true)) child.gameObject.layer = parent.gameObject.layer;
            return copy;
        }

        private static GameObject Load()
        {
            AssetBundle bundle = ModAssets.Bundle("BoscaliSummer.Vanguard.sa74n.bundle", 32 * 1024 * 1024);
            GameObject art = bundle == null ? null : bundle.LoadAsset<GameObject>("SA74N_Art");
            if (art == null) throw new InvalidDataException("SA-74N artwork is missing.");
            ModAssets.UseGameShaders(art);
            distantMeshes = LoadLods();
            return art;
        }

        private static void AttachLods(GameObject root)
        {
            var levels = new LOD[LodHeights.Length];
            levels[0] = new LOD(LodHeights[0], root.GetComponentsInChildren<MeshRenderer>(true));
            for (int level = 1; level < levels.Length; level++)
            {
                LodMesh[] parts = distantMeshes[level - 1];
                var renderers = new Renderer[parts.Length];
                for (int i = 0; i < parts.Length; i++)
                {
                    LodMesh part = parts[i];
                    Transform source = root.transform.Find(part.Part);
                    if (source == null || !source.TryGetComponent(out MeshRenderer original))
                        throw new InvalidDataException("SA-74N LOD material part is missing: " + part.Part);
                    var child = new GameObject(part.Part + "_LOD" + level);
                    Transform transform = child.transform;
                    transform.SetParent(root.transform, false);
                    transform.SetLocalPositionAndRotation(source.localPosition, source.localRotation);
                    transform.localScale = source.localScale;
                    child.AddComponent<MeshFilter>().sharedMesh = part.Geometry;
                    var renderer = child.AddComponent<MeshRenderer>();
                    renderer.sharedMaterials = original.sharedMaterials;
                    renderer.shadowCastingMode = original.shadowCastingMode;
                    renderer.receiveShadows = original.receiveShadows;
                    renderers[i] = renderer;
                }
                levels[level] = new LOD(LodHeights[level], renderers);
            }
            var group = root.AddComponent<LODGroup>();
            group.SetLODs(levels);
            group.RecalculateBounds();
        }

        private static LodMesh[][] LoadLods()
        {
            using Stream bytes = typeof(Sa74Model).Assembly.GetManifestResourceStream(LodResource);
            if (bytes == null) throw new InvalidDataException("SA-74N distant geometry is missing.");
            using var reader = new BinaryReader(new GZipStream(bytes, CompressionMode.Decompress));
            if (reader.ReadUInt32() != LodMagic || reader.ReadInt32() != 1 || reader.ReadInt32() != LodHeights.Length - 1)
                throw new InvalidDataException("Invalid SA-74N LOD mesh.");
            var levels = new LodMesh[LodHeights.Length - 1][];
            for (int level = 0; level < levels.Length; level++)
            {
                levels[level] = new LodMesh[reader.ReadInt32()];
                for (int i = 0; i < levels[level].Length; i++)
                {
                    string name = reader.ReadString();
                    levels[level][i] = new LodMesh(name, ReadMesh(reader, name + "_LOD" + (level + 1)));
                }
            }
            return levels;
        }

        private static Mesh ReadMesh(BinaryReader reader, string name)
        {
            int vertexCount = reader.ReadInt32();
            int indexCount = reader.ReadInt32();
            var positions = new Vector3[vertexCount];
            var normals = new Vector3[vertexCount];
            var uv = new Vector2[vertexCount];
            var indices = new int[indexCount];
            for (int i = 0; i < vertexCount; i++)
            {
                positions[i] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                normals[i] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                uv[i] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            }
            for (int i = 0; i < indexCount; i++) indices[i] = reader.ReadInt32();
            var mesh = new Mesh { name = name, vertices = positions, normals = normals, uv = uv, triangles = indices };
            mesh.UploadMeshData(true);
            return mesh;
        }
    }
}
