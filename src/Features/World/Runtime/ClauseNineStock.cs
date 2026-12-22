using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace BoscaliSummer.Features.World.Runtime;

// The game's own things that stand about aboard: trucks, carriers, containers, bombs. Only their looks are copied, so nothing of them
// drives, shoots or counts as a unit, and the map carries no model of them. What stops a walker there is part of the rooms.
internal static class ClauseNineStock
{
    private const float Smallest = .012f;   // of the screen's height

    // Each spot is named after a unit and marks the middle of the floor it stands on.
    public static int Place(Transform spots)
    {
        int placed = 0;
        foreach (Transform spot in spots)
        {
            if (Encyclopedia.Lookup.TryGetValue(spot.name, out UnitDefinition type) && type.unitPrefab != null)
            {
                Copy(type.unitPrefab.transform, spot);
                placed++;
            }
            else ModLog.WarnOnce("ClauseNineStock." + spot.name, "the game has no " + spot.name);
        }
        return placed;
    }

    public static Bounds Copy(Transform source, Transform spot)
    {
        var far = new HashSet<Renderer>();      // the simpler models for a distance
        foreach (LODGroup group in source.GetComponentsInChildren<LODGroup>(true))
        {
            LOD[] levels = group.GetLODs();
            foreach (LOD level in levels.Skip(1)) far.UnionWith(level.renderers);
            if (levels.Length > 0) far.ExceptWith(levels[0].renderers);
        }

        var looks = new List<Renderer>();
        var all = new Bounds();
        foreach (MeshRenderer from in source.GetComponentsInChildren<MeshRenderer>(true))
        {
            MeshFilter shape = from.GetComponent<MeshFilter>();
            if (!from.enabled || far.Contains(from) || shape == null || shape.sharedMesh == null || Hidden(from.transform, source)) continue;
            Matrix4x4 at = source.worldToLocalMatrix * from.transform.localToWorldMatrix;
            var part = new GameObject(from.name);
            part.transform.SetParent(spot, false);
            part.transform.SetLocalPositionAndRotation(at.GetColumn(3), at.rotation);
            part.transform.localScale = at.lossyScale;
            part.AddComponent<MeshFilter>().sharedMesh = shape.sharedMesh;
            var look = part.AddComponent<MeshRenderer>();
            look.sharedMaterials = from.sharedMaterials;
            Bounds box = shape.sharedMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = at.MultiplyPoint3x4(box.center + Vector3.Scale(box.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1)));
                if (looks.Count == 0 && i == 0) all = new Bounds(corner, Vector3.zero);
                else all.Encapsulate(corner);
            }
            looks.Add(look);
        }
        if (looks.Count == 0) return all;

        var foot = new Vector3(all.center.x, all.min.y, all.center.z);
        foreach (Renderer look in looks) look.transform.localPosition -= foot;
        var cull = spot.gameObject.AddComponent<LODGroup>();
        cull.SetLODs(new[] { new LOD(Smallest, looks.ToArray()) });
        cull.RecalculateBounds();
        return all;
    }

    private static bool Hidden(Transform part, Transform root)
    {
        for (; part != root; part = part.parent)
            if (!part.gameObject.activeSelf) return true;
        return false;
    }
}
