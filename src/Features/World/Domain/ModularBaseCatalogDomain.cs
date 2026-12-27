using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.World.Domain;

internal static class ModularBaseCatalogDomain
{
    public const string SeaMasterAsset = "BoscaliSummer.ModularBases.BS_ModBase_Sea.seamodel";
    public const string FlatMasterAsset = "BoscaliSummer.ModularBases.BS_ModBase_Flat.seamodel";
    public const string MountainMasterAsset = "BoscaliSummer.ModularBases.BS_ModBase_Mountain.seamodel";
    public const string BundleAsset = "BoscaliSummer.ModularBases.modular-bases.bundle";
    public const string SeaFortPrefabKey = "BS_SeaFort";
    public const int SeaFortPrefabHash = 0x42534631;

    private static readonly BaseTierSpec[] TierSpecs =
    {
        new BaseTierSpec(
            BaseTier.T1,
            "Outpost Bastion",
            expectedOuterModules: 4,
            hpMultiplier: 1.0f,
            armorMultiplier: 1.35f,
            repairReserveMultiplier: 1.5f,
            maxRebuilds: 2,
            rebuildCeilings: new[] { 0.85f, 0.65f },
            value: 350,
            slowdown: 0.25f,
            slowdownRadiusM: 4500f),
        new BaseTierSpec(
            BaseTier.T2,
            "Sector Stronghold",
            expectedOuterModules: 7,
            hpMultiplier: 2.2f,
            armorMultiplier: 1.85f,
            repairReserveMultiplier: 2.5f,
            maxRebuilds: 4,
            rebuildCeilings: new[] { 0.85f, 0.70f, 0.55f, 0.40f },
            value: 850,
            slowdown: 0.55f,
            slowdownRadiusM: 6500f),
        new BaseTierSpec(
            BaseTier.T3,
            "Strategic Citadel",
            expectedOuterModules: 11,
            hpMultiplier: 4.0f,
            armorMultiplier: 2.50f,
            repairReserveMultiplier: 3.5f,
            maxRebuilds: 6,
            rebuildCeilings: new[] { 0.85f, 0.72f, 0.60f, 0.48f, 0.36f, 0.25f },
            value: 2000,
            slowdown: 1.00f,
            slowdownRadiusM: 9000f),
    };

    public static BaseTierSpec SpecOf(BaseTier tier)
    {
        int idx = (int)tier - 1;
        if (idx < 0) idx = 0;
        if (idx >= TierSpecs.Length) idx = TierSpecs.Length - 1;
        return TierSpecs[idx];
    }

    public static BaseTier ClampTier(int tier)
    {
        if (tier <= 1) return BaseTier.T1;
        if (tier >= 3) return BaseTier.T3;
        return BaseTier.T2;
    }

    public static string GeoName(BaseGeography geo) => geo switch
    {
        BaseGeography.Sea => "Sea",
        BaseGeography.Flat => "Flat",
        BaseGeography.Mountain => "Mountain",
        _ => "Sea",
    };

    public static string MasterAssetOf(BaseGeography geo) => geo switch
    {
        BaseGeography.Sea => SeaMasterAsset,
        BaseGeography.Flat => FlatMasterAsset,
        BaseGeography.Mountain => MountainMasterAsset,
        _ => SeaMasterAsset,
    };

    public static string MasterFileOf(BaseGeography geo) => "BS_ModBase_" + GeoName(geo) + ".seamodel";

    public static string MaterialNameOf(BaseGeography geo) => "BoscaliSummer.ModularBases.BS_ModBase_" + GeoName(geo);

    public static string PrefabKey(BaseGeography geo, BaseTier tier) =>
        "BS_Base_" + GeoName(geo) + "_T" + ((int)ClampTier((int)tier)).ToString();

    public static int PrefabHash(BaseGeography geo, BaseTier tier)
    {
        int t = (int)ClampTier((int)tier);
        return geo switch
        {
            BaseGeography.Sea => 0x42534D10 + t,
            BaseGeography.Flat => 0x42534D20 + t,
            BaseGeography.Mountain => 0x42534D30 + t,
            _ => 0x42534D10 + t,
        };
    }

    public static float FootprintRadius(BaseGeography geo, BaseTier tier)
    {
        BaseTier t = ClampTier((int)tier);
        return geo switch
        {
            BaseGeography.Sea => t == BaseTier.T1 ? 55f : (t == BaseTier.T2 ? 75f : 95f),
            BaseGeography.Flat => t == BaseTier.T1 ? 75f : (t == BaseTier.T2 ? 105f : 140f),
            BaseGeography.Mountain => t == BaseTier.T1 ? 42f : (t == BaseTier.T2 ? 60f : 78f),
            _ => 75f,
        };
    }

    public static float BaseModuleHp(BaseModuleRole role) => role switch
    {
        BaseModuleRole.Foundation => 500f,
        BaseModuleRole.CoreCitadel => 420f,
        BaseModuleRole.PowerCore => 220f,
        BaseModuleRole.RepairBay => 240f,
        BaseModuleRole.MunitionsVault => 200f,
        BaseModuleRole.SamVls => 210f,
        BaseModuleRole.CiwsGun => 180f,
        BaseModuleRole.RadarEw => 160f,
        BaseModuleRole.VtolPad => 300f,
        _ => 180f,
    };

    public static bool TryParseGeography(string value, out BaseGeography geo)
    {
        geo = BaseGeography.Sea;
        if (string.IsNullOrWhiteSpace(value)) return false;
        string trimmed = value.Trim();
        if (string.Equals(trimmed, "sea", StringComparison.OrdinalIgnoreCase))
        {
            geo = BaseGeography.Sea;
            return true;
        }
        if (string.Equals(trimmed, "flat", StringComparison.OrdinalIgnoreCase))
        {
            geo = BaseGeography.Flat;
            return true;
        }
        if (string.Equals(trimmed, "mountain", StringComparison.OrdinalIgnoreCase))
        {
            geo = BaseGeography.Mountain;
            return true;
        }
        return false;
    }

    public static bool TryParseRole(string token, out BaseModuleRole role)
    {
        role = BaseModuleRole.CoreCitadel;
        if (string.IsNullOrWhiteSpace(token)) return false;
        string norm = token.Trim().ToUpperInvariant();
        switch (norm)
        {
            case "FOUNDATION":
            case "BASE":
                role = BaseModuleRole.Foundation;
                return true;
            case "CORE":
            case "CORE_CITADEL":
            case "CORECITADEL":
                role = BaseModuleRole.CoreCitadel;
                return true;
            case "POWER":
            case "POWER_CORE":
            case "POWERCORE":
                role = BaseModuleRole.PowerCore;
                return true;
            case "RADAR":
            case "RADAR_EW":
            case "RADAREW":
                role = BaseModuleRole.RadarEw;
                return true;
            case "SAM":
            case "SAM_VLS":
            case "SAMVLS":
                role = BaseModuleRole.SamVls;
                return true;
            case "CIWS":
            case "CIWS_GUN":
            case "CIWSGUN":
                role = BaseModuleRole.CiwsGun;
                return true;
            case "PAD":
            case "VTOL_PAD":
            case "VTOLPAD":
                role = BaseModuleRole.VtolPad;
                return true;
            case "REPAIR":
            case "REPAIR_BAY":
            case "REPAIRBAY":
                role = BaseModuleRole.RepairBay;
                return true;
            case "MUNITIONS":
            case "MUNITIONS_VAULT":
            case "MUNITIONSVAULT":
                role = BaseModuleRole.MunitionsVault;
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// Parses a section name tagged as <c>[T&lt;minTier&gt;:&lt;ROLE&gt;] &lt;DisplayName&gt;</c>.
    /// </summary>
    public static BaseSectionTag ParseSectionTag(string rawName) =>
        ParseSectionTag(rawName, isRoot: false, isPad: false, isSensor: false, isCritical: false);

    public static BaseSectionTag ParseSectionTag(string rawName, bool isRoot, bool isPad, bool isSensor, bool isCritical)
    {
        if (!string.IsNullOrEmpty(rawName))
        {
            string s = rawName.TrimStart();
            if (s.Length >= 6 && s[0] == '[' && (s[1] == 'T' || s[1] == 't'))
            {
                int close = s.IndexOf(']');
                int colon = close > 3 ? s.IndexOf(':', 2, close - 2) : -1;
                if (close > 3 && colon > 2 && colon + 1 < close)
                {
                    string tierStr = s.Substring(2, colon - 2).Trim();
                    string roleStr = s.Substring(colon + 1, close - colon - 1).Trim();
                    if (int.TryParse(tierStr, out int minTier) && minTier >= 1 && minTier <= 3 &&
                        TryParseRole(roleStr, out BaseModuleRole role))
                    {
                        string display = close + 1 < s.Length ? s.Substring(close + 1).Trim() : string.Empty;
                        if (display.Length == 0) display = role.ToString();
                        return new BaseSectionTag(minTier, role, display, hasTag: true);
                    }
                }
            }
        }

        BaseModuleRole fallback = isRoot ? BaseModuleRole.Foundation
            : isPad ? BaseModuleRole.VtolPad
            : isSensor ? BaseModuleRole.RadarEw
            : isCritical ? BaseModuleRole.CoreCitadel
            : BaseModuleRole.CiwsGun;
        return new BaseSectionTag(1, fallback, string.IsNullOrEmpty(rawName) ? fallback.ToString() : rawName, hasTag: false);
    }

    public static byte ResolveSide(string sideToken)
    {
        if (string.IsNullOrWhiteSpace(sideToken)) return 0;
        string s = sideToken.Trim().ToLowerInvariant();
        if (s == "blue" || s == "bdf" || s == "boscali" || s == "1") return 1;
        if (s == "red" || s == "pala" || s == "primeva" || s == "2") return 2;
        if (byte.TryParse(s, out byte numeric)) return numeric;
        return 0;
    }

    public static SeaLayout FilterLayoutForTier(
        SeaLayout master,
        BaseGeography geo,
        BaseTier tier,
        out BaseSectionTag[] filteredTags,
        out int[] sourceSectionIndices)
    {
        if (master == null || master.Sections == null || master.Sections.Length == 0)
        {
            filteredTags = Array.Empty<BaseSectionTag>();
            sourceSectionIndices = Array.Empty<int>();
            return null;
        }

        int targetTier = (int)ClampTier((int)tier);
        int count = master.Sections.Length;
        var oldToNew = new int[count];
        for (int i = 0; i < count; i++) oldToNew[i] = -1;

        var keptSections = new List<SeaSection>(count);
        var keptTags = new List<BaseSectionTag>(count);
        var keptSources = new List<int>(count);

        for (int s = 0; s < count; s++)
        {
            SeaSection src = master.Sections[s];
            BaseSectionTag tag = ParseSectionTag(src.Name, s == 0, src.Pad, src.Sensor, src.Critical);
            if (s != 0 && tag.MinTier > targetTier) continue;

            int parent = -1;
            if (s > 0)
            {
                int cursor = src.Parent;
                int guard = 0;
                while (cursor >= 0 && cursor < count && guard++ < count)
                {
                    if (oldToNew[cursor] >= 0) { parent = oldToNew[cursor]; break; }
                    cursor = master.Sections[cursor].Parent;
                }
                if (parent < 0) parent = 0;
            }

            oldToNew[s] = keptSections.Count;
            keptSections.Add(new SeaSection
            {
                Name = src.Name,
                Parent = parent,
                At = src.At,
                Critical = src.Critical || tag.Role == BaseModuleRole.CoreCitadel,
                Sensor = src.Sensor || tag.Role == BaseModuleRole.RadarEw,
                Pad = src.Pad || tag.Role == BaseModuleRole.VtolPad,
                Boxes = src.Boxes ?? Array.Empty<SeaBox>(),
                Pieces = src.Pieces ?? Array.Empty<SeaPiece>(),
            });
            keptTags.Add(tag);
            keptSources.Add(s);
        }

        var keptMounts = new List<SeaMount>(master.Mounts != null ? master.Mounts.Length : 0);
        if (master.Mounts != null)
        {
            for (int m = 0; m < master.Mounts.Length; m++)
            {
                SeaMount mount = master.Mounts[m];
                if (mount.Section < 0 || mount.Section >= count) continue;
                int mapped = oldToNew[mount.Section];
                if (mapped < 0) continue;
                keptMounts.Add(new SeaMount(mapped, mount.At, mount.Yaw, mount.Kind));
            }
        }

        filteredTags = keptTags.ToArray();
        sourceSectionIndices = keptSources.ToArray();
        return new SeaLayout
        {
            Kind = (SeaKind)(byte)geo,
            Key = PrefabKey(geo, tier),
            UnitName = GeoName(geo) + " " + SpecOf(tier).Label,
            Palette = master.Palette ?? Array.Empty<byte>(),
            Sections = keptSections.ToArray(),
            Mounts = keptMounts.ToArray(),
        };
    }

    /// <summary>
    /// Deterministic mission-start (t = 0) fallback sites for vanilla maps that lack map.json modularBases[].
    /// </summary>
    public static List<BasePresetSite> BuildVanillaMissionStartPresets(
        string mapKey,
        IReadOnlyList<(string Name, byte Side, float X, float Z)> airbases)
    {
        var result = new List<BasePresetSite>();
        if (airbases == null || airbases.Count == 0) return result;

        var seenSides = new HashSet<byte>();
        var ordered = new List<(string Name, byte Side, float X, float Z)>(airbases.Count);
        for (int i = 0; i < airbases.Count; i++)
            if (airbases[i].Side != 0) ordered.Add(airbases[i]);
        ordered.Sort((a, b) =>
        {
            int c = a.Side.CompareTo(b.Side);
            return c != 0 ? c : string.CompareOrdinal(a.Name, b.Name);
        });

        int mapHash = StableHash(mapKey ?? "vanilla");
        for (int i = 0; i < ordered.Count; i++)
        {
            var ab = ordered[i];
            if (!seenSides.Add(ab.Side)) continue;
            int seedBase = StableHash(ab.Name) ^ mapHash ^ (ab.Side * 7919);
            float heading = ((seedBase & 7) * 45f);
            float rad = heading * (float)(Math.PI / 180.0);
            float ox = (float)Math.Sin(rad) * 4200f;
            float oz = (float)Math.Cos(rad) * 4200f;
            result.Add(new BasePresetSite(
                id: "vanilla_s" + ab.Side + "_t2_" + i,
                name: (ab.Side == 1 ? "BDF " : ab.Side == 2 ? "PALA " : "SEC ") + "Stronghold",
                geography: BaseGeography.Sea,
                tier: BaseTier.T2,
                x: ab.X + ox,
                y: 0f,
                z: ab.Z + oz,
                heading: heading,
                side: ab.Side,
                seed: seedBase));
        }
        return result;
    }

    private static int StableHash(string text)
    {
        unchecked
        {
            int h = (int)2166136261;
            for (int i = 0; i < text.Length; i++)
            {
                h ^= text[i];
                h *= 16777619;
            }
            return h & 0x7FFFFFFF;
        }
    }
}

internal static class ModularBaseLayouts
{
    public static Func<string, byte[]> Source;

    private static readonly SeaLayout[] Loaded = new SeaLayout[3];

    public static SeaLayout Of(BaseGeography geo)
    {
        int idx = (int)geo;
        if (idx < 0 || idx >= Loaded.Length) return null;
        if (Loaded[idx] != null) return Loaded[idx];
        byte[] bytes = Source != null ? Source(ModularBaseCatalogDomain.MasterAssetOf(geo)) : null;
        if (bytes == null || bytes.Length == 0) return null;
        Loaded[idx] = SeaLayout.Read(bytes);
        return Loaded[idx];
    }

    public static void ClearCache()
    {
        for (int i = 0; i < Loaded.Length; i++) Loaded[i] = null;
    }
}
