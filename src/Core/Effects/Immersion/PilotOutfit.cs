using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using UnityEngine;

namespace BoscaliSummer.Core.Effects.Immersion;

// Puts the pilots other people see, seated or ejected, into their side's suit. The skeleton, the animation and the renderer stay the
// game's, so nothing but one mesh and one shared material per side changes, and nothing goes over the network.
internal static class PilotOutfit
{
    private static readonly Material[] materials = new Material[2];
    private static readonly List<SkinnedMeshRenderer> bodies = new List<SkinnedMeshRenderer>(4);
    private static Mesh nativeMesh;
    private static Material nativeMaterial;

    internal static bool IsPala(FactionHQ hq) => hq != null && hq.faction != null && hq.faction.factionName == SideNames.Pala;

    internal static void Dress(Component pilot, FactionHQ hq)
    {
        if (pilot == null) return;
        bool pala = IsPala(hq);
        pilot.GetComponentsInChildren(true, bodies);
        foreach (SkinnedMeshRenderer body in bodies)
        {
            if (body.sharedMesh == null || body.sharedMesh.name != "pilot" || body.sharedMesh.bindposeCount != 16) continue;
            PilotAssets.Suit suit = PilotAssets.Outside(pala);
            if (suit == null) break;
            nativeMesh = body.sharedMesh;
            nativeMaterial = body.sharedMaterial;
            body.sharedMesh = suit.Mesh;
            body.sharedMaterial = Dyed(pala ? 1 : 0, suit);
        }
        bodies.Clear();
    }

    private static Material Dyed(int side, PilotAssets.Suit suit)
    {
        if (materials[side] != null) return materials[side];
        var made = new Material(nativeMaterial) { name = suit.Mesh.name, hideFlags = HideFlags.HideAndDontSave };
        made.SetTexture(ShaderIds.BaseMap, suit.Albedo);
        made.SetTexture(ShaderIds.BumpMap, suit.Normal);
        // One map: metal in red, occlusion in green, smoothness in alpha.
        made.SetTexture("_MetallicGlossMap", suit.Mask);
        made.SetTexture("_OcclusionMap", suit.Mask);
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
            foreach (SkinnedMeshRenderer body in UnityEngine.Object.FindObjectsByType<SkinnedMeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (body.sharedMaterial == null || Array.IndexOf(materials, body.sharedMaterial) < 0) continue;
                body.sharedMesh = nativeMesh;
                body.sharedMaterial = nativeMaterial;
            }
        for (int i = 0; i < materials.Length; i++)
        {
            if (materials[i] != null) UnityEngine.Object.Destroy(materials[i]);
            materials[i] = null;
        }
        nativeMesh = null;
        nativeMaterial = null;
    }
}
