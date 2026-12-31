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
    public Action<bool> FocusChanged;
    public Action<float> Adjust;
    public Action Secondary;
    public bool Focusable = true;
    private bool interactable = true;
    private bool focused;
    private static EventSystem cachedClickSystem;
    private static PointerEventData cachedLeftClick;
    private static PointerEventData cachedRightClick;

    internal bool Focused => focused;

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

    internal void SetFocused(bool on)
    {
        if (focused == on) return;
        focused = on;
        FocusChanged?.Invoke(on);
    }

    internal void InvokeClick()
    {
        AvTip.Dismiss();
        if (!Interactable) { if (Refuses) AvUiSound.Play(AvUiCue.Caution); return; }
        PointerEventData data = SharedEvent(ref cachedLeftClick, PointerEventData.InputButton.Left);
        if (!pressed) { pressed = true; Press?.Invoke(true); }
        Click?.Invoke(data);
        // A pad or key press has no length of its own: hold the pressed look long enough to be seen.
        if (isActiveAndEnabled) StartCoroutine(Release());
        else ClearPointer();
        AvUiSound.Play(Cue);
        AvInput.Deselect(gameObject);
    }

    private System.Collections.IEnumerator Release()
    {
        yield return new WaitForSecondsRealtime(.1f);
        if (pressed) { pressed = false; Press?.Invoke(false); }
    }

    internal void InvokeSecondary()
    {
        AvTip.Dismiss();
        if (!Interactable) { if (Refuses) AvUiSound.Play(AvUiCue.Caution); return; }
        if (Secondary != null)
        {
            Secondary();
            AvUiSound.Play(Cue);
            return;
        }
        PointerEventData data = SharedEvent(ref cachedRightClick, PointerEventData.InputButton.Right);
        Click?.Invoke(data);
        AvUiSound.Play(Cue);
    }

    private static PointerEventData SharedEvent(ref PointerEventData slot, PointerEventData.InputButton button)
    {
        EventSystem current = EventSystem.current;
        if (slot == null || cachedClickSystem != current)
        {
            cachedClickSystem = current;
            slot = new PointerEventData(current);
        }
        slot.button = button;
        slot.eligibleForClick = true;
        return slot;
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
        if (focused) { focused = false; FocusChanged?.Invoke(false); }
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
