using System;
using Mirage;
using NuclearOption.SavedMission;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// The GHOST faction shared by the Fallen Ace, Gigafly and Santa events, dropped once none needs it, and the check whether
/// other players are connected to the host.
/// </summary>
internal static class GhostSide
{
    internal const string Key = "GHOST";

    internal static readonly SpookSide Side = new SpookSide(Key, new Color(0.62f, 0.94f, 0.68f, 1f));

    internal static bool IsGhost(FactionHQ candidate) => Side.Owns(candidate);

    internal static bool Made => Side.Made;

    internal static FactionHQ Ensure() => Side.Ensure();

    internal static void Forget() => Side.Forget();

    // Both encounters share the side. UnitRegistry can still contain a despawned wreck until the end of the frame.
    internal static void ReleaseIfIdle()
    {
        if (!FallenAce.Alive && !FallenAce.HasWreck && !GigaflyBoss.Alive && !GigaflyBoss.HasWreck && !ChristmasBoss.UsesGhostSide)
            Forget();
    }

    internal static bool RemoteClients()
    {
        var networkManager = GameAccess.NetworkManagerOrNull;
        NetworkServer server = networkManager != null ? networkManager.Server : null;
        return server != null && server.Active && server.AllPlayers.Count > (server.LocalPlayer != null ? 1 : 0);
    }
}

internal static class HellSide
{
    internal const string Key = "HELL";

    internal static readonly SpookSide Side = new SpookSide(Key, HellArmy.MapInk);

    internal static bool IsHostile(FactionHQ candidate) => Side.Made && candidate != null && !Side.Owns(candidate);
}

/// <summary>
/// Makes and removes a temporary enemy faction for a seasonal boss (GHOST or HELL) in single player, and refuses when the
/// mission already uses that name.
/// </summary>
internal sealed class SpookSide
{
    internal readonly string Key;
    private readonly Color colour;
    private Faction faction;
    private FactionHQ hq;
    private NuclearOption.SavedMission.Mission owner;
    private MissionFaction ownedEntry;
    private bool hooked, refusedLogged;

    internal SpookSide(string key, Color colour)
    {
        Key = key;
        this.colour = colour;
    }

    internal bool Owns(FactionHQ candidate) => candidate != null && faction != null && candidate.faction == faction;

    internal bool Made => hq != null;

    internal FactionHQ HQ => hq;

    // A custom mission may already use GHOST or HELL. Never overwrite its faction or lock its players out.
    internal bool NameAvailable()
    {
        if (FactionRegistry.factionLookup.TryGetValue(Key, out Faction existing) && existing != faction) return false;
        NuclearOption.SavedMission.Mission mission = MissionManager.CurrentMission;
        return mission == null || !mission.TryGetFaction(Key, out MissionFaction entry) ||
            (ReferenceEquals(mission, owner) && ReferenceEquals(entry, ownedEntry));
    }

    internal FactionHQ Ensure()
    {
        var networkManager = GameAccess.IsServer() ? GameAccess.NetworkManagerOrNull : null;
        ServerObjectManager som = networkManager != null ? networkManager.ServerObjectManager : null;
        if (som == null) return null;
        if (GhostSide.RemoteClients())
        {
            if (!refusedLogged) Plugin.Logger?.LogWarning("[Spooktober] " + Key + " refused: remote clients are connected (single player only for now).");
            refusedLogged = true;
            return null;
        }
        if (!NameAvailable()) return null;
        if (hq != null) return hq;
        if (!hooked)
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
            hooked = true;
        }
        FactionHQ made = null;
        try
        {
            if (faction == null)
            {
                Sprite logo = CustomFactionKit.SolidLogo(colour);
                faction = CustomFactionKit.BuildAsset(Key, Key, Key, colour, logo, logo);
            }
            made = CustomFactionKit.CreateHqObject(
                Key,
                faction,
                assignSceneId: true,
                addRearmController: true,
                "[Spooktober]",
                Plugin.Logger,
                out NetworkIdentity identity);
            if (made == null) throw new InvalidOperationException("no FactionHQ could be added");

            NuclearOption.SavedMission.Mission mission = MissionManager.CurrentMission;
            if (mission != null)
            {
                mission.EnsureFactionExists(faction, out MissionFaction entry);
                owner = mission;
                ownedEntry = entry;
                entry.preventJoin = true;
            }
            som.Spawn(identity);

            FactionRegistry.HQLookup.Remove(faction);
            hq = made;
            Plugin.Logger?.LogInfo("[Spooktober] " + Key + " HQ made and spawned, net id " + identity.NetId + "; factions " +
                                   FactionRegistry.factions.Count + ", listed HQs " + FactionRegistry.HQLookup.Count + ".");
            return hq;
        }
        catch (Exception e)
        {
            Plugin.Logger?.LogError("[Spooktober] " + Key + " HQ could not be made: " + e);
            if (made != null) UnityEngine.Object.Destroy(made.gameObject);
            try { Forget(); }
            catch (Exception again) { Plugin.Logger?.LogWarning("[Spooktober] " + Key + " forget after a failed make: " + again.Message); }
            return null;
        }
    }

    internal void Forget()
    {
        if (hq != null) UnityEngine.Object.Destroy(hq.gameObject);
        hq = null;
        if (hooked)
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            hooked = false;
        }
        if (owner != null && ownedEntry != null) owner.factions.Remove(ownedEntry);
        owner = null;
        ownedEntry = null;
        CustomFactionKit.UnregisterFaction(Key, faction);
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode != LoadSceneMode.Single) return;
        try { Forget(); }
        catch (Exception e) { Plugin.Logger?.LogWarning("[Spooktober] " + Key + " forget failed: " + e.Message); }
    }
}
