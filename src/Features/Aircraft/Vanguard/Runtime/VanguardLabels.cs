using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;
using BoscaliSummer.Core.Util;
using BoscaliSummer.Features.Vanguard.Domain;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal static class VanguardLabels
    {
        private struct Label
        {
            public string Name, Short, Icon, Description;
            public Label(string name, string shortName, string icon, string description = null)
            {
                Name = name; Short = shortName; Icon = icon; Description = description;
            }
        }

        private static readonly Dictionary<string, Label> Labels = new Dictionary<string, Label>
        {
            ["WI_VG_MaldX"] = new Label("ADM-160X Bait", "ADM-160X", "MaldX",
                "Copies the launch aircraft's radar signature, draws active radar-guided missiles away from nearby friendly aircraft, and jinks while spoofing. It still reports ground and ship radars and lays chaff."),
            ["WI_VG_MaldJ"] = new Label("ADM-160J Shadow", "ADM-160J", "MaldJ",
                "Designate a target before launch. Shadow jams it on approach and releases a brief EMP pulse at a 50-metre stand-off."),
            ["WI_VG_Remora"] = new Label("XQ-58V Remora", "XQ-58V", "Remora"),
            ["WI_VG_RemoraGun"] = new Label("20mm Drone Cannon", "GUN 20MM", null),
            ["WI_VG_Manta"] = new Label("XQ-90 Manta", "XQ-90", "Manta"),
            ["WI_VG_Sa74N"] = new Label("SA-74N Flashback", "SA-74N", "Sa74N"),
            ["WI_VG_HawcX"] = new Label("HGV-20 Hawc", "HGV-20", "HawcX",
                "Boost-glide strike vehicle. During glide or dive, designate a nearby replacement target when the scope shows RETASK. The plasma sheath interrupts retasking."),
            ["WI_VG_AegisDart"] = new Label("AIM-14 Aegis", "AIM-14", "AegisPod"),
            ["WI_VG_Lance"] = new Label("RG-12 Lance Railgun", "RG-12", "Lance"),
            ["WI_VG_Glaive2A"] = new Label("GLV-2A Sentinel", "GLV-2A", "Glaive2A"),
            ["WI_VG_Glaive2S"] = new Label("GLV-2S Spectre", "GLV-2S", "Glaive2S",
                "Scout the marked area and report ground contacts. Designate a hostile ground target to lase it and bring the port cannon onto it. Spectre keeps surveying after its gun is empty."),
            ["WI_VG_GlaiveCannon_A"] = new Label("20mm Turret Cannon", "GUN 20MM TUR", "Glaive2A"),
            ["WI_VG_GlaiveCannon_S"] = new Label("30mm HE Cannon", "GUN 30MM HE", "Glaive2S"),
            ["WI_VG_Orca"] = new Label("AGT-80 Orca", "AGT-80", "Orca"),
            ["WI_VG_AleX"] = new Label("ALE-X Flare and ECM Pod", "ALE-X", "AleXPod",
                "Select ALE-X in the countermeasure menu. Each cartridge hangs behind the aircraft for ten seconds, drawing heat seekers and disrupting radar-guided missiles."),
            ["WI_VG_Kestrel"] = new Label("KS-01 Kestrel", "KS-01", "Kestrel"),
            ["WI_VG_Hamilcar"] = new Label("CG-9 Hamilcar", "CG-9", "Hamilcar"),
            ["WI_VG_Skywell"] = new Label("Skywell Service Kit", "SERVICE KIT", "SkywellKit"),
            ["WI_VG_Torch"] = new Label("SRB-2 Torch", "SRB-2", "Torch"),
            ["WI_VG_Sunspear"] = new Label("HEL-60 Sunspear", "LASER 60KW", "Sunspear"),
        };

        private static readonly Regex Count = new Regex(@" x\d+$");
        private static readonly Dictionary<string, Sprite> Sprites = new Dictionary<string, Sprite>();

        public static string MaldXName => Labels["WI_VG_MaldX"].Name;

        public static void Apply(Encyclopedia e)
        {
            foreach (MissileDefinition def in e.missiles)
            {
                WeaponInfo info = def != null && def.unitPrefab != null && def.unitPrefab.TryGetComponent(out Missile missile) ? missile.GetWeaponInfo() : null;
                if (info != null && Write(info))
                {
                    def.unitName = info.weaponName;
                    if (Labels[info.name].Description != null) def.description = info.description;
                }
            }
            foreach (WeaponMount mount in e.weaponMounts)
            {
                Presentation.KestrelVisuals.FitMountedModel(mount);
                Presentation.HawcxVisuals.FitMountedPair(mount);
                if (mount == null || mount.info == null || !Write(mount.info)) continue;
                if (mount.jsonKey == AlexScreenProfile.MountKey) mount.countermeasure = true;
                Match count = Count.Match(mount.mountName ?? "");
                mount.mountName = mount.info.weaponName + (count.Success ? count.Value : "");
            }
            foreach (WeaponInfo info in Resources.FindObjectsOfTypeAll<WeaponInfo>()) Write(info);
        }

        private static bool Write(WeaponInfo info)
        {
            if (!Labels.TryGetValue(info.name, out Label label)) return false;
            info.weaponName = label.Name;
            info.shortName = label.Short;
            if (label.Description != null) info.description = label.Description;
            if (info.name == "WI_VG_MaldJ") MaldjService.Configure(info);
            Sprite icon = label.Icon != null ? Icon(label.Icon) : null;
            if (icon != null) info.weaponIcon = icon;
            return true;
        }

        private static Sprite Icon(string name)
        {
            if (Sprites.TryGetValue(name, out Sprite cached)) return cached;
            Sprite sprite = null;
            byte[] png = EmbeddedResources.ReadAll(typeof(VanguardLabels).Assembly, "BoscaliSummer.Vanguard.Icons." + name + "_Icon.png", 1024 * 1024);
            var texture = new Texture2D(2, 2, TextureFormat.RGB24, false) { name = "weaponIcon_VG_" + name, wrapMode = TextureWrapMode.Clamp };
            if (png != null && texture.LoadImage(png, false))
            {
                sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f));
                sprite.name = texture.name;
            }
            else Debug.LogWarning("[Vanguard] icon " + name + " is not embedded; the store keeps its baked icon");
            Sprites[name] = sprite;
            return sprite;
        }
    }
}
