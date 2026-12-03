using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.FireAndDestruction.Networking;

namespace BoscaliSummer.Features.FireAndDestruction.Runtime
{
    internal sealed class RuinLedger : MonoBehaviour, ISceneService
    {
        private struct Ruin
        {
            public GlobalPosition Position;
            public Vector2 HalfExtents;
            public float Born;
        }

        private const int MaximumRuins = 256;
        private const float MaxRuinAgeSeconds = 1200f;

        public static RuinLedger Instance { get; private set; }

        private readonly List<Ruin> ruins = new List<Ruin>(128);

        private void Awake() => Instance = this;

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void ResetForScene() => ruins.Clear();

        private void PruneExpired(float now)
        {
            for (int i = ruins.Count - 1; i >= 0; i--)
                if (now - ruins[i].Born > MaxRuinAgeSeconds)
                    ruins.RemoveAt(i);
        }

        internal void Record(GlobalPosition position, Vector2 halfExtents, bool showLocally)
        {
            if (!GameAccess.IsServer()) return;
            float now = Time.timeSinceLevelLoad;
            PruneExpired(now);
            for (int i = 0; i < ruins.Count; i++)
                if ((ruins[i].Position - position).sqrMagnitude < 64f) return;
            if (ruins.Count >= MaximumRuins) ruins.RemoveAt(0);
            halfExtents.x = Mathf.Clamp(halfExtents.x, 3f, 32f);
            halfExtents.y = Mathf.Clamp(halfExtents.y, 3f, 32f);
            ruins.Add(new Ruin { Position = position, HalfExtents = halfExtents, Born = now });
            ModNet.BroadcastRuin(position, halfExtents);
            if (showLocally && ModuleServices.TryGet(out IFireVisuals visuals))
                visuals.ShowRuin(position, halfExtents, 0f);
        }

        internal void SendSnapshot(Mirage.INetworkPlayer player)
        {
            if (!GameAccess.IsServer() || player == null) return;
            float now = Time.timeSinceLevelLoad;
            PruneExpired(now);
            for (int i = 0; i < ruins.Count; i++)
                ModNet.SendRuin(player, ruins[i].Position, ruins[i].HalfExtents, Mathf.Max(0f, now - ruins[i].Born));
        }
    }
}
