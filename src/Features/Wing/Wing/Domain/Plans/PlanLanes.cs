using System.Collections.Generic;
using BoscaliSummer.Features.Wing.Domain.Economy;

namespace BoscaliSummer.Features.Wing.Domain.Plans
{
    internal static class PlanLanes
    {
        public static bool ByElement(int lane, int element, bool inUse, IReadOnlyList<uint> laneIds, IReadOnlyList<uint> elementIds)
        {
            if (!inUse || (element == 0 && lane != 0)) return false;
            if (laneIds.Count == 0) return true;
            if (laneIds.Count != elementIds.Count) return false;
            foreach (uint id in laneIds)
                if (!Contains(elementIds, id)) return false;
            return true;
        }

        public static bool Recapture(int lane, int result, bool inUse, PlanKind kind) =>
            kind != PlanKind.Rtb && kind != PlanKind.Refit && result >= 0 && inUse && (lane == 0 || result != 0);

        public static bool OwnedElsewhere(int lane, uint id, IReadOnlyList<uint>[] laneIds, bool[] active)
        {
            for (int l = 0; l < laneIds.Length; l++)
                if (l != lane && active[l] && Contains(laneIds[l], id)) return true;
            return false;
        }

        public static bool Reaches(IReadOnlyList<uint> laneIds, int laneElement, uint id, int idElement) =>
            laneIds.Count > 0 ? Contains(laneIds, id) : idElement == laneElement;

        private static bool Contains(IReadOnlyList<uint> ids, uint id)
        {
            for (int i = 0; i < ids.Count; i++)
                if (ids[i] == id) return true;
            return false;
        }
    }
}
