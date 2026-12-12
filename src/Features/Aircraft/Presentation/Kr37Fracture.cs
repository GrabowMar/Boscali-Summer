using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Presentation;

// Each side has its own mesh in rest coordinates. Bind them before AeroPart splits
// the hierarchy into rigidbodies. Only a direct break opens this particular seam.
internal sealed class Kr37Fracture : MonoBehaviour
{
    [SerializeField] private GameObject stump;
    [SerializeField] private GameObject piece;
    private UnitPart part;

    internal static void Bind(Dictionary<string, Transform> nodes, string name, AeroPart owner, AeroPart parent)
    {
        string prefix = "Break_" + name.Substring("BS_KR37_".Length);
        if (!nodes.TryGetValue(prefix + "_Stump", out Transform fixedFace) ||
            !nodes.TryGetValue(prefix + "_Piece", out Transform movingFace)) return;
        // Use the wing visual pivot so that a folded panel carries its cut face.
        fixedFace.SetParent(parent.transform, true);
        movingFace.SetParent(nodes.TryGetValue(name, out Transform visual) ? visual : owner.transform, true);
        var binding = owner.gameObject.AddComponent<Kr37Fracture>();
        binding.stump = fixedFace.gameObject;
        binding.piece = movingFace.gameObject;
        binding.SetOpen(false);
    }

    private void Awake()
    {
        part = GetComponent<UnitPart>();
        if (part != null) part.onPartDetached += Open;
    }

    private void Open(UnitPart detached)
    {
        SetOpen(true);
    }

    private void SetOpen(bool visible)
    {
        if (stump != null) stump.SetActive(visible);
        if (piece != null) piece.SetActive(visible);
    }

    private void OnDestroy()
    {
        if (part != null) part.onPartDetached -= Open;
    }
}
