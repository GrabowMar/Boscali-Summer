using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>
/// A joint that tears. Plays the tear sound, which the game does for tensor joints only, and where the model has them shows the two torn
/// faces: Break_seam_Stump stays on the parent part, Break_seam_Piece leaves with the part.
/// </summary>
internal sealed class AirframeFracture : MonoBehaviour
{
    [SerializeField] private GameObject stump, piece;
    [SerializeField] private AudioClip tear;
    private UnitPart part;

    /// <summary>Template time, once the part has its joint. The torn faces are in rest coordinates.</summary>
    /// <param name="moving">What the part's torn face moves with: its visible art, so a folded panel carries its own cut.</param>
    internal static void Bind(AeroPart part, Dictionary<string, Transform> nodes = null, string seam = null, Transform moving = null)
    {
        if (part.Joints == null || part.Joints.Length == 0) return;
        var joint = part.gameObject.AddComponent<AirframeFracture>();
        joint.tear = part.Joints[0].breakSound;
        if (seam == null || !nodes.TryGetValue("Break_" + seam + "_Stump", out Transform fixedFace)
            || !nodes.TryGetValue("Break_" + seam + "_Piece", out Transform movingFace)) return;
        fixedFace.SetParent(part.Joints[0].connectedPart.transform, true);
        movingFace.SetParent(moving != null ? moving : part.transform, true);
        joint.stump = fixedFace.gameObject;
        joint.piece = movingFace.gameObject;
        joint.Show(false);
    }

    private void Awake()
    {
        part = GetComponent<UnitPart>();
        part.OnDetach += Open;
    }

    // OnDetach also fires when a part further up breaks; only this joint's own break tears.
    private void Open(UnitPart _)
    {
        if (!part.attachInfo.Broken) return;
        Show(true);
        AirframeEffects.PlayBreakSound(part, tear);
    }

    private void Show(bool visible)
    {
        if (stump != null) stump.SetActive(visible);
        if (piece != null) piece.SetActive(visible);
    }
}
