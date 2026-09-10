namespace BoscaliSummer.Features.DynamicOperations.Domain
{
    internal static class ContractSelection
    {
        public static bool TryPick(ContractCard[] cards, int count, float selfX, float selfZ, int selectedId,
            out ContractCard best, out float bestDistance)
        {
            best = default;
            bestDistance = float.NaN;
            bool found = false;
            if (cards == null || selectedId < 0) return false;
            for (int i = 0; i < count && i < cards.Length; i++)
            {
                ContractCard card = cards[i];
                float distance = card.HasMarker && float.IsFinite(selfX) && float.IsFinite(selfZ)
                    ? ContractMarkerMath.Distance(selfX, selfZ, card.X, card.Z)
                    : float.NaN;
                if (card.Id != selectedId && !Visible(card, distance)) continue;
                if (found && !ComesFirst(card, distance, best, bestDistance, selectedId)) continue;
                best = card;
                bestDistance = distance;
                found = true;
            }
            return found;
        }

        public static bool Visible(ContractCard card, float distance)
        {
            if (!card.HasMarker) return true;
            if (!float.IsFinite(distance)) return true;
            return distance <= OperationMarkerCopy.VicinityBand(card.Radius);
        }

        public static bool ComesFirst(ContractCard candidate, float candidateDistance, ContractCard current, float currentDistance, int selectedId = 0)
        {
            if (selectedId > 0 && (candidate.Id == selectedId) != (current.Id == selectedId)) return candidate.Id == selectedId;
            int a = Group(candidate, candidateDistance);
            int b = Group(current, currentDistance);
            if (a != b) return a < b;
            if (a == 1 && candidateDistance != currentDistance) return candidateDistance < currentDistance;
            return candidate.Id < current.Id;
        }

        private static int Group(ContractCard card, float distance)
        {
            if (!card.HasMarker) return 2;
            if (!float.IsFinite(distance)) return 2;
            return distance <= card.Radius ? 0 : 1;
        }
    }
}
