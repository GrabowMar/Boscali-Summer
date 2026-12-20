using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Presentation;

// Paired fracture seam caps (Break_<seam_id>_Stump on parent, Break_<seam_id>_Piece on detached child).
// Bound before AeroPart splits the hierarchy into rigidbodies; only a direct joint break opens the seam.
internal sealed class Cb43Fracture : MonoBehaviour
{
    private static readonly Dictionary<string, string> SeamIds = new Dictionary<string, string>(System.StringComparer.Ordinal)
    {
        { "Fuselage_Fwd", "fwd_mid_hull" },
        { "Fuselage_Aft", "mid_aft_beaver" },
        { "Beaver_Elevon", "beaver_elevon" },
        { "WingGlove_L", "glove_l" },
        { "WingGlove_R", "glove_r" },
        { "Wing_L", "wing_pivot_l" },
        { "Wing_R", "wing_pivot_r" },
        { "Nacelle_L", "nacelle_l" },
        { "Nacelle_R", "nacelle_r" },
        { "VFin_L", "vfin_l" },
        { "VFin_R", "vfin_r" },
        { "SMCS_Canard_L", "smcs_l" },
        { "SMCS_Canard_R", "smcs_r" },
        { "Flap_L", "wing_mid_l" },
        { "Flap_R", "wing_mid_r" },
    };

    [SerializeField] private GameObject stump;
    [SerializeField] private GameObject piece;
    [SerializeField] private AudioClip breakSound;
    private UnitPart part;

    internal static void Bind(Dictionary<string, Transform> nodes, string partName, AeroPart owner, AeroPart parent, AudioClip tearSound)
    {
        if (owner == null || parent == null) return;
        Cb43Fracture binding = owner.gameObject.AddComponent<Cb43Fracture>();
        binding.breakSound = tearSound;

        string seamId = SeamIds.TryGetValue(partName, out string mapped) ? mapped : partName;
        string prefix = "Break_" + seamId;
        if (nodes == null ||
            !nodes.TryGetValue(prefix + "_Stump", out Transform fixedFace) || fixedFace == null ||
            !nodes.TryGetValue(prefix + "_Piece", out Transform movingFace) || movingFace == null)
            return;

        fixedFace.SetParent(parent.transform, true);
        Transform visual = nodes.TryGetValue(partName, out Transform v) && v != null ? v : owner.transform;
        movingFace.SetParent(visual, true);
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
        if (breakSound == null || part.parentUnit == null || part.parentUnit.displayDetail < 1f || SoundManager.i == null) return;

        AudioSource source = gameObject.AddComponent<AudioSource>();
        source.outputAudioMixerGroup = SoundManager.i.EffectsMixer;
        source.bypassListenerEffects = true;
        source.clip = breakSound;
        source.pitch = Random.Range(0.7f, 1.35f);
        source.spatialBlend = 1f;
        source.dopplerLevel = 1f;
        source.spread = 5f;
        source.maxDistance = 600f;
        source.minDistance = 8f;
        source.volume = 0.85f;
        source.Play();
        Destroy(source, 3f);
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
