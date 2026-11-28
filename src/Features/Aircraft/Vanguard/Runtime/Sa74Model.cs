using System.IO;
using UnityEngine;
using BoscaliSummer.Core.Assets;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal static class Sa74Model
    {
        private static GameObject template;

        public static GameObject Attach(Transform parent)
        {
            if (template == null) template = Load();
            GameObject copy = UnityEngine.Object.Instantiate(template, parent, false);
            copy.name = "VanguardVisual";
            copy.transform.localPosition = Vector3.zero;
            copy.transform.localRotation = Quaternion.identity;
            copy.transform.localScale = Vector3.one;
            foreach (Transform child in copy.GetComponentsInChildren<Transform>(true)) child.gameObject.layer = parent.gameObject.layer;
            return copy;
        }

        private static GameObject Load()
        {
            AssetBundle bundle = ModAssets.Bundle("BoscaliSummer.Vanguard.sa74n.bundle", 32 * 1024 * 1024);
            GameObject art = bundle == null ? null : bundle.LoadAsset<GameObject>("SA74N_Art");
            if (art == null) throw new InvalidDataException("SA-74N artwork is missing.");
            ModAssets.UseGameShaders(art);
            return art;
        }
    }
}
