using BepInEx.Configuration;

namespace BoscaliSummer.Core.Config
{
    internal static class HostAuthority
    {
        public static ConfigEntryBase[] Entries(ModConfiguration s) => new ConfigEntryBase[]
        {
            s.Comms.PingSeconds, s.Comms.StickerSeconds, s.Comms.DrawingSeconds,
            s.Comms.AllowAllChannel, s.Comms.AllowDrawing,

            s.CombatAdjust.LinkDiscipline, s.CombatAdjust.LinkChance, s.CombatAdjust.LinkCloseRangeKm,
            s.CombatAdjust.TrackFog, s.CombatAdjust.FogScale, s.CombatAdjust.TrackExpirySeconds,
            s.CombatAdjust.MissileFailChance, s.CombatAdjust.CountermeasureScale,
            s.CombatAdjust.ArmourSmoke, s.CombatAdjust.ShipDecoys, s.CombatAdjust.SamEmcon,

            s.DynamicOperations.RewardMultiplier,

            s.Events.RotationGapMinSeconds, s.Events.RotationGapMaxSeconds,
            s.Events.EffectStrength, s.Events.SuperEventsEnabled,

            s.FireAndDestruction.FiresEnabled, s.FireAndDestruction.FireIntensity,
            s.FireAndDestruction.ActiveFireLimit,
            s.FireAndDestruction.DemolishUnoccupiedBuildings,

            s.Nation.Enabled, s.Nation.StartingStock, s.Nation.FactoryCost,

            s.HighCommand.EconomyEnabled, s.HighCommand.StipendIntervalSeconds,
            s.HighCommand.StipendBaseAmount, s.HighCommand.MaximumStipends,
            s.HighCommand.BountyBaseFunds, s.HighCommand.BountyComponentFunds,
            s.HighCommand.BountyTheaterFunds, s.HighCommand.TransfersEnabled,
            s.HighCommand.TransferMinSeconds, s.HighCommand.TransferMaxSeconds,
            s.HighCommand.DisruptionSeconds, s.HighCommand.PostRespawnSeconds,

            s.Progression.ScorePerPoint, s.Progression.MaximumPoints,

            s.Squad.PilotLives, s.Squad.EnemyAceHunts, s.Squad.HeatThreshold, s.Squad.HuntCooldown,

            s.Support.ReconEnabled, s.Support.FortifyEnabled, s.Support.ArtilleryEnabled,
            s.Support.EmpEnabled, s.Support.ElintEnabled,
            s.Support.FlareBarrageEnabled, s.Support.SarSceneRadius,
            s.Support.SatCameraEnabled, s.Support.OpticalSceneRadius,
            s.Support.WatchOfficerEnabled, s.Support.CyberEnabled, s.Support.SofEnabled,
            s.Support.OpsEnabled, s.Support.AiFactionsEnabled,
            s.Support.ElintRadius, s.Support.EmpRadius, s.Support.FlareBarrageRadius, s.Support.FlareBarrageCount,
            s.Support.FlareBarrageDuration, s.Support.MaximumRange,
            s.Support.PerkPriceScale, s.Support.FrontSeed, s.Support.FrontShare, s.Support.FrontShareCap,
            s.Support.ProgrammeCostScale, s.Support.SpacePadCap, s.Support.SpaceSatsPerPad, s.Support.SpaceKineticCap,

            s.TheaterOps.FrontlineTacticsEnabled, s.TheaterOps.AiStaffConvoys,

            s.Trenches.GrowthIntervalSeconds, s.Trenches.MaxTrenchPositions,

            s.UrbanCombat.GarrisonsEnabled, s.UrbanCombat.GarrisonsPerZone,
            s.UrbanCombat.AirDefenseCampsPerZone,
            s.UrbanCombat.TroopsPerDeploy, s.UrbanCombat.SiegeEnabled,
            s.UrbanCombat.SiegeDefenseScale, s.UrbanCombat.SiegeArmorBonus,
            s.UrbanCombat.StrikeSuppression,

            s.Weather.TapeMoves, s.Weather.Pace, s.Weather.MinConditions, s.Weather.MaxConditions,
            s.Weather.WindVariability, s.Weather.TurbulenceMultiplier,

            s.Diagnostics.BypassRequirements, s.Diagnostics.DisableOpsCooldowns,
        };

        public static ConfigEntryBase[] Switches(ModConfiguration s) => new ConfigEntryBase[]
        {
            s.Progression.Enabled, s.Support.Enabled, s.Command.Enabled, s.HighCommand.Enabled,
            s.TheaterOps.Enabled, s.DynamicOperations.Enabled, s.Events.Enabled, s.Comms.Enabled,
            s.Trenches.Enabled, s.Weather.Enabled, s.CombatAdjust.Enabled, s.SeaStructures.Enabled,
            s.Spooktober.Enabled, s.Ares.Enabled, s.Kaiju.Enabled,
        };

        public static string Key(ConfigEntryBase entry) =>
            entry.Definition.Section + "/" + entry.Definition.Key;
    }
}
