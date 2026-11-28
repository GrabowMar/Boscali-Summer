#if !PUBLIC_RELEASE
using System;
using System.Collections.Generic;
using BoscaliSummer.Core;

namespace BoscaliSummer.Features.Scenario.Runtime
{
    public static class ScenarioAutomation
    {
        public static Dictionary<string, object> State(Dictionary<string, object> args)
        {
            ScenarioHost host = ScenarioHost.Instance;
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NOMODKIT_SIM_SCENARIO")) || host == null)
                return new Dictionary<string, object> { ["ok"] = false, ["error"] = "requires a nomodkit scenario with the Scenario module installed" };
            return host.Report();
        }

        public static Dictionary<string, object> Audio(Dictionary<string, object> args)
        {
            ScenarioHost host = ScenarioHost.Instance;
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NOMODKIT_SIM_SCENARIO")) || host == null)
                return new Dictionary<string, object> { ["ok"] = false, ["error"] = "requires a nomodkit scenario with the Scenario module installed" };
            string action = args != null && args.TryGetValue("action", out object value) ? value as string : null;
            if (action == "resume") { host.enabled = true; return host.Report(); }
            if (action != "cancel" || !host.enabled)
                return new Dictionary<string, object> { ["ok"] = false, ["error"] = "use cancel on an enabled host, or resume" };
            host.Music("synthetic-warfront.mp3", 0.7f, false);
            object pending = host.Report()["audio_requests"];
            host.enabled = false;
            Dictionary<string, object> report = host.Report();
            report["requests_before_cancel"] = pending;
            return report;
        }

        public static Dictionary<string, object> World(Dictionary<string, object> args)
        {
            var report = new Dictionary<string, object> { ["ok"] = true, ["peace"] = Core.Scenario.FactionPeace.Any ? 1 : 0 };
            string names = args != null && args.TryGetValue("units", out object list) ? list as string : null;
            foreach (string name in (names ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string key = name.Trim();
                report["unit_" + key] = !UnitRegistry.customIDLookup.TryGetValue(key, out Unit unit) ? "absent"
                    : unit == null ? "gone" : unit.disabled ? "down" : unit.GlobalPosition().x.ToString("0") + " " + unit.GlobalPosition().z.ToString("0") + " y" + unit.GlobalPosition().y.ToString("0");
            }
            bool flying = GameManager.GetLocalAircraft(out Aircraft own) && own != null;
            report["pilot"] = !flying ? "none" : own.disabled ? "down" : own.GlobalPosition().x.ToString("0") + " " + own.GlobalPosition().y.ToString("0") + " " +
                own.GlobalPosition().z.ToString("0") + " " + (own.NetworkHQ?.faction != null ? own.NetworkHQ.faction.factionName : "?");
            var hqs = new List<FactionHQ>(FactionRegistry.GetAllHQs());
            foreach (string extra in new[] { Core.Scenario.SideNames.Pmc, Core.Scenario.SideNames.Pirates })
            {
                FactionHQ hq = FactionRegistry.HqFromName(extra);
                if (hq != null && !hqs.Contains(hq)) hqs.Add(hq);
            }
            hqs.RemoveAll(hq => hq == null || hq.faction == null);
            foreach (FactionHQ hq in hqs)
            {
                var counts = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (FactionHQ other in hqs) counts[other.faction.factionName] = 0;
                foreach (KeyValuePair<PersistentID, TrackingInfo> tracked in hq.trackingDatabase)
                {
                    if (!UnitRegistry.TryGetUnit(tracked.Key, out Unit unit) || unit.NetworkHQ == null || unit.NetworkHQ.faction == null) continue;
                    string side = unit.NetworkHQ.faction.factionName;
                    counts[side] = counts.TryGetValue(side, out int n) ? n + 1 : 1;
                }
                foreach (KeyValuePair<string, int> count in counts) report["tracks_" + hq.faction.factionName + "_" + count.Key] = count.Value;

                var leaks = new List<string>();
                foreach (KeyValuePair<PersistentID, TrackingInfo> tracked in hq.trackingDatabase)
                    if (UnitRegistry.TryGetUnit(tracked.Key, out Unit unit) && unit.NetworkHQ != null && unit.NetworkHQ.faction != null &&
                        Core.Scenario.FactionPeace.Between(hq.faction.factionName, unit.NetworkHQ.faction.factionName))
                        leaks.Add((unit.unitName ?? unit.name) + (unit.disabled ? " (down)" : ""));
                if (leaks.Count > 0) report["leaks_" + hq.faction.factionName] = string.Join(", ", leaks);
            }
            return report;
        }

        private static readonly HashSet<string> completed = new HashSet<string>();

        public static Dictionary<string, object> Complete(Dictionary<string, object> args)
        {
            ScenarioHost host = ScenarioHost.Instance;
            string names = args != null && args.TryGetValue("objectives", out object list) ? list as string : null;
            if (host == null || string.IsNullOrEmpty(names)) return new Dictionary<string, object> { ["ok"] = false, ["error"] = "needs the host and args.objectives" };

            if (args.TryGetValue("present", out object unitName) && !UnitRegistry.customIDLookup.ContainsKey((string)unitName)) return new Dictionary<string, object> { ["ok"] = true, ["skipped"] = 1 };
            if (!completed.Add(names)) return new Dictionary<string, object> { ["ok"] = true, ["skipped"] = 1 };
            host.Objectives(Core.Scenario.ActionKind.Complete, names.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries));
            return new Dictionary<string, object> { ["ok"] = true, ["skipped"] = 0 };
        }

        public static Dictionary<string, object> Disable(Dictionary<string, object> args)
        {
            int done = 0;
            var failed = new List<string>();
            string names = args != null && args.TryGetValue("units", out object list) ? list as string : null;
            foreach (string name in (names ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                if (UnitRegistry.customIDLookup.TryGetValue(name.Trim(), out Unit unit) && unit != null && !unit.disabled)
                {
                    try { unit.DisableUnit(); }
                    catch (Exception e)
                    {
                        failed.Add(name.Trim());
                        Plugin.Logger.LogError("[Scenario] disabling '" + name.Trim() + "' threw: " + e);
                    }
                    done++;
                }
            return new Dictionary<string, object> { ["ok"] = true, ["disabled"] = done, ["threw"] = string.Join(",", failed) };
        }

        public static Dictionary<string, object> Survey(Dictionary<string, object> args)
        {
            var report = new Dictionary<string, object> { ["ok"] = true };
            var bases = new List<string>();
            UnityEngine.Vector3 centre = default;
            string wanted = args != null && args.TryGetValue("airbase", out object name) ? name as string : null;
            foreach (KeyValuePair<string, Airbase> pair in FactionRegistry.airbaseLookup)
            {
                if (pair.Value == null || pair.Value.center == null) continue;
                GlobalPosition at = pair.Value.center.position.ToGlobalPosition();
                bases.Add(pair.Key + " " + at.x.ToString("0") + " " + at.y.ToString("0") + " " + at.z.ToString("0"));
                if (pair.Key == wanted) centre = new UnityEngine.Vector3(at.x, 0f, at.z);
            }
            report["airbases"] = string.Join(" | ", bases);
            if (args == null) return report;
            float Number(string key, float fallback) => args.TryGetValue(key, out object value) && value != null ? Convert.ToSingle(value) : fallback;
            float x = Number("x", centre.x), z = Number("z", centre.z), step = Number("step", 150f);
            int count = (int)Number("count", 15f);
            var rows = new List<string>();
            for (int row = 0; row < count; row++)
            {
                var cells = new List<string>();
                for (int column = 0; column < count; column++)
                {
                    float px = x + (column - count / 2) * step, pz = z + (count / 2 - row) * step;
                    UnityEngine.Vector3 from = new GlobalPosition(px, 5000f, pz).ToLocalPosition();
                    if (!UnityEngine.Physics.Raycast(from, UnityEngine.Vector3.down, out UnityEngine.RaycastHit hit, 6000f, (int)PhysicsLayers.StaticsMask,
                            UnityEngine.QueryTriggerInteraction.Ignore)) { cells.Add("-"); continue; }
                    bool ground = GameAssets.i != null && hit.collider.sharedMaterial == GameAssets.i.terrainMaterial;
                    cells.Add(hit.point.ToGlobalPosition().y.ToString("0") + (ground ? "" : "b"));
                }
                rows.Add(string.Join(" ", cells));
            }
            report["x"] = x; report["z"] = z; report["step"] = step;
            report["rows"] = string.Join(" / ", rows);
            return report;
        }
    }
}
#endif
