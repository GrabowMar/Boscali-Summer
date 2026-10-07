using UnityEngine;

namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal static class FormationSlot
    {
        public static Vector3 Local(int slot)
        {
            int rank = slot / 2;
            float side = slot % 2 == 0 ? 1f : -1f;
            return new Vector3(side * (45f + 30f * rank), 5f * rank, -55f - 35f * rank);
        }

        public static Vector3 BigLocal(int slot)
        {
            int rank = slot / 2;
            float side = slot % 2 == 0 ? 1f : -1f;
            return new Vector3(side * (120f + 60f * rank), 12f + 6f * rank, -80f - 50f * rank);
        }

        public static int FirstFree(System.Collections.Generic.ICollection<int> used)
        {
            int slot = 0;
            while (used.Contains(slot)) slot++;
            return slot;
        }

        public static Vector3 World(Vector3 position, Vector3 forward, Vector3 right, Vector3 up, int slot, bool big, float span = 0f)
        {
            Vector3 local = big ? BigLocal(slot) : Local(slot);
            float clear = Mathf.Max(0f, span * 0.5f - 30f);
            local += new Vector3(Mathf.Sign(local.x) * clear, 0f, -clear * 0.5f);
            return position + right * local.x + up * local.y + forward * local.z;
        }
    }
}
