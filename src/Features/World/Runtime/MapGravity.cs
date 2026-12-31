using BoscaliSummer.Core.Game;
using UnityEngine;

namespace BoscaliSummer.Features.World.Runtime;

/// <summary>A map's own pull (map.json <c>gravity</c>, in g), from when the map in play wakes until it goes. Host and clients read
/// the same file, so they agree without a message.</summary>
internal sealed class MapGravity : MonoBehaviour
{
    public float G = 1f;                // public: the map stands as a template first, and only its copy wakes
    private static MapGravity last;     // a new map may wake before the old one is destroyed

    public static void Attach(GameObject root, float g)
    {
        if (g != 1f) root.AddComponent<MapGravity>().G = g;
    }

    private void Awake()
    {
        last = this;
        WorldGravity.SetMap(G);
    }

    private void OnDestroy()
    {
        if (ReferenceEquals(last, this)) WorldGravity.SetMap(1f);
    }
}
