using System;
using System.Globalization;
using BoscaliSummer.Core.Diagnostics;
using NuclearOption.SavedMission;
using UnityEngine;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal static class SpaceHeliFob
    {
        internal const string Prefix = SupportNaming.Prefix + "HeliFob:";
        private const string DisplayName = "OPS HELI FOB";

        internal static Airbase Create(Spawner spawner, FactionHQ owner, GlobalPosition center,
            GlobalPosition first, GlobalPosition second, int serial)
        {
            if (MissionManager.CurrentMission == null || GameAssets.i == null || GameAssets.i.airbasePrefab == null)
                throw new InvalidOperationException("Native airbase prefab is unavailable");
            string name = Prefix + FormattableString.Invariant(
                $"{serial}:{center.x:F2}:{center.y:F2}:{center.z:F2}:{first.x:F2}:{first.y:F2}:{first.z:F2}:{second.x:F2}:{second.y:F2}:{second.z:F2}");
            SavedAirbase data = CreateData(name, center, first, second);
            data.faction = owner.faction.factionName;
            try
            {
                return MissionManager.CurrentMission.SpawnCustomAirbase(data, spawner.ServerObjectManager);
            }
            catch
            {
                Remove(data.Airbase);
                throw;
            }
        }

        // Airbase's native spawn rehydrates mission-defined custom bases by name. Runtime sites
        // carry their global layout in that same initial sync field, including for late joiners.
        internal static SavedAirbase ClientData(string name)
        {
            if (string.IsNullOrEmpty(name) || !name.StartsWith(Prefix, StringComparison.Ordinal)) return null;
            string[] fields = name.Substring(Prefix.Length).Split(':');
            if (fields.Length != 10 || !ReadPosition(fields, 1, out GlobalPosition center) ||
                !ReadPosition(fields, 4, out GlobalPosition first) || !ReadPosition(fields, 7, out GlobalPosition second)) return null;
            return CreateData(name, center, first, second);
        }

        private static bool ReadPosition(string[] fields, int start, out GlobalPosition point)
        {
            point = default;
            if (!ReadNumber(fields[start], out float x) || !ReadNumber(fields[start + 1], out float y) ||
                !ReadNumber(fields[start + 2], out float z)) return false;
            point = new GlobalPosition(x, y, z);
            return true;
        }

        private static bool ReadNumber(string field, out float value) =>
            float.TryParse(field, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);

        private static SavedAirbase CreateData(string name, GlobalPosition center, GlobalPosition first, GlobalPosition second)
        {
            var data = new SavedAirbase
            {
                UniqueName = name,
                DisplayName = DisplayName,
                Capturable = false,
                CaptureRange = 80f,
                Center = center,
                SelectionPosition = new GlobalPosition(center.x, center.y + 12f, center.z - 22f)
            };
            data.VerticalLandingPoints.Add(first);
            data.VerticalLandingPoints.Add(second);
            data.ServicePoints.Add(first);
            data.ServicePoints.Add(second);
            return data;
        }

        internal static void Remove(Airbase fob)
        {
            if (fob == null) return;
            try
            {
                if (fob.CurrentHQ != null) fob.CurrentHQ.RemoveAirbase(fob);
                if (fob.IsServer && fob.ServerObjectManager != null) fob.ServerObjectManager.Destroy(fob.gameObject);
            }
            catch (Exception e) { PatchGuard.Report("Support.SpaceHeliFob.Remove", e); }
            finally { if (fob != null) UnityEngine.Object.Destroy(fob.gameObject); }
        }
    }
}
