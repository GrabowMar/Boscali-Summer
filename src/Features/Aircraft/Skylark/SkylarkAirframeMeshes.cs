using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Features.Skylark
{
    /// <summary>
    /// Replaces Skylark exterior prefab meshes and attaches mid/far LOD meshes from the embedded
    /// <c>BoscaliSummer.Skylark.Airframe</c> archive while preserving original meshes for colliders.
    /// </summary>
    internal static class SkylarkAirframeMeshes
    {
        private const string ResourceName = "BoscaliSummer.Skylark.Airframe";
        private const uint Magic = 0x31414B53; // "SKA1"
        private const int FormatVersion = 1;

        internal static readonly Dictionary<Transform, Mesh> OriginalMeshes = new Dictionary<Transform, Mesh>();
        private static bool loggedMissing;

        internal static void ClearOriginalMeshes() => OriginalMeshes.Clear();

        internal static void Apply(Transform model, Dictionary<string, Transform> nodes)
        {
            if (GameManager.IsHeadless || model == null || nodes == null) return;

            OriginalMeshes.Clear();
            try
            {
                using Stream stream = typeof(SkylarkAirframeMeshes).Assembly.GetManifestResourceStream(ResourceName);
                if (stream == null)
                {
                    if (!loggedMissing)
                    {
                        loggedMissing = true;
                        Debug.LogWarning("[Skylark] Missing embedded airframe mesh archive; keeping prefab meshes.");
                    }
                    return;
                }

                var byMeshName = new Dictionary<string, List<MeshFilter>>(StringComparer.Ordinal);
                foreach (Transform node in nodes.Values)
                {
                    if (node == null || !node.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null) continue;
                    string key = filter.sharedMesh.name;
                    if (!byMeshName.TryGetValue(key, out List<MeshFilter> list))
                    {
                        list = new List<MeshFilter>();
                        byMeshName[key] = list;
                    }
                    list.Add(filter);
                }

                using var reader = new BinaryReader(new GZipStream(stream, CompressionMode.Decompress));
                uint magic = reader.ReadUInt32();
                if (magic != Magic) throw new InvalidDataException("Invalid Skylark airframe mesh magic: 0x" + magic.ToString("X8"));
                int version = reader.ReadInt32();
                if (version != FormatVersion) throw new InvalidDataException("Unsupported Skylark airframe mesh version: " + version);
                int count = reader.ReadInt32();

                int applied = 0;
                for (int i = 0; i < count; i++)
                {
                    string meshName = reader.ReadString();
                    byte tier = reader.ReadByte();
                    int vertexCount = reader.ReadInt32();
                    var positions = new Vector3[vertexCount];
                    for (int v = 0; v < vertexCount; v++)
                        positions[v] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                    var normals = new Vector3[vertexCount];
                    for (int v = 0; v < vertexCount; v++)
                        normals[v] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                    int uvChannels = reader.ReadInt32();
                    var uvs = new Vector2[uvChannels][];
                    for (int ch = 0; ch < uvChannels; ch++)
                    {
                        var channel = new Vector2[vertexCount];
                        for (int v = 0; v < vertexCount; v++)
                            channel[v] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                        uvs[ch] = channel;
                    }
                    int indexCount = reader.ReadInt32();
                    var indices = new int[indexCount];
                    for (int k = 0; k < indexCount; k++)
                        indices[k] = reader.ReadInt32();

                    if (!byMeshName.TryGetValue(meshName, out List<MeshFilter> targets)) continue;

                    var mesh = new Mesh
                    {
                        name = "BS_Skylark_" + meshName + "_T" + tier,
                        hideFlags = HideFlags.DontUnloadUnusedAsset
                    };
                    if (vertexCount > 65535) mesh.indexFormat = IndexFormat.UInt32;
                    mesh.SetVertices(positions);
                    mesh.SetNormals(normals);
                    for (int ch = 0; ch < uvChannels; ch++)
                        mesh.SetUVs(ch, uvs[ch]);
                    mesh.SetTriangles(indices, 0);
                    mesh.RecalculateBounds();
                    mesh.RecalculateTangents();

                    if (tier == 0)
                    {
                        for (int t = 0; t < targets.Count; t++)
                        {
                            MeshFilter filter = targets[t];
                            if (!filter.name.EndsWith("_LOD", StringComparison.Ordinal))
                                OriginalMeshes[filter.transform] = filter.sharedMesh;
                            filter.sharedMesh = mesh;
                        }
                        applied++;
                    }
                    else if (tier == 1)
                    {
                        for (int t = 0; t < targets.Count; t++)
                        {
                            Transform parent = targets[t].transform;
                            string midName = "LodMid_" + parent.name;
                            if (nodes.ContainsKey(midName)) continue;
                            nodes[midName] = AttachLodChild(midName, parent, parent, mesh, Vector3.zero, Quaternion.identity, Vector3.one);
                        }
                        applied++;
                    }
                    else if (tier == 2)
                    {
                        for (int t = 0; t < targets.Count; t++)
                        {
                            Transform sourceNode = targets[t].transform;
                            string farName = sourceNode.name == "SkylarkVisuals" ? "BS_Skylark_LOD" : sourceNode.name + "_LOD";
                            if (nodes.ContainsKey(farName)) continue;
                            nodes[farName] = AttachLodChild(farName, sourceNode.parent, sourceNode, mesh,
                                sourceNode.localPosition, sourceNode.localRotation, sourceNode.localScale);
                        }
                        applied++;
                    }
                }

                string msg = "[Skylark] airframe meshes applied: " + applied;
                if (SkylarkModule.Log != null) SkylarkModule.Log.LogInfo(msg);
                else Debug.Log(msg);
            }
            catch (Exception ex)
            {
                OriginalMeshes.Clear();
                string msg = "[Skylark] Airframe mesh override failed; keeping prefab meshes: " + ex;
                if (SkylarkModule.Log != null) SkylarkModule.Log.LogWarning(msg);
                else Debug.LogWarning(msg);
            }
        }

        private static Transform AttachLodChild(string name, Transform parent, Transform styleSource, Mesh mesh,
            Vector3 localPosition, Quaternion localRotation, Vector3 localScale)
        {
            var go = new GameObject(name) { layer = styleSource.gameObject.layer };
            Transform t = go.transform;
            t.SetParent(parent, false);
            t.SetLocalPositionAndRotation(localPosition, localRotation);
            t.localScale = localScale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = go.AddComponent<MeshRenderer>();
            if (styleSource.TryGetComponent(out Renderer srcRenderer) && srcRenderer != null)
            {
                renderer.sharedMaterials = srcRenderer.sharedMaterials;
                renderer.receiveShadows = srcRenderer.receiveShadows;
            }
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            return t;
        }
    }
}
