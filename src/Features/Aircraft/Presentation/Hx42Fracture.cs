using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Presentation;

// Each side of a structural seam carries its own 3D fracture insert (HX42Breaks.fbx) in rest coordinates.
// Bound before AeroPart splits the hierarchy into rigidbodies; only a direct joint break opens the seam & plays tear audio.
internal sealed class Hx42Fracture : MonoBehaviour
{
    [SerializeField] private GameObject stump;
    [SerializeField] private GameObject piece;
    [SerializeField] private AudioClip breakSound;
    private UnitPart part;

    internal static void Bind(Dictionary<string, Transform> nodes, string specName, AeroPart owner, AeroPart parent, AudioClip breakSound)
    {
        if (owner == null) return;
        var binding = owner.gameObject.AddComponent<Hx42Fracture>();
        binding.breakSound = breakSound;
        if (nodes == null || parent == null || string.IsNullOrEmpty(specName) || !specName.StartsWith("BS_HX42_", System.StringComparison.Ordinal))
            return;

        string prefix = "Break_" + specName.Substring("BS_HX42_".Length);
        if (!nodes.TryGetValue(prefix + "_Stump", out Transform fixedFace) || fixedFace == null ||
            !nodes.TryGetValue(prefix + "_Piece", out Transform movingFace) || movingFace == null)
            return;

        fixedFace.SetParent(parent.transform, true);
        movingFace.SetParent(nodes.TryGetValue(specName, out Transform visual) && visual != null ? visual : owner.transform, true);
        binding.stump = fixedFace.gameObject;
        binding.piece = movingFace.gameObject;
        binding.SetOpen(false);
    }

    private void Awake()
    {
        part = GetComponent<UnitPart>();
        if (part != null) part.OnDetach += Open;
    }

    private void Open(UnitPart detached)
    {
        if (part == null || !part.attachInfo.Broken) return;
        SetOpen(true);
        AirframeEffects.PlayBreakSound(part, breakSound);
    }

    private void SetOpen(bool visible)
    {
        if (stump != null) stump.SetActive(visible);
        if (piece != null) piece.SetActive(visible);
    }

    private void OnDestroy()
    {
        if (part != null) part.OnDetach -= Open;
    }
}
