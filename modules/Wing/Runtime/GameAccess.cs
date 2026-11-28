using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace BoscaliSummer.Modules.Wing.Runtime
{
    internal static partial class GameAccess
    {
        private static AccessTools.FieldRef<AIPilotLandingState, Airbase> landingAirbaseRef;
        private static AccessTools.FieldRef<AIHeloLandingState, Airbase.VerticalLandingPoint>
            heloLandingPointRef;

        public static bool LandingDestinationAvailable { get; private set; }

        private static AccessTools.FieldRef<Hangar, GameObject> hangarSpawnedObjectRef;

        public static bool HangarSpawnAvailable { get; private set; }

        public static void Initialise()
        {
            try
            {
                landingAirbaseRef = Field<AIPilotLandingState, Airbase>("airbase");
                heloLandingPointRef =
                    Field<AIHeloLandingState, Airbase.VerticalLandingPoint>("landingPoint");
                LandingDestinationAvailable = true;
            }
            catch (Exception landing)
            {
                LandingDestinationAvailable = false;
                WingLog.Logger.LogWarning(
                    "Landing destination unreadable (" + landing.Message +
                    "). RTB will not be drawn on the map.");
            }

            try
            {
                hangarSpawnedObjectRef = Field<Hangar, GameObject>("spawnedObject");
                HangarSpawnAvailable = true;
            }
            catch (Exception hangar)
            {
                HangarSpawnAvailable = false;
                WingLog.Logger.LogWarning(
                    "Hangar spawn unreadable (" + hangar.Message +
                    "). Hangar deliveries will wait for the unit registry.");
            }

            InitialiseFlight();
        }

        private static AccessTools.FieldRef<TClass, TField> Field<TClass, TField>(string name)
        {
            FieldInfo info = Require(AccessTools.Field(typeof(TClass), name),
                                     typeof(TClass).Name + "." + name);
            return AccessTools.FieldRefAccess<TClass, TField>(info);
        }

        private static T Require<T>(T member, string description) where T : class
        {
            if (member == null) throw new MissingMemberException("could not resolve " + description);
            return member;
        }

        public static bool TryGetLandingAirbase(AIPilotLandingState state, out Airbase airbase)
        {
            airbase = null;
            if (!LandingDestinationAvailable || state == null) return false;
            try { airbase = landingAirbaseRef(state); }
            catch { return false; }
            return airbase != null;
        }

        public static bool TryGetLandingPad(AIHeloLandingState state, out Airbase.VerticalLandingPoint pad)
        {
            pad = null;
            if (!LandingDestinationAvailable || state == null) return false;
            try { pad = heloLandingPointRef(state); }
            catch { return false; }
            return pad != null;
        }

        public static GameObject GetHangarSpawnedObject(Hangar hangar)
        {
            if (!HangarSpawnAvailable || hangar == null) return null;
            try { return hangarSpawnedObjectRef(hangar); }
            catch { return null; }
        }
    }
}
