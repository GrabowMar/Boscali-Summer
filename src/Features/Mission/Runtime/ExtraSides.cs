using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Configuration;
using BepInEx.Logging;
using Mirage;
using NuclearOption.SavedMission;
using UnityEngine;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// Builds a faction the game does not have, with name, logo and headquarters object, and enters it in or removes it from
/// the game's faction list; used by PMC, Pirates, GHOST and HELL.
/// </summary>
internal static class CustomFactionKit
{
    internal static Faction BuildAsset(
        string key,
        string tag,
        string displayName,
        Color color,
        Sprite colorLogo,
        Sprite grayLogo)
    {
        Faction faction = ScriptableObject.CreateInstance<Faction>();
        faction.hideFlags = HideFlags.DontUnloadUnusedAsset;
        faction.name = key;
        faction.factionName = key;
        faction.factionTag = tag;
        faction.factionExtendedName = displayName;
        faction.color = color;
        faction.selectedColor = Color.Lerp(color, Color.white, 0.3f);
        faction.factionColorLogo = colorLogo;
        faction.factionHeaderSprite = colorLogo;
        faction.factionGrayscaleLogo = grayLogo != null ? grayLogo : colorLogo;
        faction.convoyGroups = new List<Faction.ConvoyGroup>();
        return faction;
    }

    internal static Sprite SolidLogo(Color color)
    {
        var texture = new Texture2D(4, 4, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontUnloadUnusedAsset };
        var pixels = new Color[16];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = color;
        texture.SetPixels(pixels);
        texture.Apply();
        return Sprite.Create(texture, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 100f);
    }

    internal static Transform FindHqParent()
    {
        foreach (FactionHQ existing in FactionRegistry.GetAllHQs())
            if (existing != null && existing.transform.parent != null)
                return existing.transform.parent;
        GameObject fallback = GameObject.Find("SceneEssentials/FactionHQ");
        return fallback != null ? fallback.transform : null;
    }

    internal static FactionHQ CreateHqObject(
        string key,
        Faction faction,
        bool assignSceneId,
        bool addRearmController,
        string logPrefix,
        ManualLogSource log,
        out NetworkIdentity identity)
    {
        var go = new GameObject("FactionHQ_" + key);
        Transform parent = FindHqParent();
        if (parent != null) go.transform.SetParent(parent);

        identity = go.AddComponent<NetworkIdentity>();
        if (assignSceneId) MissionUnitOps.AssignSceneId(identity);

        FactionHQ hq;
        try { hq = go.AddComponent<FactionHQ>(); }
        catch (Exception e)
        {
            log?.LogWarning(logPrefix + " " + key + " FactionHQ complained while being added (expected): " + e.Message);
            hq = go.GetComponent<FactionHQ>();
        }
        if (hq == null)
        {
            UnityEngine.Object.Destroy(go);
            identity = null;
            return null;
        }

        MissionStatsTracker stats = go.AddComponent<MissionStatsTracker>();
        hq.faction = faction;
        hq.missionStatsTracker = stats;
        stats.hq = hq;
        if (addRearmController) hq.RearmMissionController = go.AddComponent<RearmMissionController>();

        RegisterFaction(key, faction);
        return hq;
    }

    internal static void RegisterFaction(string key, Faction faction)
    {
        if (!FactionRegistry.factions.Contains(faction)) FactionRegistry.factions.Add(faction);
        FactionRegistry.factionLookup[key] = faction;
    }

    internal static void UnregisterFaction(string key, Faction faction)
    {
        if (faction == null) return;
        FactionRegistry.factions.Remove(faction);
        if (FactionRegistry.factionLookup.TryGetValue(key, out Faction listed) && listed == faction)
            FactionRegistry.factionLookup.Remove(key);
        FactionRegistry.HQLookup.Remove(faction);
    }

    internal static void DestroyAsset(Faction faction)
    {
        if (faction == null) return;
        Sprite colorLogo = faction.factionColorLogo;
        Sprite grayLogo = faction.factionGrayscaleLogo;
        Texture2D colorTex = colorLogo != null ? colorLogo.texture : null;
        Texture2D grayTex = grayLogo != null ? grayLogo.texture : null;
        faction.factionColorLogo = null;
        faction.factionHeaderSprite = null;
        faction.factionGrayscaleLogo = null;
        if (grayLogo != null && grayLogo != colorLogo) UnityEngine.Object.Destroy(grayLogo);
        if (colorLogo != null) UnityEngine.Object.Destroy(colorLogo);
        if (grayTex != null && grayTex != colorTex) UnityEngine.Object.Destroy(grayTex);
        if (colorTex != null) UnityEngine.Object.Destroy(colorTex);
        UnityEngine.Object.Destroy(faction);
    }
}

/// <summary>
/// One added faction, PMC or Pirates: its headquarters, its units, and how the host spawns it and a joining player's game
/// builds a matching copy.
/// </summary>
internal sealed class ExtraSide
{
    internal readonly string Key;
    // Mirage finds a joined player's spawn handler by this; the map builder's hashes start with 0x4D.
    internal readonly int SpawnHash;
    internal Faction Faction;
    internal FactionHQ Hq;
    internal readonly HashSet<int> UnitIds = new HashSet<int>();
    internal readonly HashSet<PersistentID> UnitPids = new HashSet<PersistentID>();

    internal ExtraSide(string key, int spawnHash)
    {
        Key = key;
        SpawnHash = spawnHash;
    }

    internal bool Wanted(NuclearOption.SavedMission.Mission mission) => Faction != null && mission != null && mission.TryGetFaction(Key, out _);

    internal bool Owns(FactionHQ hq) => Faction != null && hq != null && hq.faction == Faction;

    internal void Forget()
    {
        CustomFactionKit.UnregisterFaction(Key, Faction);
        Hq = null;
        UnitIds.Clear();
        UnitPids.Clear();
        ExtraSides.RefreshAnyHq();
    }

    internal FactionHQ Ensure()
    {
        if (Hq != null) return Hq;
        UnitIds.Clear();
        UnitPids.Clear();

        if (Faction == null || !GameAccess.IsServer()) return null;
        Build();
        TrySpawn();
        return Hq;
    }

    /// <summary>A joined player's own copy, made when the host's spawn message names it.</summary>
    internal NetworkIdentity ClientSpawn()
    {
        if (Hq == null && Faction != null) Build();
        return Hq != null ? Hq.GetComponent<NetworkIdentity>() : null;
    }

    internal void ClientUnspawn(NetworkIdentity identity)
    {
        Forget();
        if (identity != null) UnityEngine.Object.Destroy(identity.gameObject);
    }

    // The same components in the same order on every peer, so the network data lines up.
    private void Build()
    {
        ManualLogSource log = ExtraSides.Log;
        try
        {
            FactionHQ hq = CustomFactionKit.CreateHqObject(
                Key, Faction, assignSceneId: false, addRearmController: false, "[Pmc]", log, out _);
            if (hq == null)
            {
                log?.LogError("[Pmc] no FactionHQ could be made for " + Key + ".");
                return;
            }
            if (MissionManager.CurrentMission != null) MissionManager.CurrentMission.EnsureFactionExists(Faction, out _);
            Hq = hq;
            ExtraSides.RefreshAnyHq();
            log?.LogInfo(Key == SideNames.Pmc ? "[Pmc] HQ made." : "[Pmc] " + Key + " HQ made.");
        }
        catch (Exception e)
        {
            log?.LogError("[Pmc] " + Key + " HQ could not be made: " + e);
        }
    }

    internal void TrySpawn()
    {
        ServerObjectManager som = ExtraSides.Som;
        if (Hq == null || som == null) return;
        try
        {
            NetworkIdentity identity = Hq.GetComponent<NetworkIdentity>();
            if (identity == null || identity.NetId != 0) return;
            som.Spawn(identity, SpawnHash);
            ExtraSides.Log?.LogInfo((Key == SideNames.Pmc ? "[Pmc] HQ" : "[Pmc] " + Key + " HQ") + " spawned, net id " + identity.NetId + ".");
        }
        catch (Exception e) { ExtraSides.Log?.LogWarning("[Pmc] " + Key + " HQ spawn failed: " + e.Message); }
    }
}

/// <summary>
/// The list of added factions (PMC with name, tag and colour from the settings, and Pirates) and the lookups that tell
/// whether a headquarters, faction or unit belongs to one.
/// </summary>
internal static class ExtraSides
{
    internal static ExtraSide Pmc, Pirates;
    internal static ExtraSide[] All = Array.Empty<ExtraSide>();
    internal static bool AnyHq { get; private set; }
    internal static ServerObjectManager Som;
    internal static ManualLogSource Log;

    internal static void RefreshAnyHq()
    {
        for (int i = 0; i < All.Length; i++)
        {
            if (All[i].Hq != null)
            {
                AnyHq = true;
                return;
            }
        }
        AnyHq = false;
    }

    internal static void Install(ConfigEntry<string> tag, ConfigEntry<string> displayName, ConfigEntry<string> color, ManualLogSource log)
    {
        Log = log;
        Pmc = new ExtraSide(SideNames.Pmc, 0x4E000001)
        {
            Faction = Build(SideNames.Pmc, tag.Value, displayName.Value,
                TryParseColor(color.Value, out float r, out float g, out float b, out float a) ? new Color(r, g, b, a) : new Color(0.2f, 0.8f, 0.2f, 1f))
        };
        Pirates = new ExtraSide(SideNames.Pirates, 0x4E000002) { Faction = Build(SideNames.Pirates, "PIR", "Pirates", new Color(0.78f, 0.24f, 0.16f, 1f)) };
        All = new[] { Pmc, Pirates };
    }

    internal static void Uninstall()
    {
        foreach (ExtraSide side in All)
        {
            side.Forget();
            CustomFactionKit.DestroyAsset(side.Faction);
            side.Faction = null;
        }
        All = Array.Empty<ExtraSide>();
        AnyHq = false;
        Pmc = null;
        Pirates = null;
        Som = null;
        Log = null;
    }

    internal static ExtraSide Of(FactionHQ hq)
    {
        if (!AnyHq || hq == null) return null;
        for (int i = 0; i < All.Length; i++)
            if (All[i].Owns(hq)) return All[i];
        return null;
    }

    internal static ExtraSide Of(Faction faction)
    {
        if (All.Length == 0 || faction == null) return null;
        for (int i = 0; i < All.Length; i++)
            if (All[i].Faction == faction) return All[i];
        return null;
    }

    internal static ExtraSide Named(string name)
    {
        if (All.Length == 0 || name == null) return null;
        for (int i = 0; i < All.Length; i++)
            if (All[i].Faction != null && All[i].Key == name) return All[i];
        return null;
    }

    internal static bool Holds(int unitInstanceId)
    {
        if (!AnyHq) return false;
        for (int i = 0; i < All.Length; i++)
            if (All[i].UnitIds.Contains(unitInstanceId)) return true;
        return false;
    }

    private static bool TryParseColor(string text, out float r, out float g, out float b, out float a)
    {
        r = g = b = 0f;
        a = 1f;
        string[] parts = (text ?? "").Split(',');
        if (parts.Length < 3 || parts.Length > 4) return false;
        return ReadFloat(parts[0], out r) && ReadFloat(parts[1], out g) && ReadFloat(parts[2], out b) && (parts.Length == 3 || ReadFloat(parts[3], out a));
    }

    private static bool ReadFloat(string part, out float value) =>
        float.TryParse(part.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);

    private static Faction Build(string key, string tag, string displayName, Color color)
    {
        Sprite colorLogo = Logo(color);
        return CustomFactionKit.BuildAsset(key, tag, displayName, color, colorLogo, Gray(colorLogo));
    }

    private static Sprite Logo(Color color)
    {
        const int size = 128;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontUnloadUnusedAsset };
        float centre = size / 2f, outer = centre - 2f, ring = outer - 6f, star = ring - 4f;
        Color ringColor = Color.Lerp(color, Color.black, 0.55f), starColor = Color.Lerp(color, Color.white, 0.45f);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = x - centre, dy = y - centre, distance = Mathf.Sqrt(dx * dx + dy * dy);
                Color pixel;
                if (distance > outer + 1.5f) pixel = Color.clear;
                else if (distance > outer) pixel = Color.Lerp(ringColor, Color.clear, (distance - outer) / 1.5f);
                else if (distance > ring) pixel = ringColor;
                else pixel = distance <= Mathf.Lerp(star * 0.45f, star, Mathf.Abs(Mathf.Cos(Mathf.Atan2(dy, dx) * 4f))) ? starColor : color;
                texture.SetPixel(x, y, pixel);
            }
        texture.Apply();
        return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
    }

    private static Sprite Gray(Sprite source)
    {
        Texture2D from = source.texture;
        var texture = new Texture2D(from.width, from.height, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontUnloadUnusedAsset };
        Color[] pixels = from.GetPixels();
        for (int i = 0; i < pixels.Length; i++)
        {
            float l = pixels[i].r * 0.299f + pixels[i].g * 0.587f + pixels[i].b * 0.114f;
            pixels[i] = new Color(l, l, l, pixels[i].a);
        }
        texture.SetPixels(pixels);
        texture.Apply();
        return Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100f);
    }
}
