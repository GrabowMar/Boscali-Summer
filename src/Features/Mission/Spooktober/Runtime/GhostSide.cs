using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Mirage;
using NuclearOption.SavedMission;
using UnityEngine;
using UnityEngine.SceneManagement;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.Spooktober.Runtime
{
    internal static class GhostSide
    {
        internal const string Key = "GHOST";

        internal static readonly SpookSide Side = new SpookSide(Key, new Color(0.62f, 0.94f, 0.68f, 1f));

        internal static bool IsGhost(FactionHQ candidate) => Side.Owns(candidate);

        internal static bool Made => Side.Made;

        internal static FactionHQ Ensure() => Side.Ensure();

        internal static void Forget() => Side.Forget();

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

    internal sealed class SpookSide
    {
        private static readonly FieldInfo SceneIdField = AccessTools.Field(typeof(NetworkIdentity), "_sceneId");

        internal readonly string Key;
        private readonly Color colour;
        private Faction faction;
        private FactionHQ hq;
        private bool hooked, refusedLogged;

        internal SpookSide(string key, Color colour)
        {
            Key = key;
            this.colour = colour;
        }

        internal bool Owns(FactionHQ candidate) => candidate != null && faction != null && candidate.faction == faction;

        internal bool Made => hq != null;

        internal FactionHQ HQ => hq;

        internal FactionHQ Ensure()
        {
            if (hq != null) return hq;
            var networkManager = GameAccess.IsServer() ? GameAccess.NetworkManagerOrNull : null;
            ServerObjectManager som = networkManager != null ? networkManager.ServerObjectManager : null;
            if (som == null || SceneIdField == null) return null;
            if (GhostSide.RemoteClients())
            {
                if (!refusedLogged) Plugin.Logger.LogWarning("[Spooktober] " + Key + " refused: remote clients are connected (single player only for now).");
                refusedLogged = true;
                return null;
            }
            if (!hooked)
            {
                SceneManager.sceneLoaded += (scene, mode) =>
                {
                    if (mode != LoadSceneMode.Single) return;
                    try { Forget(); }
                    catch (Exception e) { Plugin.Logger.LogWarning("[Spooktober] " + Key + " forget failed: " + e.Message); }
                };
                hooked = true;
            }
            GameObject go = null;
            try
            {
                if (faction == null) faction = Build();
                go = new GameObject("FactionHQ_" + Key);
                GameObject parent = GameObject.Find("SceneEssentials/FactionHQ");
                if (parent != null) go.transform.SetParent(parent.transform);
                NetworkIdentity identity = go.AddComponent<NetworkIdentity>();
                SceneIdField?.SetValue(identity, FreshSceneId());
                FactionHQ made;
                try { made = go.AddComponent<FactionHQ>(); }
                catch (Exception e)
                {
                    Plugin.Logger.LogWarning("[Spooktober] FactionHQ complained while being added (expected): " + e.Message);
                    made = go.GetComponent<FactionHQ>();
                }
                if (made == null) throw new InvalidOperationException("no FactionHQ could be added");
                MissionStatsTracker stats = go.AddComponent<MissionStatsTracker>();
                made.faction = faction;
                made.missionStatsTracker = stats;
                stats.hq = made;

                made.RearmMissionController = go.AddComponent<RearmMissionController>();

                if (!FactionRegistry.factions.Contains(faction)) FactionRegistry.factions.Add(faction);
                FactionRegistry.factionLookup[Key] = faction;

                Mission mission = MissionManager.CurrentMission;
                if (mission != null)
                {
                    mission.EnsureFactionExists(faction, out MissionFaction entry);
                    entry.preventJoin = true;
                }
                som.Spawn(identity);

                FactionRegistry.HQLookup.Remove(faction);
                hq = made;
                Plugin.Logger.LogInfo("[Spooktober] " + Key + " HQ made and spawned, net id " + identity.NetId + "; factions " +
                                      FactionRegistry.factions.Count + ", listed HQs " + FactionRegistry.HQLookup.Count + ".");
                return hq;
            }
            catch (Exception e)
            {
                Plugin.Logger.LogError("[Spooktober] " + Key + " HQ could not be made: " + e);
                if (go != null) UnityEngine.Object.Destroy(go);
                try { Forget(); }
                catch (Exception again) { Plugin.Logger.LogWarning("[Spooktober] " + Key + " forget after a failed make: " + again.Message); }
                return null;
            }
        }

        internal void Forget()
        {
            if (hq != null) UnityEngine.Object.Destroy(hq.gameObject);
            hq = null;
            if (faction == null) return;
            FactionRegistry.factions.Remove(faction);
            if (FactionRegistry.factionLookup.TryGetValue(Key, out Faction listed) && listed == faction) FactionRegistry.factionLookup.Remove(Key);
            FactionRegistry.HQLookup.Remove(faction);
            Mission mission = MissionManager.CurrentMission;
            if (mission != null && mission.TryGetFaction(Key, out MissionFaction entry)) mission.factions.Remove(entry);
        }

        private static ulong FreshSceneId()
        {
            var taken = new HashSet<ulong>();
            if (SceneIdField != null)
                foreach (NetworkIdentity existing in Resources.FindObjectsOfTypeAll<NetworkIdentity>())
                    taken.Add((ulong)SceneIdField.GetValue(existing));
            var random = new System.Random();
            var bytes = new byte[8];
            ulong id;
            do { random.NextBytes(bytes); id = BitConverter.ToUInt64(bytes, 0); } while (id == 0 || taken.Contains(id));
            return id;
        }

        private Faction Build()
        {
            Faction made = ScriptableObject.CreateInstance<Faction>();

            made.hideFlags = HideFlags.DontUnloadUnusedAsset;
            made.name = Key;
            made.factionName = Key;
            made.factionTag = Key;
            made.factionExtendedName = Key;
            made.color = colour;
            made.selectedColor = Color.Lerp(made.color, Color.white, 0.3f);
            var texture = new Texture2D(4, 4, TextureFormat.RGBA32, false) { hideFlags = HideFlags.DontUnloadUnusedAsset };
            var pixels = new Color[16];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = made.color;
            texture.SetPixels(pixels);
            texture.Apply();
            made.factionColorLogo = Sprite.Create(texture, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 100f);
            made.factionHeaderSprite = made.factionColorLogo;
            made.factionGrayscaleLogo = made.factionColorLogo;
            FieldInfo convoys = AccessTools.Field(typeof(Faction), "convoyGroups");
            convoys?.SetValue(made, Activator.CreateInstance(convoys.FieldType));
            return made;
        }
    }
}
