using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;

namespace BoscaliSummer.Features.Hud.Presentation.Scope
{
    internal static class StoreShapes
    {
        private enum Kind : byte { Body, Detail, Rib }

        private readonly struct Part
        {
            public readonly float[] Pts;
            public readonly bool Closed;
            public readonly Kind Kind;
            public Part(Kind kind, bool closed, params float[] pts) { Kind = kind; Closed = closed; Pts = pts; }
            public int N => Pts.Length / 2;
        }

        private static Part B(params float[] p) => new Part(Kind.Body, true, p);
        private static Part D(params float[] p) => new Part(Kind.Detail, false, p);
        private static Part R(float u) => new Part(Kind.Rib, false, u, -0.8f, u, 0.8f);

        private static readonly Part[][] Shapes =
        {
            new[]
            {
                B(-1f, -0.55f, -0.9f, -0.78f, -0.58f, -0.78f, -0.58f, 0.78f, -0.9f, 0.78f, -1f, 0.55f), B(-0.58f, -0.52f, -0.3f, -0.52f, -0.3f, 0.52f, -0.58f, 0.52f),
                B(-0.3f, -0.42f, 0.62f, -0.42f, 0.62f, 0.42f, -0.3f, 0.42f), B(0.62f, -0.28f, 1f, -0.28f, 1f, 0.28f, 0.62f, 0.28f),
                D(-0.3f, -0.2f, 0.62f, -0.2f), D(-0.3f, 0f, 0.62f, 0f), D(-0.3f, 0.2f, 0.62f, 0.2f), D(0.05f, -0.42f, 0.05f, 0.42f), D(0.38f, -0.42f, 0.38f, 0.42f),
                D(-0.8f, -0.78f, -0.8f, 0.78f), D(0.8f, -0.28f, 0.8f, 0.28f),
            },

            new[]
            {
                B(-1f, -0.2f, 0.45f, -0.2f, 1f, 0f, 0.45f, 0.2f, -1f, 0.2f), B(-1f, 0.2f, -0.78f, 0.2f, -1f, 0.9f), B(-1f, -0.2f, -0.78f, -0.2f, -1f, -0.9f),
                B(0.12f, 0.2f, 0.32f, 0.2f, 0.16f, 0.58f), B(0.12f, -0.2f, 0.32f, -0.2f, 0.16f, -0.58f), D(0.62f, -0.16f, 0.62f, 0.16f), D(-0.45f, -0.2f, -0.45f, 0.2f),
            },

            new[]
            {
                B(-1f, -0.28f, 0.5f, -0.28f, 1f, -0.1f, 1f, 0.1f, 0.5f, 0.28f, -1f, 0.28f), B(-0.3f, 0.28f, 0.26f, 0.28f, -0.02f, 1f), B(-0.3f, -0.28f, 0.26f, -0.28f, -0.02f, -1f),
                B(-1f, 0.28f, -0.8f, 0.28f, -1f, 0.65f), B(-1f, -0.28f, -0.8f, -0.28f, -1f, -0.65f), D(0.72f, -0.2f, 0.72f, 0.2f), D(-0.55f, -0.28f, -0.55f, 0.28f),
            },

            new[]
            {
                B(-0.7f, -0.42f, 0.3f, -0.46f, 0.78f, -0.28f, 1f, 0f, 0.78f, 0.28f, 0.3f, 0.46f, -0.7f, 0.42f), B(-0.7f, -0.42f, -0.9f, -0.26f, -0.9f, 0.26f, -0.7f, 0.42f),
                B(-1f, -0.95f, -0.8f, -0.95f, -0.8f, 0.95f, -1f, 0.95f), B(0.5f, 0.46f, 0.66f, 0.46f, 0.58f, 0.8f), B(0.5f, -0.46f, 0.66f, -0.46f, 0.58f, -0.8f), D(0.1f, -0.46f, 0.1f, 0.46f),
            },

            new[]
            {
                B(-1f, -0.8f, 0.45f, -0.8f, 1f, -0.28f, 1f, 0.28f, 0.45f, 0.8f, -1f, 0.8f), D(-1f, 0f, 0.45f, 0f), R(-0.62f), R(-0.24f), R(0.14f),
            },

            new[]
            {
                B(-1f, -0.85f, -0.68f, -0.85f, -0.68f, 0.85f, -1f, 0.85f), B(-0.68f, -0.8f, 1f, -0.8f, 1f, -0.3f, -0.68f, -0.3f), B(-0.68f, 0.3f, 1f, 0.3f, 1f, 0.8f, -0.68f, 0.8f),
                D(-0.4f, -0.3f, -0.4f, 0.3f), D(-0.1f, -0.3f, -0.1f, 0.3f), D(0.2f, -0.3f, 0.2f, 0.3f), D(0.5f, -0.3f, 0.5f, 0.3f), D(0.8f, -0.3f, 0.8f, 0.3f),
            },

            new[]
            {
                B(1f, 0f, 0.5f, -0.1f, -0.3f, -0.9f, -0.62f, -0.86f, -0.42f, -0.12f, -1f, -0.12f, -1f, 0.12f, -0.42f, 0.12f, -0.62f, 0.86f, -0.3f, 0.9f, 0.5f, 0.1f),
                D(0.1f, 0f, -0.5f, 0f),
            },
        };

        public static void Draw(ScopeCanvas g, StoreClass cls, float cx, float cy, float len, float half, ScopeTone tone, float alpha = 1f, bool mini = false, bool dashed = false)
        {
            Part[] parts = Shapes[(int)cls];
            float hx = len / 2f;
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i].Kind == Kind.Detail && mini) continue;
                int n = g.LoadXY(parts[i].Pts, parts[i].N, cx, cy, hx, half);
                g.Path(n, tone, alpha, 1f, parts[i].Closed, dashed ? 2f : 0f, dashed ? 2f : 0f);
            }
        }
    }
}
