using System.Collections.Generic;
using System.Text;

namespace BoscaliSummer.Features.Command.Presentation.MapUi
{
    internal static class MfdMissionLabels
    {
        public static string TypeSummary(IEnumerable<string> typeNames)
        {
            if (typeNames == null) return "";
            var counts = new Dictionary<string, int>();
            var order = new List<string>();
            foreach (string name in typeNames)
            {
                string label = ObjectiveTypeLabel(name);
                if (!counts.TryGetValue(label, out int count)) order.Add(label);
                counts[label] = count + 1;
            }
            if (order.Count == 0) return "";

            for (int i = 1; i < order.Count; i++)
            {
                string candidate = order[i];
                int weight = counts[candidate];
                int at = i - 1;
                while (at >= 0 && counts[order[at]] < weight)
                {
                    order[at + 1] = order[at];
                    at--;
                }
                order[at + 1] = candidate;
            }
            var text = new StringBuilder();
            for (int i = 0; i < order.Count; i++)
            {
                if (i > 0) text.Append("   ·   ");
                text.Append(order[i]).Append(' ').Append(counts[order[i]]);
            }
            return text.ToString();
        }

        public static string ObjectiveTypeLabel(string typeName)
        {
            switch (typeName)
            {
                case "DestroyUnits": return "DESTROY";
                case "CrashAircraft": return "AIR LOSS";
                case "CaptureAirbase": return "CAPTURE";
                case "ReachUnits": return "REACH";
                case "ReachWaypoints": return "REACH";
                case "SuccessfulSortie": return "SORTIE";
                case "WaitSeconds": return "HOLD";
                case "CompleteOtherObjective": return "LINKED";
                case "DialogueBox": return "BRIEF";
                case "SpotUnit": return "SURVEIL";
                default: return "OBJECTIVE";
            }
        }
    }
}
