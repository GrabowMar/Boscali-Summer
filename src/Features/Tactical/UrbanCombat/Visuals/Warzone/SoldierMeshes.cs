using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Features.UrbanCombat.Domain;

namespace BoscaliSummer.Features.UrbanCombat.Visuals.Warzone
{
    internal static class SoldierMeshes
    {
        public const int LodCount = 2;

        private const int CellUniform = 0;
        private const int CellGear = 1;
        private const int CellSkin = 2;
        private const int CellHelmet = 3;
        private const int CellBoots = 4;
        private const int CellMetal = 5;
        private const int CellArmband = 6;
        private const int CellPack = 7;

        private static Mesh[,] meshes;
        private static readonly Dictionary<int, Material> materials = new Dictionary<int, Material>(4);
        private static readonly List<Texture2D> textures = new List<Texture2D>(4);
        private static Shader cachedShader;

        public static bool TryGet(SoldierPose pose, int lod, out Mesh mesh)
        {
            mesh = null;
            int p = (int)pose;
            if (p < 0 || p >= SoldierPoseTable.Count || lod < 0 || lod >= LodCount) return false;
            EnsureBuilt();
            mesh = meshes[p, lod];
            return mesh != null;
        }

        public static Material MaterialFor(FactionHQ owner)
        {
            int key = owner != null ? owner.GetInstanceID() : 0;
            if (materials.TryGetValue(key, out Material cached) && cached != null)
                return cached;

            if (materials.Count >= 4)
            {
                // Keep at most 4 faction materials; reuse the first slot if exceeded.
                foreach (Material existing in materials.Values)
                    if (existing != null) return existing;
            }

            Shader shader = FindLitShader();
            if (shader == null) return null;

            Color factionColor = new Color(0.55f, 0.55f, 0.45f, 1f);
            if (owner != null && owner.faction != null)
            {
                factionColor = owner.faction.color;
                factionColor.a = 1f;
            }

            Texture2D palette = CreatePaletteTexture(factionColor);
            textures.Add(palette);

            var mat = new Material(shader)
            {
                name = "BoscaliSummer.Soldier." + key,
                color = Color.white,
                enableInstancing = true,
                hideFlags = HideFlags.HideAndDontSave
            };
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", palette);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", palette);
            mat.mainTexture = palette;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.white);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.1f);
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0.1f);
            materials[key] = mat;
            return mat;
        }

        public static void Release()
        {
            if (meshes != null)
            {
                for (int p = 0; p < SoldierPoseTable.Count; p++)
                {
                    for (int l = 0; l < LodCount; l++)
                    {
                        if (meshes[p, l] != null) UnityEngine.Object.Destroy(meshes[p, l]);
                        meshes[p, l] = null;
                    }
                }
                meshes = null;
            }
            foreach (Material mat in materials.Values)
                if (mat != null) UnityEngine.Object.Destroy(mat);
            materials.Clear();
            for (int i = 0; i < textures.Count; i++)
                if (textures[i] != null) UnityEngine.Object.Destroy(textures[i]);
            textures.Clear();
            cachedShader = null;
        }

        private static Shader FindLitShader()
        {
            if (cachedShader != null) return cachedShader;
            if (UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline != null)
                cachedShader = Shader.Find("Universal Render Pipeline/Lit");
            if (cachedShader == null) cachedShader = Shader.Find("Standard");
            return cachedShader;
        }

        private static Texture2D CreatePaletteTexture(Color factionColor)
        {
            Color uniform = Color.Lerp(new Color(0.28f, 0.32f, 0.22f, 1f), factionColor, 0.14f);
            uniform.a = 1f;
            Color gear = new Color(uniform.r * 0.7f, uniform.g * 0.7f, uniform.b * 0.7f, 1f);
            Color helmet = new Color(uniform.r * 0.8f, uniform.g * 0.8f, uniform.b * 0.8f, 1f);
            Color skin = new Color(0.72f, 0.55f, 0.42f, 1f);
            Color boots = new Color(0.10f, 0.10f, 0.10f, 1f);
            Color metal = new Color(0.12f, 0.12f, 0.13f, 1f);
            Color armband = new Color(factionColor.r, factionColor.g, factionColor.b, 1f);
            Color pack = new Color(0.30f, 0.28f, 0.20f, 1f);

            var px = new Color[16];
            for (int i = 0; i < px.Length; i++) px[i] = uniform;
            px[CellUniform] = uniform;
            px[CellGear] = gear;
            px[CellSkin] = skin;
            px[CellHelmet] = helmet;
            px[CellBoots] = boots;
            px[CellMetal] = metal;
            px[CellArmband] = armband;
            px[CellPack] = pack;

            var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false)
            {
                name = "BoscaliSummer.SoldierPalette",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            tex.SetPixels(px);
            tex.Apply(false, true);
            return tex;
        }

        private static void EnsureBuilt()
        {
            if (meshes != null) return;
            meshes = new Mesh[SoldierPoseTable.Count, LodCount];
            var builder = new MeshBuilder();
            for (int p = 0; p < SoldierPoseTable.Count; p++)
            {
                SoldierPose pose = (SoldierPose)p;
                PoseSpec spec = SoldierPoseTable.Get(pose);
                meshes[p, 0] = BuildLod0(builder, pose, spec);
                meshes[p, 1] = BuildLod1(builder, pose, spec);
            }
        }

        private static Mesh BuildLod0(MeshBuilder b, SoldierPose pose, PoseSpec spec)
        {
            b.Clear();
            const float pelvisY = 0.90f;

            // Left & right legs (hip+ swings forward -> -X rotation; knee+ bends shin back -> +X rotation).
            AddLegLod0(b, -0.10f, pelvisY, spec.HipL, spec.KneeL);
            AddLegLod0(b, 0.10f, pelvisY, spec.HipR, spec.KneeR);

            // Pelvis + torso + pack + head/helmet.
            Quaternion torsoRot = Quaternion.Euler(spec.TorsoLean, 0f, 0f);
            Vector3 pelvisPos = new Vector3(0f, pelvisY, 0f);
            b.AddBox(pelvisPos, torsoRot, new Vector3(0.32f, 0.16f, 0.20f), CellUniform);

            Vector3 torsoCenter = pelvisPos + torsoRot * new Vector3(0f, 0.26f, 0f);
            b.AddBox(torsoCenter, torsoRot, new Vector3(0.36f, 0.42f, 0.22f), CellGear);

            Vector3 packCenter = pelvisPos + torsoRot * new Vector3(0f, 0.28f, -0.18f);
            b.AddBox(packCenter, torsoRot, new Vector3(0.26f, 0.34f, 0.14f), CellPack);

            Vector3 headCenter = pelvisPos + torsoRot * new Vector3(0f, 0.59f, 0.01f);
            b.AddBox(headCenter, torsoRot, new Vector3(0.18f, 0.20f, 0.20f), CellSkin);
            b.AddHelmet8(headCenter + torsoRot * new Vector3(0f, 0.03f, 0f), torsoRot, 0.13f, 0.15f, CellHelmet);

            // Arms from shoulders.
            AddArmLod0(b, pelvisPos, torsoRot, -0.22f, spec.ShoulderL, spec.ElbowL, true);
            AddArmLod0(b, pelvisPos, torsoRot, 0.22f, spec.ShoulderR, spec.ElbowR, false);

            // Rifle when held/shouldered (Down rifle added after body pitch so it rests on ground).
            if (pose != SoldierPose.Down)
            {
                if (spec.RifleShouldered)
                {
                    Vector3 riflePos = pelvisPos + torsoRot * new Vector3(0.08f, 0.34f, 0.36f);
                    Quaternion rifleRot = Quaternion.Euler(spec.TorsoLean * 0.2f, 0f, 0f);
                    AddRifleLod0(b, riflePos, rifleRot);
                }
                else
                {
                    Vector3 riflePos = pelvisPos + torsoRot * new Vector3(0.04f, 0.18f, 0.24f);
                    Quaternion rifleRot = torsoRot * Quaternion.Euler(25f, -35f, 0f);
                    AddRifleLod0(b, riflePos, rifleRot);
                }
            }

            if (Mathf.Abs(spec.BodyPitch) > 0.01f)
                b.RotateAround(pelvisPos, Quaternion.Euler(spec.BodyPitch, 0f, 0f));

            if (pose == SoldierPose.Down)
            {
                float minBodyY = b.MinY();
                AddRifleLod0(b, new Vector3(0.36f, minBodyY + 0.05f, 0.08f), Quaternion.Euler(0f, 22f, 90f));
            }

            b.GroundToZero();
            return b.ToMesh("BoscaliSummer.Soldier." + pose + ".LOD0");
        }

        private static Mesh BuildLod1(MeshBuilder b, SoldierPose pose, PoseSpec spec)
        {
            b.Clear();
            const float pelvisY = 0.90f;
            Quaternion legRot = Quaternion.Euler(-(spec.HipL + spec.HipR) * 0.35f, 0f, 0f);
            Vector3 pelvisPos = new Vector3(0f, pelvisY, 0f);
            b.AddBox(pelvisPos + legRot * new Vector3(0f, -0.44f, 0f), legRot, new Vector3(0.32f, 0.88f, 0.20f), CellUniform);

            Quaternion torsoRot = Quaternion.Euler(spec.TorsoLean, 0f, 0f);
            b.AddBox(pelvisPos + torsoRot * new Vector3(0f, 0.26f, 0f), torsoRot, new Vector3(0.38f, 0.52f, 0.24f), CellGear);
            b.AddBox(pelvisPos + torsoRot * new Vector3(0f, 0.62f, 0f), torsoRot, new Vector3(0.22f, 0.24f, 0.22f), CellHelmet);

            if (pose != SoldierPose.Down)
            {
                Vector3 riflePos = spec.RifleShouldered
                    ? pelvisPos + torsoRot * new Vector3(0.08f, 0.34f, 0.34f)
                    : pelvisPos + torsoRot * new Vector3(0.04f, 0.18f, 0.24f);
                Quaternion rifleRot = spec.RifleShouldered
                    ? Quaternion.Euler(spec.TorsoLean * 0.2f, 0f, 0f)
                    : torsoRot * Quaternion.Euler(25f, -35f, 0f);
                b.AddBox(riflePos, rifleRot, new Vector3(0.06f, 0.10f, 0.82f), CellMetal);
            }

            if (Mathf.Abs(spec.BodyPitch) > 0.01f)
                b.RotateAround(pelvisPos, Quaternion.Euler(spec.BodyPitch, 0f, 0f));

            if (pose == SoldierPose.Down)
            {
                float minBodyY = b.MinY();
                b.AddBox(new Vector3(0.36f, minBodyY + 0.04f, 0.08f), Quaternion.Euler(0f, 22f, 90f),
                    new Vector3(0.06f, 0.10f, 0.82f), CellMetal);
            }

            b.GroundToZero();
            return b.ToMesh("BoscaliSummer.Soldier." + pose + ".LOD1");
        }

        private static void AddLegLod0(MeshBuilder b, float hipX, float pelvisY, float hipDeg, float kneeDeg)
        {
            const float thighLen = 0.42f;
            const float shinLen = 0.42f;
            Vector3 hipPos = new Vector3(hipX, pelvisY - 0.04f, 0f);
            Quaternion thighRot = Quaternion.Euler(-hipDeg, 0f, 0f);
            Vector3 thighMid = hipPos + thighRot * new Vector3(0f, -thighLen * 0.5f, 0f);
            b.AddBox(thighMid, thighRot, new Vector3(0.14f, thighLen, 0.15f), CellUniform);

            Vector3 kneePos = hipPos + thighRot * new Vector3(0f, -thighLen, 0f);
            Quaternion shinRot = Quaternion.Euler(-hipDeg + kneeDeg, 0f, 0f);
            Vector3 shinMid = kneePos + shinRot * new Vector3(0f, -shinLen * 0.5f, 0f);
            b.AddBox(shinMid, shinRot, new Vector3(0.12f, shinLen, 0.13f), CellUniform);

            Vector3 anklePos = kneePos + shinRot * new Vector3(0f, -shinLen, 0.03f);
            b.AddBox(anklePos, shinRot, new Vector3(0.12f, 0.10f, 0.22f), CellBoots);
        }

        private static void AddArmLod0(
            MeshBuilder b, Vector3 pelvisPos, Quaternion torsoRot, float shoulderX,
            float shoulderDeg, float elbowDeg, bool armband)
        {
            const float upperLen = 0.28f;
            const float foreLen = 0.26f;
            Vector3 shoulderPos = pelvisPos + torsoRot * new Vector3(shoulderX, 0.44f, 0f);
            Quaternion upperRot = torsoRot * Quaternion.Euler(-shoulderDeg, 0f, 0f);
            b.AddBox(shoulderPos + upperRot * new Vector3(0f, -upperLen * 0.5f, 0f),
                upperRot, new Vector3(0.10f, upperLen, 0.10f), armband ? CellArmband : CellUniform);

            Vector3 elbowPos = shoulderPos + upperRot * new Vector3(0f, -upperLen, 0f);
            Quaternion foreRot = torsoRot * Quaternion.Euler(-shoulderDeg - elbowDeg, 0f, 0f);
            b.AddBox(elbowPos + foreRot * new Vector3(0f, -foreLen * 0.5f, 0f),
                foreRot, new Vector3(0.09f, foreLen, 0.09f), CellUniform);
        }

        private static void AddRifleLod0(MeshBuilder b, Vector3 center, Quaternion rot)
        {
            b.AddBox(center, rot, new Vector3(0.055f, 0.085f, 0.52f), CellMetal);
            b.AddBox(center + rot * new Vector3(0f, 0.015f, 0.40f), rot, new Vector3(0.030f, 0.030f, 0.32f), CellMetal);
            b.AddBox(center + rot * new Vector3(0f, -0.09f, 0.06f), rot * Quaternion.Euler(14f, 0f, 0f),
                new Vector3(0.038f, 0.14f, 0.065f), CellMetal);
        }

        private sealed class MeshBuilder
        {
            private readonly List<Vector3> verts = new List<Vector3>(512);
            private readonly List<Vector2> uvs = new List<Vector2>(512);
            private readonly List<int> tris = new List<int>(1024);

            public void Clear()
            {
                verts.Clear();
                uvs.Clear();
                tris.Clear();
            }

            public float MinY()
            {
                if (verts.Count == 0) return 0f;
                float min = verts[0].y;
                for (int i = 1; i < verts.Count; i++)
                    if (verts[i].y < min) min = verts[i].y;
                return min;
            }

            public void RotateAround(Vector3 pivot, Quaternion rot)
            {
                for (int i = 0; i < verts.Count; i++)
                    verts[i] = pivot + rot * (verts[i] - pivot);
            }

            public void GroundToZero()
            {
                float min = MinY();
                if (Mathf.Abs(min) < 1e-5f) return;
                for (int i = 0; i < verts.Count; i++)
                {
                    Vector3 v = verts[i];
                    v.y -= min;
                    verts[i] = v;
                }
            }

            public void AddBox(Vector3 center, Quaternion rot, Vector3 size, int cell)
            {
                Vector3 half = size * 0.5f;
                Vector2 uv = CellUv(cell);
                AddFace(center, rot, half, Vector3.up, Vector3.right, Vector3.forward, uv);
                AddFace(center, rot, half, Vector3.down, Vector3.forward, Vector3.right, uv);
                AddFace(center, rot, half, Vector3.right, Vector3.forward, Vector3.up, uv);
                AddFace(center, rot, half, Vector3.left, Vector3.up, Vector3.forward, uv);
                AddFace(center, rot, half, Vector3.forward, Vector3.up, Vector3.right, uv);
                AddFace(center, rot, half, Vector3.back, Vector3.right, Vector3.up, uv);
            }

            public void AddHelmet8(Vector3 center, Quaternion rot, float radius, float height, int cell)
            {
                const int sides = 8;
                Vector2 uv = CellUv(cell);
                int ringStart = verts.Count;
                for (int i = 0; i < sides; i++)
                {
                    float a = i * (Mathf.PI * 2f / sides);
                    float c = Mathf.Cos(a);
                    float s = Mathf.Sin(a);
                    verts.Add(center + rot * new Vector3(c * radius, 0f, s * radius));
                    verts.Add(center + rot * new Vector3(c * radius * 0.72f, height, s * radius * 0.72f));
                    uvs.Add(uv);
                    uvs.Add(uv);
                }
                for (int i = 0; i < sides; i++)
                {
                    int next = (i + 1) % sides;
                    int b0 = ringStart + i * 2;
                    int t0 = b0 + 1;
                    int b1 = ringStart + next * 2;
                    int t1 = b1 + 1;
                    tris.Add(b0); tris.Add(t0); tris.Add(t1);
                    tris.Add(b0); tris.Add(t1); tris.Add(b1);
                }
                int topCenter = verts.Count;
                verts.Add(center + rot * new Vector3(0f, height + 0.025f, 0f));
                uvs.Add(uv);
                for (int i = 0; i < sides; i++)
                {
                    int next = (i + 1) % sides;
                    tris.Add(ringStart + i * 2 + 1);
                    tris.Add(topCenter);
                    tris.Add(ringStart + next * 2 + 1);
                }
            }

            private void AddFace(Vector3 center, Quaternion rot, Vector3 half, Vector3 normal, Vector3 u, Vector3 v, Vector2 uv)
            {
                int start = verts.Count;
                for (int i = 0; i < 4; i++)
                {
                    float su = (i == 1 || i == 2) ? 1f : -1f;
                    float sv = i >= 2 ? 1f : -1f;
                    verts.Add(center + rot * Vector3.Scale(normal + u * su + v * sv, half));
                    uvs.Add(uv);
                }
                tris.Add(start); tris.Add(start + 3); tris.Add(start + 2);
                tris.Add(start); tris.Add(start + 2); tris.Add(start + 1);
            }

            private static Vector2 CellUv(int cell)
            {
                int col = cell & 3;
                int row = (cell >> 2) & 3;
                return new Vector2((col + 0.5f) / 4f, (row + 0.5f) / 4f);
            }

            public Mesh ToMesh(string name)
            {
                var mesh = new Mesh { name = name };
                mesh.SetVertices(verts);
                mesh.SetUVs(0, uvs);
                mesh.SetTriangles(tris, 0);
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                mesh.UploadMeshData(true);
                return mesh;
            }
        }
    }
}
