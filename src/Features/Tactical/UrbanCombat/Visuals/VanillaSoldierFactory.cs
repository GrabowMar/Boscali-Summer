using System;
using Mirage;
using UnityEngine;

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

            if (go.TryGetComponent<Rigidbody>(out var cloneRb))
                UnityEngine.Object.Destroy(cloneRb);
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

            if (go.TryGetComponent<Rigidbody>(out var rb))
                UnityEngine.Object.DestroyImmediate(rb);

            Collider[] cols = go.GetComponentsInChildren<Collider>(true);
            for (int i = cols.Length - 1; i >= 0; i--)
            {
                if (cols[i] != null) UnityEngine.Object.DestroyImmediate(cols[i]);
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
                        UnityEngine.Object.DestroyImmediate(r.gameObject);
                        continue;
                    }

                    r.enabled = true;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

                    if (r.sharedMaterial == null || r.sharedMaterial.shader == null ||
                        r.sharedMaterial.shader.name.Contains("InternalError", StringComparison.OrdinalIgnoreCase))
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
                AnimatorControllerParameter[] parameters = anim.parameters;
                for (int i = 0; i < parameters.Length; i++)
                {
                    var p = parameters[i];
                    if (p.type != AnimatorControllerParameterType.Bool) continue;
                    if (p.name.Contains("land", StringComparison.OrdinalIgnoreCase) ||
                        p.name.Contains("ground", StringComparison.OrdinalIgnoreCase))
                    {
                        anim.SetBool(p.name, true);
                    }
                    else if (p.name.Contains("chute", StringComparison.OrdinalIgnoreCase))
                    {
                        anim.SetBool(p.name, false);
                    }
                }
            }
        }
    }
}
