using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using UnityEngine;

namespace BoscaliSummer.Core.Effects.Immersion;

// Puts the pilots other people see into their side's suit: the seated one in the seat, the standing one on foot (PilotOnFoot). The
// skeleton, the animation and the renderer stay the game's, and nothing goes over the network.
internal static class PilotOutfit
{
    private static readonly Material[] materials = new Material[4];    // seated BDF and PALA, then on foot
    private static readonly List<SkinnedMeshRenderer> bodies = new List<SkinnedMeshRenderer>(4);
    private static readonly List<SkinnedMeshRenderer> dressed = new List<SkinnedMeshRenderer>(16);
    private static Mesh nativeMesh;
    private static Material nativeMaterial;

    internal static bool IsPala(FactionHQ hq) => hq != null && hq.faction != null && hq.faction.factionName == SideNames.Pala;

    internal static void Dress(Component pilot, FactionHQ hq)
    {
        if (pilot == null) return;
        bool pala = IsPala(hq);
        bodies.Clear();
        pilot.GetComponentsInChildren(true, bodies);
        foreach (SkinnedMeshRenderer body in bodies)
        {
            if (body.sharedMesh == null || body.sharedMesh.name != "pilot" || body.sharedMesh.bindposeCount != 16) continue;
            PilotAssets.Suit suit = PilotAssets.Outside(pala);
            if (suit == null) break;
            PilotAssets.OnFoot(pala);    // loaded along with the seated one, so leaving a plane costs no load
            nativeMesh = body.sharedMesh;
            nativeMaterial = body.sharedMaterial;
            body.sharedMesh = suit.Mesh;
            body.sharedMaterial = Dyed(pala ? 1 : 0, suit);
            TrackDressed(body);
            if (pilot is PilotDismounted dismounted) dismounted.gameObject.AddComponent<PilotOnFoot>().Init(dismounted, body, pala);
        }
        bodies.Clear();
    }

    private static void TrackDressed(SkinnedMeshRenderer body)
    {
        for (int i = dressed.Count - 1; i >= 0; i--)
        {
            if (dressed[i] == null) dressed.RemoveAt(i);
            else if (ReferenceEquals(dressed[i], body)) return;
        }
        dressed.Add(body);
    }

    // False when the body no longer wears ours (the art was released) or the standing suit is missing.
    internal static bool Stand(SkinnedMeshRenderer body, bool pala)
    {
        if (body == null || Array.IndexOf(materials, body.sharedMaterial) < 0) return false;
        PilotAssets.Suit suit = PilotAssets.OnFoot(pala);
        if (suit == null) return false;
        body.sharedMesh = suit.Mesh;
        body.sharedMaterial = Dyed(pala ? 3 : 2, suit);
        TrackDressed(body);
        return true;
    }

    private static Material Dyed(int side, PilotAssets.Suit suit)
    {
        if (materials[side] != null) return materials[side];
        var made = new Material(nativeMaterial) { name = suit.Mesh.name, hideFlags = HideFlags.HideAndDontSave };
        made.SetTexture(ShaderIds.BaseMap, suit.Albedo);
        made.SetTexture(ShaderIds.BumpMap, suit.Normal);
        // One map: metal in red, occlusion in green, smoothness in alpha.
        made.SetTexture(ShaderIds.MetallicGlossMap, suit.Mask);
        made.SetTexture(ShaderIds.OcclusionMap, suit.Mask);
        made.SetColor(ShaderIds.BaseColor, Color.white);
        made.SetFloat(ShaderIds.BumpScale, 1f);
        made.SetFloat(ShaderIds.Smoothness, 1f);
        made.SetFloat(ShaderIds.OcclusionStrength, 1f);
        return materials[side] = made;
    }

    // Before the art leaves memory: nobody may be left wearing a mesh that is gone.
    internal static void Release()
    {
        if (nativeMesh != null)
        {
            for (int i = 0; i < dressed.Count; i++)
            {
                SkinnedMeshRenderer body = dressed[i];
                if (body == null || body.sharedMaterial == null || Array.IndexOf(materials, body.sharedMaterial) < 0) continue;
                body.sharedMesh = nativeMesh;
                body.sharedMaterial = nativeMaterial;
            }
        }
        dressed.Clear();
        for (int i = 0; i < materials.Length; i++)
        {
            if (materials[i] != null) UnityEngine.Object.Destroy(materials[i]);
            materials[i] = null;
        }
        nativeMesh = null;
        nativeMaterial = null;
    }
}
