using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;
using UnityEngine.UI;

namespace BoscaliSummer.Core.Game
{
    /// <summary>
    /// Null-safe access to common game state: whether this machine is the host, the local player's live aircraft and faction,
    /// removing a unit, night vision and cockpit screen buttons.
    /// </summary>
    internal static class GameAccess
    {
        public static float GetMapBuildingHitPoints(MapBuilding building) => building != null ? building.hitPoints : 100f;

        public static void SetMapBuildingHitPoints(MapBuilding building, float hitPoints)
        {
            if (building != null) building.hitPoints = hitPoints;
        }

        public static bool TryGetMapBuilding(MapBuildingSet set, int index, out MapBuilding building)
        {
            building = null;
            MapBuilding[] buildings = set != null ? set.mapBuildings : null;
            if (buildings == null || index < 0 || index >= buildings.Length) return false;
            building = buildings[index];
            return building != null;
        }

        public static List<Button> GetLeftMfdButtons(VirtualMFD mfd) => mfd == null ? null : mfd.leftButtons;
        public static List<Button> GetRightMfdButtons(VirtualMFD mfd) => mfd == null ? null : mfd.rightButtons;
        public static List<MFDScreen> GetLeftMfdScreens(VirtualMFD mfd) => mfd == null ? null : mfd.leftScreens;
        public static List<MFDScreen> GetRightMfdScreens(VirtualMFD mfd) => mfd == null ? null : mfd.rightScreens;
        public static AudioSource GetCurrentMusicSource(MusicManager music) => music == null ? null : music.currentSource;
        public static AudioSource GetFadeMusicSource(MusicManager music) => music == null ? null : music.fadeSource;

        public static List<Radar> GetHqRadars(FactionHQ hq) => hq == null ? null : hq.radars;

        public static Unit GetAiCurrentTarget(AIPilotCombatModes modes) => modes == null ? null : modes.currentTarget;

        public static void SetAiCurrentTarget(AIPilotCombatModes modes, Unit target)
        {
            if (modes != null) modes.currentTarget = target;
        }

        public static Unit GetAiHeloCurrentTarget(AIHeloCombatState modes) => modes == null ? null : modes.currentTarget;

        public static void SetAiHeloCurrentTarget(AIHeloCombatState modes, Unit target)
        {
            if (modes != null) modes.currentTarget = target;
        }

        public static Renderer[] GetCockpitRenderers(Aircraft aircraft) => aircraft == null ? null : aircraft.cockpitRenderers;

        public static bool TryGetNightVisionState(out bool selected, out bool active)
        {
            selected = active = false;
            NightVision nv = NightVision.i;
            if (nv == null) return false;
            // 0.35 dropped the selected/active pair: the goggle volume's enabled flag is the one state.
            selected = active = nv.postProcessing != null && nv.postProcessing.enabled;
            return true;
        }

        public static bool SetNightVisionSelected(bool on)
        {
            NightVision nv = NightVision.i;
            if (nv == null) return false;
            UnityEngine.Rendering.Volume volume = nv.postProcessing;
            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            if (volume != null && level != null && level.PostProcessing != null && volume.enabled != on)
            {
                volume.enabled = on;
                level.PostProcessing.enabled = !on;
            }
            return true;
        }

        public static bool TryGetNightVisionRig(out UnityEngine.Rendering.Volume volume, out float gainMin, out float gainMax)
        {
            volume = null;
            gainMin = gainMax = 0f;
            NightVision nv = NightVision.i;
            if (nv == null) return false;
            volume = nv.postProcessing;
            gainMin = nv.gainMin;
            gainMax = nv.gainMax;
            return volume != null;
        }

        public static List<IRSource> GetIrSources(Unit unit) => unit == null ? null : unit.IRSources;

        public static bool IsServer()
        {
            try
            {
                NetworkManagerNuclearOption network = NetworkManagerOrNull;
                return network != null && network.Server != null && network.Server.Active;
            }
            catch (System.Exception ex)
            {
                ModLog.WarnOnce("GameAccess.IsServer", ex);
                return false;
            }
        }

        public static NetworkManagerNuclearOption NetworkManagerOrNull =>
            NetworkManagerNuclearOption.IsLoaded ? NetworkManagerNuclearOption.i : null;

        // Takes a unit out of the game on every machine, without a wreck. Host only.
        public static void Despawn(Unit unit)
        {
            if (unit == null) return;
            NetworkManagerNuclearOption network = NetworkManagerOrNull;
            Mirage.ServerObjectManager objects = network != null ? network.ServerObjectManager : null;
            if (objects != null && unit.Identity != null) objects.Destroy(unit.Identity, !unit.Identity.IsSceneObject);
            else Object.Destroy(unit.gameObject);
        }

        public static Encyclopedia EncyclopediaOrNull => Encyclopedia.loader.IsLoaded ? Encyclopedia.i : null;

        public static GameAssets GameAssetsOrNull => GameAssets.loader.IsLoaded ? GameAssets.i : null;

        private static VLSBooster vlsBooster;

        public static VLSBooster VlsBoosterOrNull()
        {
            if (vlsBooster != null) return vlsBooster;
            Encyclopedia e = EncyclopediaOrNull;
            if (e == null) return null;
            foreach (WeaponMount mount in e.weaponMounts)
            {
                GameObject prefab = mount != null && mount.info != null ? mount.info.weaponPrefab : null;
                VLSBooster found = prefab != null ? prefab.GetComponentInChildren<VLSBooster>(true) : null;
                if (found != null) return vlsBooster = found;
            }
            return null;
        }

        public static bool IsLive(Unit unit) => unit != null && !unit.disabled;

        public static bool IsLive(Aircraft aircraft, bool allowEjected = false) =>
            aircraft != null && !aircraft.disabled && (allowEjected || !aircraft.HasEjected());

        public static bool TryGetLiveLocalAircraft(out Aircraft aircraft, bool allowEjected = false)
        {
            if (GameManager.GetLocalAircraft(out Aircraft local) && IsLive(local, allowEjected))
            {
                aircraft = local;
                return true;
            }
            aircraft = null;
            return false;
        }

        public static bool TryGetLocalFaction(out FactionHQ hq)
        {
            hq = null;
            if (!GameManager.GetLocalHQ(out FactionHQ local) || local == null || local.faction == null)
                return false;
            hq = local;
            return true;
        }

        public static bool TryGetActiveObjectives(FactionHQ hq, out List<NuclearOption.SavedMission.Objective> objectives)
        {
            objectives = null;
            return hq != null && MissionManager.Runner != null &&
                MissionPosition.TryGetActiveObjectives(hq, out objectives) && objectives != null;
        }
    }
}
