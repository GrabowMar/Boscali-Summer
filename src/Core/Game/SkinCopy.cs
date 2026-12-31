using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Core.Game;

internal static class SkinCopy
{
    // The visible skin of an aircraft, or of one part of it, copied as plain renderers in the pose it is in: nothing that runs.
    internal static GameObject Of(Transform from, Transform parent, string name)
    {
        var lower = new HashSet<Renderer>();
        foreach (LODGroup group in from.root.GetComponentsInChildren<LODGroup>(true))
        {
            LOD[] lods = group.GetLODs();
            for (int i = 1; i < lods.Length; i++)
                foreach (Renderer r in lods[i].renderers) if (r != null) lower.Add(r);
            if (lods.Length > 0) foreach (Renderer r in lods[0].renderers) lower.Remove(r);
        }
        var root = new GameObject(name);
        root.transform.SetParent(parent, false);
        int layer = parent.gameObject.layer;
        root.layer = layer;
        foreach (MeshRenderer source in from.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (!source.enabled || lower.Contains(source) || !source.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null ||
                Hidden(source.transform, from)) continue;
            Matrix4x4 at = from.worldToLocalMatrix * source.transform.localToWorldMatrix;
            var piece = new GameObject(source.name) { layer = layer };
            piece.transform.SetParent(root.transform, false);
            piece.transform.SetLocalPositionAndRotation(at.GetPosition(), at.rotation);
            piece.transform.localScale = at.lossyScale;
            piece.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
            piece.AddComponent<MeshRenderer>().sharedMaterials = source.sharedMaterials;
        }
        return root;
    }

    private static bool Hidden(Transform part, Transform from)
    {
        for (Transform t = part; t != null && t != from; t = t.parent)
            if (!t.gameObject.activeSelf || t.name.StartsWith("groundSupportEquipment", System.StringComparison.Ordinal)) return true;
        return false;
    }
}
