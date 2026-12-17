using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Presentation;

// Each side has its own mesh in rest coordinates. Bind them before AeroPart splits
// the hierarchy into rigidbodies. Only a direct break opens this particular seam.
internal sealed class Kr37Fracture : MonoBehaviour
{
    [SerializeField] private GameObject stump;
    [SerializeField] private GameObject piece;
    [SerializeField] private AudioClip breakSound;
    private UnitPart part;

    internal static void Bind(Dictionary<string, Transform> nodes, string name, AeroPart owner, AeroPart parent, AudioClip breakSound)
    {
        // Every part gets the tear sound: the game plays a joint's breakSound only for tensor joints, which the KR-37 has none of.
        var binding = owner.gameObject.AddComponent<Kr37Fracture>();
        binding.breakSound = breakSound;
        string prefix = "Break_" + name.Substring("BS_KR37_".Length);
        if (!nodes.TryGetValue(prefix + "_Stump", out Transform fixedFace) ||
            !nodes.TryGetValue(prefix + "_Piece", out Transform movingFace)) return;
        // Use the wing visual pivot so that a folded panel carries its cut face.
        fixedFace.SetParent(parent.transform, true);
        movingFace.SetParent(nodes.TryGetValue(name, out Transform visual) ? visual : owner.transform, true);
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
        // OnDetach also fires when a part further up breaks; only this joint's own break opens the seam.
        if (!part.attachInfo.Broken) return;
        SetOpen(true);
        if (breakSound == null || part.parentUnit == null || part.parentUnit.displayDetail < 1f || SoundManager.i == null) return;
        // Same source settings as AeroPart.Part_OnTensorBreak.
        AudioSource source = gameObject.AddComponent<AudioSource>();
        source.outputAudioMixerGroup = SoundManager.i.EffectsMixer;
        source.bypassListenerEffects = true;
        source.clip = breakSound;
        source.pitch = Random.Range(0.7f, 1.5f);
        source.spatialBlend = 1f;
        source.dopplerLevel = 1f;
        source.spread = 5f;
        source.maxDistance = 500f;
        source.minDistance = 5f;
        source.volume = 0.8f;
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
