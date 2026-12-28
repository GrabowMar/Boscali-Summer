using System;
using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// Checks several times a second which aircraft the fallen ace director wants in the ghost look, dresses those and
/// undresses the rest; also closes Hell portals on a scene change.
/// </summary>
internal sealed class RadGhostWatcher : ISceneService
{
    public static Func<GameObject[]> ExtraTargets;

    private List<RadGhostLook.Handle> worn = new List<RadGhostLook.Handle>(), kept = new List<RadGhostLook.Handle>();

    public void ResetForScene()
    {
        ClearWorn();
        HellPortal.CloseAll();
        HellArmy.Clear();
    }

    internal void Poll()
    {
        kept.Clear();
        GameObject[] extra = ExtraTargets != null ? ExtraTargets() : null;
        if (extra != null)
        {
            for (int i = 0; i < extra.Length; i++)
            {
                GameObject go = extra[i];
                if (go != null) Wear(go, RadGhostLook.Profile.Aircraft);
            }
        }

        for (int i = 0; i < worn.Count; i++)
        {
            RadGhostLook.Handle handle = worn[i];
            if (!kept.Contains(handle)) handle.Remove();
        }
        (worn, kept) = (kept, worn);
    }

    private void Wear(GameObject root, RadGhostLook.Profile profile)
    {
        RadGhostLook.Handle handle = null;
        for (int i = 0; i < worn.Count; i++)
        {
            RadGhostLook.Handle candidate = worn[i];
            if (candidate.Alive && candidate.Root == root)
            {
                handle = candidate;
                break;
            }
        }
        if (handle == null)
        {
            RadGhostLook.Handle found = RadGhostLook.Find(root);
            handle = found != null ? found : RadGhostLook.Apply(root, profile);
        }
        if (handle != null && !kept.Contains(handle)) kept.Add(handle);
    }

    internal void ClearWorn()
    {
        for (int i = 0; i < worn.Count; i++) worn[i].Remove();
        worn.Clear();
    }

    internal void Dispose()
    {
        worn.Clear();
        kept.Clear();
        RadGhostLook.RemoveAll();
        HellPortal.CloseAll();
        HellArmy.Clear();
        SpookAssets.Release();
    }
}
