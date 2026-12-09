using System;
using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Mission.Runtime;

internal sealed class RadGhostWatcher : MonoBehaviour, ISceneService
{
    public static Func<IEnumerable<GameObject>> ExtraTargets;

    private List<RadGhostLook.Handle> worn = new List<RadGhostLook.Handle>(), kept = new List<RadGhostLook.Handle>();
    private float next;

    public void ResetForScene()
    {
        RemoveAll();
        HellPortal.CloseAll();
        HellArmy.Clear();
    }

    private void Update()
    {
        if (Time.unscaledTime < next) return;
        next = Time.unscaledTime + 0.25f;

        kept.Clear();
        IEnumerable<GameObject> extra = ExtraTargets?.Invoke();
        if (extra != null)
            foreach (GameObject go in extra)
                if (go != null) Wear(go, RadGhostLook.Profile.Aircraft);

        foreach (RadGhostLook.Handle handle in worn)
            if (!kept.Contains(handle)) handle.Remove();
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
        if (handle == null) handle = RadGhostLook.Find(root) ?? RadGhostLook.Apply(root, profile);
        if (handle != null && !kept.Contains(handle)) kept.Add(handle);
    }

    private void RemoveAll()
    {
        foreach (RadGhostLook.Handle handle in worn) handle.Remove();
        worn.Clear();
    }

    private void OnDestroy()
    {
        worn.Clear();
        RadGhostLook.RemoveAll();
        HellPortal.CloseAll();
        HellArmy.Clear();
        SpookAssets.Release();
    }
}
