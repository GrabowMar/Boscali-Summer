using System.Collections.Generic;
using Mirage;
using UnityEngine;

namespace BoscaliSummer.Core.Effects.Fire;

/// <summary>
/// The host's list of recently destroyed buildings (place, footprint, age), announced to clients when one falls and sent to
/// late joiners so they see the same smoking ruins.
/// </summary>
internal sealed class RuinLedger : ISceneService, System.IDisposable
{
    private struct Ruin
    {
        public GlobalPosition Position;
        public Vector2 HalfExtents;
        public float Born;
    }

    private const int MaximumRuins = 256;
    private const float MaxRuinAgeSeconds = 1200f;

    public static RuinLedger Active { get; private set; }

    private readonly List<Ruin> ruins = new List<Ruin>(128);

    public RuinLedger() => Active = this;

    public void Dispose()
    {
        ruins.Clear();
        if (ReferenceEquals(Active, this)) Active = null;
    }

    public void ResetForScene() => ruins.Clear();

    private void PruneExpired(float now)
    {
        for (int i = ruins.Count - 1; i >= 0; i--)
            if (now - ruins[i].Born > MaxRuinAgeSeconds)
                ruins.RemoveAt(i);
    }

    internal void Record(GlobalPosition position, Vector2 halfExtents, bool showLocally = true)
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
        FireNet.BroadcastRuin(position, halfExtents);
        if (showLocally && FireVisualsManager.Active != null)
            FireVisualsManager.Active.ShowRuin(position, halfExtents, 0f);
    }

    internal void SendSnapshot(INetworkPlayer player)
    {
        if (!GameAccess.IsServer() || player == null) return;
        float now = Time.timeSinceLevelLoad;
        PruneExpired(now);
        for (int i = 0; i < ruins.Count; i++)
            FireNet.SendRuin(player, ruins[i].Position, ruins[i].HalfExtents, Mathf.Max(0f, now - ruins[i].Born));
    }
}
