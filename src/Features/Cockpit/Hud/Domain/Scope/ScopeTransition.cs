using System;

namespace BoscaliSummer.Features.Hud.Domain.Scope
{
    internal sealed class ScopeTransition
    {
        private int key = int.MinValue;
        private float from, to, at = float.NegativeInfinity;

        public float Height { get; private set; }

        public float Wipe { get; private set; } = 1f;

        public bool Running => Wipe < 1f || Math.Abs(Height - to) > 0.01f;

        public void Update(int pageKey, float targetHeight, float now)
        {
            if (pageKey != key)
            {
                from = key == int.MinValue ? targetHeight : Height;
                to = targetHeight;
                at = key == int.MinValue ? float.NegativeInfinity : now;
                key = pageKey;
            }
            else if (targetHeight != to) { from = Height; to = targetHeight; at = now; }
            float p = at == float.NegativeInfinity ? 1f : Math.Max(0f, Math.Min(1f, (now - at) / ScopeLayout.WipeSeconds));
            Wipe = p;
            float e = p * p * (3f - 2f * p);
            Height = (float)Math.Round(from + (to - from) * e);
        }

        public void Reset()
        {
            key = int.MinValue;
            Wipe = 1f;
            Height = to = from = 0f;
            at = float.NegativeInfinity;
        }
    }
}
