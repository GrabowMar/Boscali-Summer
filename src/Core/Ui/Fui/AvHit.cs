using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Turns mouse events on a drawn surface into hover, press and click callbacks, plays the interface sounds and swallows the
/// second click when the game sends one twice.
/// </summary>
public sealed class AvHit : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler, IPointerClickHandler
{
    public Action<PointerEventData> Click;
    public Action<bool> Hover;
    public Action<bool> Press;
    private bool interactable = true;

    public bool Interactable
    {
        get => interactable;
        set
        {
            if (interactable == value) return;
            interactable = value;
            if (!value) ClearPointer();
        }
    }

    public AvUiCue Cue = AvUiCue.Press;
    public bool Refuses;
    internal static int HierarchyRevision { get; private set; }
    private bool hovered, pressed;
    private int downFrame = -10, synthFrame = -10;

    public static AvHit On(Graphic g)
    {
        g.raycastTarget = true;
        AvHit hit = g.GetComponent<AvHit>();
        return hit != null ? hit : g.gameObject.AddComponent<AvHit>();
    }

    public void OnPointerEnter(PointerEventData e) { if (Interactable && !hovered) { hovered = true; Hover?.Invoke(true); AvUiSound.Play(AvUiCue.Hover); } }
    public void OnPointerExit(PointerEventData e) => ClearPointer();

    public void OnPointerDown(PointerEventData e)
    {
        AvTip.Dismiss();
        downFrame = Time.frameCount;
        if (Interactable && e.button == PointerEventData.InputButton.Left && !pressed) { pressed = true; Press?.Invoke(true); }
    }

    public void OnPointerUp(PointerEventData e)
    {
        if (e.button == PointerEventData.InputButton.Left && pressed) { pressed = false; Press?.Invoke(false); }
    }

    private void OnEnable() => HierarchyRevision++;

    private void OnDisable()
    {
        HierarchyRevision++;
        ClearPointer();
    }

    private void OnTransformParentChanged() => HierarchyRevision++;

    private void ClearPointer()
    {
        if (hovered) { hovered = false; Hover?.Invoke(false); }
        if (pressed) { pressed = false; Press?.Invoke(false); }
    }

    public void OnPointerClick(PointerEventData e)
    {
        if (!e.eligibleForClick) synthFrame = Time.frameCount;
        else if (Mathf.Abs(synthFrame - downFrame) <= 1) return;
        if (!Interactable) { if (Refuses) AvUiSound.Play(AvUiCue.Caution); return; }
        Click?.Invoke(e);
        AvUiSound.Play(Cue);
        AvInput.Deselect(gameObject);
    }
}
