using System;
using System.Collections.Generic;
using System.IO;
using BoscaliSummer.Core.Assets;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>
/// Reads the packed meshes of the Glaive swarm dispenser and its small drones, and builds one model of each, with detail
/// levels and the dispenser's wings folded for carriage.
/// </summary>
internal static class GlaiveArt
{
    private const string Asset = "BoscaliSummer.Vanguard.glaive2d";
    private const int Levels = 3;

    // One shared atlas. All three detail levels follow the same Blender pivot for each moving part.
    internal static void Load(out GameObject carrier, out GameObject mini)
    {
        carrier = mini = null;
        GameObject body = null, drone = null;
        try
        {
            byte[] data = AssetStore.Bytes(Asset + ".lods.gz", 4 * 1024 * 1024);
            Texture2D texture = AssetStore.Texture(Asset + ".png", mipChain: true);
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (data == null || texture == null || shader == null) throw new InvalidDataException("Missing GLV-2D art or shader");
            using var reader = new BinaryReader(FastCodec.OpenCompressedReadStream(data, 0, data.Length));
            uint magic = reader.ReadUInt32();
            int version = reader.ReadInt32();
            int levelCount = reader.ReadInt32();
            if (magic != 0x44324756 || (version != 1 && version != 2) || levelCount != Levels)
                throw new InvalidDataException("Unknown GLV-2D mesh format");

            var material = new Material(shader) { name = "GLV-2D", enableInstancing = true };
            material.SetTexture(ShaderIds.BaseMap, texture);
            Texture2D normal = AssetStore.Texture(Asset + ".normal.png", mipChain: true, linear: true);
            Texture2D surface = AssetStore.Texture(Asset + ".metal.png", mipChain: true, linear: true);
            if (normal != null)
            {
                material.SetTexture(ShaderIds.BumpMap, normal);
                material.SetFloat(ShaderIds.BumpScale, .7f);
                material.EnableKeyword("_NORMALMAP");
            }
            if (surface != null)
            {
                material.SetTexture(ShaderIds.MetallicGlossMap, surface);
                material.EnableKeyword("_METALLICSPECGLOSSMAP");
            }
            material.SetFloat(ShaderIds.Smoothness, surface != null ? 1f : .36f);
            body = new GameObject("Glaive");
            drone = new GameObject("Mini");
            body.transform.SetParent(RuntimeStores.Holder, false);
            drone.transform.SetParent(RuntimeStores.Holder, false);
            var bodies = new LOD[Levels];
            var minis = new LOD[Levels];
            float[] heights = { .075f, .016f, .0005f };
            for (int level = 0; level < Levels; level++)
            {
                if (reader.ReadInt32() != 7) throw new InvalidDataException("Incomplete GLV-2D mesh");
                var parts = new List<Renderer>(6);
                for (int i = 0; i < 7; i++)
                {
                    string name = reader.ReadString();
                    Vector3 pivot = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                    Transform root = name == "Mini" ? drone.transform : body.transform;
                    Transform joint = root.Find(name);
                    if (level == 0)
                    {
                        joint = new GameObject(name).transform;
                        joint.SetParent(root, false);
                        joint.localPosition = pivot;
                    }
                    if (joint == null || joint.localPosition != pivot) throw new InvalidDataException("Inconsistent pivot " + name);
                    GameObject part = new GameObject(name + "_LOD" + level);
                    part.transform.SetParent(joint, false);
                    part.AddComponent<MeshFilter>().sharedMesh = version == 2
                        ? VanguardMesh.ReadQuantized(reader, part.name, tangents: normal != null)
                        : VanguardMesh.Read(reader, part.name, tangents: normal != null);
                    MeshRenderer renderer = part.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial = material;
                    if (level > 0) renderer.shadowCastingMode = ShadowCastingMode.Off;
                    if (name == "Mini") minis[level] = new LOD(heights[level], new Renderer[] { renderer });
                    else parts.Add(renderer);
                }
                bodies[level] = new LOD(heights[level], parts.ToArray());
            }
            SetLods(body, bodies);
            SetLods(drone, minis);
            GlaiveRig.Fold(body.transform, 90f);
            carrier = body;
            mini = drone;
        }
        catch (Exception error)
        {
            if (body != null) UnityEngine.Object.Destroy(body);
            if (drone != null) UnityEngine.Object.Destroy(drone);
            ModLog.WarnOnce("vanguard.glaive2d.art", error);
        }
    }

    private static void SetLods(GameObject root, LOD[] lods)
    {
        var group = root.AddComponent<LODGroup>();
        group.SetLODs(lods);
        group.RecalculateBounds();
    }
}

internal sealed class GlaiveRig : MonoBehaviour, ICarrierOpening
{
    private Missile carrier;
    private Transform left, right, prop, doorL, doorR;
    private float opening = -1f;

    internal static void Fold(Transform visual, float angle)
    {
        visual.Find("WingL").localRotation = Quaternion.Euler(0f, -angle, 0f);
        visual.Find("WingR").localRotation = Quaternion.Euler(0f, angle, 0f);
    }

    private void Awake()
    {
        carrier = GetComponent<Missile>();
        Transform visual = transform.Find("VanguardVisual");
        if (visual == null) { enabled = false; return; }
        left = visual.Find("WingL");
        right = visual.Find("WingR");
        prop = visual.Find("Propeller");
        doorL = visual.Find("DoorL");
        doorR = visual.Find("DoorR");
    }

    public void Open()
    {
        if (carrier == null || opening >= 0f) return;
        opening = carrier.timeSinceSpawn;
        if (HudBus.Bound && GameManager.GetLocalAircraft(out Aircraft me) && me != null && carrier.owner == me)
        {
            VanguardHudFeeds.DeclareChannel("vg.glaive2d", "GLAIVE");
            HudBus.Notice("vg.glaive2d", HudTone.Info, "GLAIVE OVER TARGET", "RELEASING SWARM");
        }
    }

    private void LateUpdate()
    {
        if (carrier == null || carrier.disabled) { enabled = false; return; }
        float age = carrier.timeSinceSpawn;
        if (left != null && right != null)
        {
            float angle = 90f * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.3f, 1.2f, age)));
            left.localRotation = Quaternion.Euler(0f, -angle, 0f);
            right.localRotation = Quaternion.Euler(0f, angle, 0f);
        }
        if (prop != null) prop.localRotation = Quaternion.Euler(0f, 0f, age * 2500f);
        if (opening < 0f || doorL == null || doorR == null) return;
        float swing = Mathf.SmoothStep(0f, 70f, (age - opening) / GlaiveSwarm.OpenSeconds);
        doorL.localRotation = Quaternion.Euler(0f, 0f, -swing);
        doorR.localRotation = Quaternion.Euler(0f, 0f, swing);
    }
}
