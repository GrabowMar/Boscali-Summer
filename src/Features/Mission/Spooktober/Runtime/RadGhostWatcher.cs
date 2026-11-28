using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Lifecycle;

namespace BoscaliSummer.Features.Spooktober.Runtime
{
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
            RadGhostLook.Handle handle = worn.Find(h => h.Alive && h.Root == root) ?? RadGhostLook.Apply(root, profile);
            if (handle != null && !kept.Contains(handle)) kept.Add(handle);
        }

        private void RemoveAll()
        {
            foreach (RadGhostLook.Handle handle in worn) handle.Remove();
            worn.Clear();
        }

        private void OnDestroy()
        {
            HellGate.Close(false);
            worn.Clear();
            RadGhostLook.RemoveAll();
            HellPortal.CloseAll();
            HellArmy.Clear();
            HellMeshes.Release();
            HellMaterials.Release();
            HellGroundSurface.Release();
            SpookAssets.Release();
        }
    }
}
