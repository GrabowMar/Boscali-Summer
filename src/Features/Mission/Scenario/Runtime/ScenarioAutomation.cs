#if !PUBLIC_RELEASE
using System.Collections.Generic;
using BoscaliSummer.Features.Scenario.Domain;

namespace BoscaliSummer.Features.Scenario.Runtime
{
    // Sim hooks (nomodkit tests/ingame/scenario-*.json, "call" op): walk a story mission nobody is flying.
    public static class ScenarioAutomation
    {
        // args.objectives: comma list. Completes them the way the story's own `complete` action does.
        public static object Complete(Dictionary<string, object> args)
        {
            ScenarioHost host = ScenarioHost.Active;
            string names = Text(args, "objectives");
            if (host == null || names.Length == 0) return "no script";
            host.Objectives(ActionKind.Complete, names.Split(','));
            return "ok";
        }

        // "<script id> finished=<0|1> luck=<left> flags=<a,b,...>"
        public static object State(Dictionary<string, object> args)
        {
            ScenarioHost host = ScenarioHost.Active;
            return host == null ? "no script" : host.Describe();
        }

        // args.units: comma list. "name=x,y,z" in scene coordinates for each, or "gone".
        public static object World(Dictionary<string, object> args)
        {
            ScenarioHost host = ScenarioHost.Active;
            string names = Text(args, "units");
            return host == null || names.Length == 0 ? "no script" : host.Where(names);
        }

        // args.points: "x,z;x,z;..." in map coordinates. The ground under each: "x,z=height (slope)" or "x,z=none".
        // Script heights come from here: a rebaked map moves the ground, and a vehicle spawned under it falls out of the world.
        public static object Ground(Dictionary<string, object> args)
        {
            var parts = new List<string>();
            foreach (string point in Text(args, "points").Split(';'))
            {
                string[] xz = point.Split(',');
                if (xz.Length != 2 || !float.TryParse(xz[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float x) ||
                    !float.TryParse(xz[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float z)) continue;
                const float top = 3000f;
                UnityEngine.Vector3 from = new GlobalPosition(x, top, z).ToLocalPosition();
                parts.Add(point + "=" + (UnityEngine.Physics.Raycast(from, UnityEngine.Vector3.down, out UnityEngine.RaycastHit hit, 2f * top, PhysicsLayers.StaticsMask, UnityEngine.QueryTriggerInteraction.Ignore)
                    ? (top - hit.distance).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " (" + hit.normal.y.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + ")" : "none"));
            }
            return string.Join(" ", parts);
        }

        private static string Text(Dictionary<string, object> args, string key) =>
            args != null && args.TryGetValue(key, out object value) && value != null ? value.ToString() : "";
    }
}
#endif
