using System;
using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Core.Contracts
{
    internal enum UrbanSiegeEventKind : byte
    {
        FloorHeld,
        StrongpointCollapsed,
        BreachStarted,
        BreachCleared,
        StrongpointSurrendered,
        CityCleared
    }

    internal readonly struct UrbanZoneSummary
    {
        public readonly string AirbaseName;
        public readonly int UrbanTier;
        public readonly int IntactStrongpoints;
        public readonly int InitialStrongpoints;
        public readonly float SiegeFloor;
        public readonly float DefenseMultiplier;
        public readonly float ArmorMultiplier;
        public readonly int ActiveBreaches;
        public readonly bool IsHostile;
        public readonly bool IsContested;

        public UrbanZoneSummary(
            string airbaseName,
            int urbanTier,
            int intactStrongpoints,
            int initialStrongpoints,
            float siegeFloor,
            float defenseMultiplier,
            float armorMultiplier,
            int activeBreaches,
            bool isHostile,
            bool isContested)
        {
            AirbaseName = airbaseName;
            UrbanTier = urbanTier;
            IntactStrongpoints = intactStrongpoints;
            InitialStrongpoints = initialStrongpoints;
            SiegeFloor = siegeFloor;
            DefenseMultiplier = defenseMultiplier;
            ArmorMultiplier = armorMultiplier;
            ActiveBreaches = activeBreaches;
            IsHostile = isHostile;
            IsContested = isContested;
        }
    }

    internal readonly struct StrongpointPip
    {
        public readonly GlobalPosition Position;
        public readonly bool IsFriendly;
        public readonly int DamageStage;
        public readonly bool IsBreaching;
        public readonly bool IsSpotted;

        public StrongpointPip(GlobalPosition position, bool isFriendly, int damageStage, bool isBreaching, bool isSpotted)
        {
            Position = position;
            IsFriendly = isFriendly;
            DamageStage = damageStage;
            IsBreaching = isBreaching;
            IsSpotted = isSpotted;
        }
    }

    internal interface IUrbanSiegeView
    {
        bool TryGetZoneAt(GlobalPosition point, FactionHQ viewer, out UrbanZoneSummary summary);
        bool TryGetApproachStatus(out UrbanZoneSummary summary);
        void CopyVisibleStrongpoints(FactionHQ viewer, List<StrongpointPip> buffer);
        event Action<UrbanSiegeEventKind, string, int> OnSiegeEvent;
    }
}
