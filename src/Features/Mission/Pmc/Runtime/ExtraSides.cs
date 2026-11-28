using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;
using Mirage;
using NuclearOption.SavedMission;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Scenario;
using BoscaliSummer.Features.Pmc.Configuration;

namespace BoscaliSummer.Features.Pmc.Runtime
{
    internal sealed class ExtraSide
    {
        private static readonly FieldInfo SceneIdField = AccessTools.Field(typeof(NetworkIdentity), "_sceneId");

        internal readonly string Key;
        internal Faction Faction;
        internal FactionHQ Hq;
        internal readonly HashSet<int> UnitIds = new HashSet<int>();
        internal readonly HashSet<PersistentID> UnitPids = new HashSet<PersistentID>();

        internal ExtraSide(string key) => Key = key;

        internal bool Wanted(Mission mission) => Faction != null && mission != null && mission.TryGetFaction(Key, out _);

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
            ManualLogSource log = ExtraSides.Log;
            try
            {
                GameObject parent = GameObject.Find("SceneEssentials/FactionHQ");
                var go = new GameObject("FactionHQ_" + Key);
                if (parent != null) go.transform.SetParent(parent.transform);
                NetworkIdentity identity = go.AddComponent<NetworkIdentity>();
                SceneIdField?.SetValue(identity, FreshSceneId());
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
                    return null;
                }

                MissionStatsTracker stats = go.AddComponent<MissionStatsTracker>();
                hq.faction = Faction;
                hq.missionStatsTracker = stats;
                stats.hq = hq;

                if (!FactionRegistry.factions.Contains(Faction)) FactionRegistry.factions.Add(Faction);
                FactionRegistry.factionLookup[Key] = Faction;
                MissionManager.CurrentMission?.EnsureFactionExists(Faction, out _);
                Hq = hq;
                log?.LogInfo(Key == SideNames.Pmc ? "[Pmc] HQ made." : "[Pmc] " + Key + " HQ made.");
                TrySpawn();
                return hq;
            }
            catch (Exception e)
            {
                log?.LogError("[Pmc] " + Key + " HQ could not be made: " + e);
                return null;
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
                som.Spawn(identity.gameObject);
                ExtraSides.Log?.LogInfo((Key == SideNames.Pmc ? "[Pmc] HQ" : "[Pmc] " + Key + " HQ") + " spawned, net id " + identity.NetId + ".");
            }
            catch (Exception e) { ExtraSides.Log?.LogWarning("[Pmc] " + Key + " HQ spawn failed: " + e.Message); }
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
    }

    internal static class ExtraSides
    {
        internal static ExtraSide Pmc, Pirates;
        internal static ExtraSide[] All = Array.Empty<ExtraSide>();
        internal static ServerObjectManager Som;
        internal static ManualLogSource Log;

        internal static void Install(PmcSettings settings, ManualLogSource log)
        {
            Log = log;
            Pmc = new ExtraSide(SideNames.Pmc)
            {
                Faction = Build(SideNames.Pmc, settings.Tag.Value, settings.DisplayName.Value,
                    PmcColor.TryParse(settings.Color.Value, out float r, out float g, out float b, out float a) ? new Color(r, g, b, a) : new Color(0.2f, 0.8f, 0.2f, 1f))
            };
            Pirates = new ExtraSide(SideNames.Pirates) { Faction = Build(SideNames.Pirates, "PIR", "Pirates", new Color(0.78f, 0.24f, 0.16f, 1f)) };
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
            FieldInfo convoys = AccessTools.Field(typeof(Faction), "convoyGroups");
            convoys?.SetValue(faction, Activator.CreateInstance(convoys.FieldType));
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
}
