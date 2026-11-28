using System;
using Mirage;
using UnityEngine;
using BoscaliSummer.Features.UrbanCombat.Runtime;

namespace BoscaliSummer.Features.UrbanCombat.Visuals
{
    internal static class VanillaSoldierFactory
    {
        private static GameObject staging;
        private static GameObject template;
        private static GameObject templateSource;

        public static GameObject CreateVisualSoldier(Vector3 position, Quaternion rotation, Transform parent)
        {
            if (GameAssets.i == null || GameAssets.i.pilotDismounted == null)
                return null;

            if (staging == null)
            {
                staging = new GameObject("BoscaliSummer.SoldierStaging");
                staging.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(staging);
            }

            GameObject source = GameAssets.i.pilotDismounted;
            if (template == null || templateSource != source)
            {
                if (template != null) UnityEngine.Object.Destroy(template);
                template = UnityEngine.Object.Instantiate(source, Vector3.zero, Quaternion.identity, staging.transform);
                template.name = "BoscaliSummer.SoldierTemplate";
                StripCopy(template);
                templateSource = source;
            }
            GameObject go = UnityEngine.Object.Instantiate(template, position, rotation, staging.transform);
            go.name = "BoscaliSummer.Soldier";

            Rigidbody cloneRb = go.GetComponent<Rigidbody>();
            if (cloneRb != null)
            {
                cloneRb.isKinematic = true;
                cloneRb.detectCollisions = false;
            }
            go.transform.SetParent(parent, true);

            ConfigureAnimator(go);
            return go;
        }

        private static void StripCopy(GameObject go)
        {
            NetworkBehaviour[] behaviours = go.GetComponentsInChildren<NetworkBehaviour>(true);
            for (int i = behaviours.Length - 1; i >= 0; i--)
                UnityEngine.Object.DestroyImmediate(behaviours[i]);
            foreach (NetworkIdentity identity in go.GetComponentsInChildren<NetworkIdentity>(true))
                UnityEngine.Object.DestroyImmediate(identity);

            EjectionSeat seat = go.GetComponentInChildren<EjectionSeat>(true);
            if (seat != null && seat.gameObject != go)
            {
                UnityEngine.Object.DestroyImmediate(seat.gameObject);
            }

            for (int i = go.transform.childCount - 1; i >= 0; i--)
            {
                Transform child = go.transform.GetChild(i);
                string cName = child.name.ToLowerInvariant();
                if (cName.Contains("seat") || cName.Contains("eject") || cName.Contains("bench") || cName.Contains("chair"))
                {
                    UnityEngine.Object.DestroyImmediate(child.gameObject);
                }
            }

            Rigidbody rb = go.GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.isKinematic = true;
                rb.detectCollisions = false;
            }

            Collider[] cols = go.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i] != null) cols[i].enabled = false;
            }

            Renderer[] renderers = go.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r != null)
                {
                    string rName = r.name.ToLowerInvariant();
                    if (rName.Contains("seat") || rName.Contains("bench") || rName.Contains("chair"))
                    {
                        UnityEngine.Object.Destroy(r.gameObject);
                        continue;
                    }

                    r.enabled = true;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;

                    if (r.sharedMaterial == null || r.sharedMaterial.shader == null ||
                        r.sharedMaterial.shader.name.IndexOf("InternalError", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        r.sharedMaterial = MaterialProvider.GetSandbagMaterial();
                    }
                }
            }
        }

        private static void ConfigureAnimator(GameObject go)
        {
            Animator anim = go.GetComponentInChildren<Animator>();
            if (anim != null)
            {
                anim.enabled = true;
                anim.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
                foreach (var p in anim.parameters)
                {
                    if (p.name.IndexOf("land", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        p.name.IndexOf("ground", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        anim.SetBool(p.name, true);
                    }
                    else if (p.name.IndexOf("chute", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        anim.SetBool(p.name, false);
                    }
                }
            }
        }
    }
}
