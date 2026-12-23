using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Configuration;
using BepInEx.Logging;
using Mirage;
using NuclearOption.SavedMission;
using UnityEngine;

namespace BoscaliSummer.Features.Mission.Runtime;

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
        if (Faction != null)
        {
            FactionRegistry.factions.Remove(Faction);
            if (FactionRegistry.factionLookup.TryGetValue(Key, out Faction listed) && listed == Faction)
                FactionRegistry.factionLookup.Remove(Key);
            FactionRegistry.HQLookup.Remove(Faction);
        }
        Hq = null;
        UnitIds.Clear();
        UnitPids.Clear();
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
            GameObject parent = null;
            foreach (FactionHQ existing in FactionRegistry.GetAllHQs())
                if (existing != null && existing.transform.parent != null) { parent = existing.transform.parent.gameObject; break; }
            if (parent == null) parent = GameObject.Find("SceneEssentials/FactionHQ");
            var go = new GameObject("FactionHQ_" + Key);
            if (parent != null) go.transform.SetParent(parent.transform);
            go.AddComponent<NetworkIdentity>();
            FactionHQ hq;
            try { hq = go.AddComponent<FactionHQ>(); }
            catch (Exception e)
            {
                log?.LogWarning("[Pmc] " + Key + " FactionHQ complained while being added (expected): " + e.Message);
                hq = go.GetComponent<FactionHQ>();
            }
            if (hq == null)
            {
                UnityEngine.Object.Destroy(go);
                log?.LogError("[Pmc] no FactionHQ could be made for " + Key + ".");
                return;
            }

            MissionStatsTracker stats = go.AddComponent<MissionStatsTracker>();
            hq.faction = Faction;
            hq.missionStatsTracker = stats;
            stats.hq = hq;

            if (!FactionRegistry.factions.Contains(Faction)) FactionRegistry.factions.Add(Faction);
            FactionRegistry.factionLookup[Key] = Faction;
            if (MissionManager.CurrentMission != null) MissionManager.CurrentMission.EnsureFactionExists(Faction, out _);
            Hq = hq;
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

internal static class ExtraSides
{
    internal static ExtraSide Pmc, Pirates;
    internal static ExtraSide[] All = Array.Empty<ExtraSide>();
    internal static ServerObjectManager Som;
    internal static ManualLogSource Log;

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
            side.Faction = null;
        }
        All = Array.Empty<ExtraSide>();
        Pmc = null;
        Pirates = null;
        Som = null;
        Log = null;
    }

    internal static ExtraSide Of(FactionHQ hq)
    {
        if (hq == null) return null;
        foreach (ExtraSide side in All) if (side.Owns(hq)) return side;
        return null;
    }

    internal static ExtraSide Of(Faction faction)
    {
        if (faction == null) return null;
        foreach (ExtraSide side in All) if (side.Faction == faction) return side;
        return null;
    }

    internal static ExtraSide Named(string name)
    {
        foreach (ExtraSide side in All) if (side.Faction != null && side.Key == name) return side;
        return null;
    }

    internal static bool Holds(int unitInstanceId)
    {
        foreach (ExtraSide side in All) if (side.UnitIds.Contains(unitInstanceId)) return true;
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
        float.TryParse(part.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private static Faction Build(string key, string tag, string displayName, Color color)
    {
        Faction faction = ScriptableObject.CreateInstance<Faction>();

        faction.hideFlags = HideFlags.DontUnloadUnusedAsset;
        faction.name = key;
        faction.factionName = key;
        faction.factionTag = tag;
        faction.factionExtendedName = displayName;
        faction.color = color;
        faction.selectedColor = Color.Lerp(faction.color, Color.white, 0.3f);

        faction.factionColorLogo = Logo(faction.color);
        faction.factionHeaderSprite = faction.factionColorLogo;
        faction.factionGrayscaleLogo = Gray(faction.factionColorLogo);
        faction.convoyGroups = new List<Faction.ConvoyGroup>();
        return faction;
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
