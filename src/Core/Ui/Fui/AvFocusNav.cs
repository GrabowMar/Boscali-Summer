using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public sealed class AvFocusScope
{
    public RectTransform Root;
    public bool Modal;
    public string Context;
    public Action OnPrevPage;
    public Action OnNextPage;
    public Action OnPrevSubTab;
    public Action OnNextSubTab;
    public Action OnPrimaryAction;
    public Action OnCancel;
    public Action<float, float, float> OnOrbit;

    internal AvHit LastFocused;
    internal readonly List<AvHit> CachedHits = new List<AvHit>(64);
    internal readonly List<AvNavRect> CachedRects = new List<AvNavRect>(64);
    internal AvNavRect LastRect;
}

public static class AvFocusNav
{
    private const float FocusTipDelay = 0.45f;
    private const float ScrollRatePx = 560f;
    private const float ReticleGlideSpeed = 24f;

    private static readonly List<AvFocusScope> scopes = new List<AvFocusScope>(8);
    private static readonly Vector3[] cornerBuf = new Vector3[4];
    private static AvNavRect[] rectScratch = Array.Empty<AvNavRect>();

    private static AvHit focused;
    private static AvFocusScope activeScope;
    private static int lastTickFrame = -1;
    private static float focusTipAt;
    private static bool focusTipShown;
    private static AvFocusReticle reticle;
    private static AvPromptBar promptBar;

    public static Func<float, AvNavFrame> InputSampler { get; set; }
    public static AvInputDevice ActiveDevice { get; private set; } = AvInputDevice.KeyboardMouse;
    public static bool FocusVisible { get; private set; }
    public static event Action<AvInputDevice> DeviceChanged;

    public static void PushScope(AvFocusScope scope)
    {
        if (scope == null) return;
        scopes.Remove(scope);
        scopes.Add(scope);
        if (FocusVisible && scope.Modal)
        {
            SetFocused(null);
            EnsureFocus(scope);
        }
    }

    public static void PopScope(AvFocusScope scope)
    {
        if (scope == null) return;
        bool wasActive = ReferenceEquals(activeScope, scope);
        scopes.Remove(scope);
        if (focused != null && scope.Root != null && focused.transform.IsChildOf(scope.Root))
            SetFocused(null);
        if (wasActive) activeScope = null;
        if (scopes.Count > 0 && FocusVisible)
        {
            AvFocusScope prev = TopScope();
            if (prev != null)
            {
                activeScope = prev;
                if (prev.LastFocused != null && prev.LastFocused.isActiveAndEnabled && prev.LastFocused.Interactable)
                    SetFocused(prev.LastFocused);
            }
        }
        else if (scopes.Count == 0)
        {
            reticle?.Hide();
            promptBar?.Hide();
        }
    }

    public static void Reset()
    {
        SetFocused(null);
        activeScope = null;
        scopes.Clear();
        lastTickFrame = -1;
        FocusVisible = false;
        reticle?.Destroy();
        reticle = null;
        promptBar?.Destroy();
        promptBar = null;
    }

    public static void Tick(AvFocusScope callerScope = null)
    {
        int frame = Time.frameCount;
        if (frame == lastTickFrame) return;

        AvFocusScope top = TopScope() ?? callerScope;
        if (top == null || top.Root == null || !top.Root.gameObject.activeInHierarchy)
        {
            reticle?.Hide();
            promptBar?.Hide();
            return;
        }

        lastTickFrame = frame;
        if (!ReferenceEquals(activeScope, top))
        {
            activeScope = top;
            if (FocusVisible && top.LastFocused != null && top.LastFocused.isActiveAndEnabled && top.LastFocused.Interactable)
                SetFocused(top.LastFocused);
        }

        if (InputSampler == null) return;
        float now = Time.unscaledTime;
        float dt = Time.unscaledDeltaTime;
        AvNavFrame input = InputSampler(now);

        if (input.Device != ActiveDevice)
        {
            ActiveDevice = input.Device;
            DeviceChanged?.Invoke(ActiveDevice);
        }

        if (input.PointerMoved)
        {
            if (FocusVisible)
            {
                FocusVisible = false;
                reticle?.Hide();
                focusTipShown = false;
            }
        }

        // The page was turned or rebuilt under the focus: take the control nearest to where it was.
        if (FocusVisible && !ReferenceEquals(focused, null) && !Usable(focused)) EnsureFocus(top);

        bool nonPointerInput = input.HasInput && !input.PointerMoved;
        if (nonPointerInput && input.Action == AvNavAction.None && input.Device != AvInputDevice.KeyboardMouse && !FocusVisible)
        {
            FocusVisible = true;
            EnsureFocus(top);
        }

        if (input.Action != AvNavAction.None)
        {
            if (!FocusVisible)
            {
                FocusVisible = true;
                EnsureFocus(top);
                if (input.Action is AvNavAction.Up or AvNavAction.Down or AvNavAction.Left or AvNavAction.Right
                    or AvNavAction.Submit or AvNavAction.SecondaryAction)
                {
                    // The first press only shows where the focus is: no step past it, no click on something unseen.
                    UpdateOverlays(top, now, dt);
                    return;
                }
            }
            DispatchAction(top, input.Action, now);
        }

        // Where the stick turns the aircraft on show, it does not scroll the list as well.
        if (top.OnOrbit == null && Mathf.Abs(input.ScrollY) > 0.01f)
            NudgeScroll(top, input.ScrollY * ScrollRatePx * dt);

        if (top.OnOrbit != null && (Mathf.Abs(input.OrbitX) > 0.01f || Mathf.Abs(input.OrbitY) > 0.01f))
            top.OnOrbit(input.OrbitX, input.OrbitY, dt);

        UpdateOverlays(top, now, dt);
    }

    private static void DispatchAction(AvFocusScope scope, AvNavAction action, float now)
    {
        switch (action)
        {
            case AvNavAction.Up:
                MoveFocus(scope, 0, 1, now);
                break;
            case AvNavAction.Down:
                MoveFocus(scope, 0, -1, now);
                break;
            case AvNavAction.Left:
                if (focused != null && focused.Adjust != null && focused.Interactable)
                {
                    focused.Adjust(-1f);
                    AvUiSound.Play(AvUiCue.Hover);
                }
                else MoveFocus(scope, -1, 0, now);
                break;
            case AvNavAction.Right:
                if (focused != null && focused.Adjust != null && focused.Interactable)
                {
                    focused.Adjust(1f);
                    AvUiSound.Play(AvUiCue.Hover);
                }
                else MoveFocus(scope, 1, 0, now);
                break;
            case AvNavAction.Submit:
                if (focused != null && focused.isActiveAndEnabled) focused.InvokeClick();
                else EnsureFocus(scope);
                break;
            case AvNavAction.SecondaryAction:
                if (focused != null && focused.isActiveAndEnabled) focused.InvokeSecondary();
                break;
            case AvNavAction.Cancel:
                scope.OnCancel?.Invoke();
                break;
            case AvNavAction.PrevPage:
                scope.OnPrevPage?.Invoke();
                break;
            case AvNavAction.NextPage:
                scope.OnNextPage?.Invoke();
                break;
            case AvNavAction.PrevSubTab:
                scope.OnPrevSubTab?.Invoke();
                break;
            case AvNavAction.NextSubTab:
                scope.OnNextSubTab?.Invoke();
                break;
            case AvNavAction.PrimaryAction:
                scope.OnPrimaryAction?.Invoke();
                break;
            case AvNavAction.PageUp:
                NudgeScroll(scope, -320f);
                break;
            case AvNavAction.PageDown:
                NudgeScroll(scope, 320f);
                break;
        }
    }

    private static void MoveFocus(AvFocusScope scope, int dirX, int dirY, float now)
    {
        RefreshHits(scope);
        List<AvHit> hits = scope.CachedHits;
        if (hits.Count == 0) { SetFocused(null); return; }

        int currentIdx = focused != null ? hits.IndexOf(focused) : -1;
        if (currentIdx < 0)
        {
            EnsureFocus(scope);
            AvUiSound.Play(AvUiCue.Navigate);
            return;
        }

        List<AvNavRect> rects = scope.CachedRects;
        rects.Clear();
        RectTransform root = scope.Root;
        for (int i = 0; i < hits.Count; i++)
            rects.Add(MeasureInRoot(hits[i].transform as RectTransform, root));

        AvNavRect currentRect = rects[currentIdx];
        int nextIdx = AvNavMath.PickBestNeighbor(in currentRect, FillRectScratch(rects), currentIdx, dirX, dirY);
        if (nextIdx < 0 || nextIdx == currentIdx) return;

        AvHit next = hits[nextIdx];
        SetFocused(next);
        scope.LastFocused = next;
        scope.LastRect = rects[nextIdx];
        focusTipAt = now + FocusTipDelay;
        focusTipShown = false;
        AvSmoothScroll scroll = next.GetComponentInParent<AvSmoothScroll>();
        if (scroll != null) scroll.ScrollToRect(next.transform as RectTransform);
        AvUiSound.Play(AvUiCue.Navigate);
    }

    private static ReadOnlySpan<AvNavRect> FillRectScratch(List<AvNavRect> list)
    {
        int count = list.Count;
        if (rectScratch.Length < count) rectScratch = new AvNavRect[count];
        for (int i = 0; i < count; i++) rectScratch[i] = list[i];
        return new ReadOnlySpan<AvNavRect>(rectScratch, 0, count);
    }

    private static void EnsureFocus(AvFocusScope scope)
    {
        RefreshHits(scope);
        List<AvHit> hits = scope.CachedHits;
        if (hits.Count == 0) { SetFocused(null); return; }
        if (focused != null && hits.Contains(focused)) return;
        AvHit pick = scope.LastFocused != null && hits.Contains(scope.LastFocused) ? scope.LastFocused
            : scope.LastRect.W > 0f ? NearestTo(scope)
            : MainTask(hits, scope.Root);
        SetFocused(pick);
        scope.LastFocused = pick;
        scope.LastRect = MeasureInRoot(pick.transform as RectTransform, scope.Root);
        focusTipAt = Time.unscaledTime + FocusTipDelay;
        focusTipShown = false;
    }

    // A page opens on its main action, the one filled button, else on the first control under its header.
    private static AvHit MainTask(List<AvHit> hits, Transform root)
    {
        foreach (AvHit hit in hits)
            if (hit.GetComponentInParent<AvControl>() is { IsPrimary: true }) return hit;
        Transform body = root != null ? root.Find("Body") : null;
        if (body != null)
            foreach (AvHit hit in hits)
                if (hit.transform.IsChildOf(body)) return hit;
        return hits[0];
    }

    private static AvHit NearestTo(AvFocusScope scope)
    {
        AvHit best = null;
        float bestSq = float.MaxValue;
        foreach (AvHit hit in scope.CachedHits)
        {
            AvNavRect r = MeasureInRoot(hit.transform as RectTransform, scope.Root);
            float dx = r.CenterX - scope.LastRect.CenterX, dy = r.CenterY - scope.LastRect.CenterY;
            float sq = dx * dx + dy * dy;
            if (sq >= bestSq) continue;
            bestSq = sq;
            best = hit;
        }
        return best;
    }

    // Pages that are turned away keep their objects active and only switch their canvas off.
    private static bool Usable(AvHit hit)
    {
        if (hit == null || !hit.isActiveAndEnabled || !hit.Focusable || !hit.Interactable) return false;
        for (Transform node = hit.transform; node != null; node = node.parent)
            if (node.TryGetComponent(out Canvas canvas) && !canvas.enabled) return false;
        return true;
    }

    private static void SetFocused(AvHit next)
    {
        if (ReferenceEquals(focused, next)) return;
        if (focused != null) focused.SetFocused(false);
        focused = next;
        if (focused != null) focused.SetFocused(true);
        focusTipShown = false;
    }

    private static void RefreshHits(AvFocusScope scope)
    {
        scope.CachedHits.Clear();
        scope.Root.GetComponentsInChildren(false, scope.CachedHits);
        for (int i = scope.CachedHits.Count - 1; i >= 0; i--)
        {
            AvHit h = scope.CachedHits[i];
            if (!Usable(h))
            {
                scope.CachedHits.RemoveAt(i);
                continue;
            }
            var rt = h.transform as RectTransform;
            if (rt == null || rt.rect.width < 4f || rt.rect.height < 4f)
                scope.CachedHits.RemoveAt(i);
        }
    }

    private static void NudgeScroll(AvFocusScope scope, float deltaPx)
    {
        AvSmoothScroll scroll = focused != null && focused.isActiveAndEnabled
            ? focused.GetComponentInParent<AvSmoothScroll>()
            : scope.Root.GetComponentInChildren<AvSmoothScroll>(false);
        if (scroll != null) scroll.Nudge(deltaPx);
    }

    private static AvFocusScope TopScope()
    {
        for (int i = scopes.Count - 1; i >= 0; i--)
        {
            AvFocusScope s = scopes[i];
            if (s.Root != null && s.Root.gameObject.activeInHierarchy) return s;
        }
        return null;
    }

    private static AvNavRect MeasureInRoot(RectTransform rt, RectTransform root)
    {
        if (rt == null || root == null) return default;
        rt.GetWorldCorners(cornerBuf);
        float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
        float minY = float.PositiveInfinity, maxY = float.NegativeInfinity;
        for (int i = 0; i < 4; i++)
        {
            Vector3 p = root.InverseTransformPoint(cornerBuf[i]);
            if (p.x < minX) minX = p.x;
            if (p.x > maxX) maxX = p.x;
            if (p.y < minY) minY = p.y;
            if (p.y > maxY) maxY = p.y;
        }
        return new AvNavRect(minX, minY, maxX - minX, maxY - minY);
    }

    private static void UpdateOverlays(AvFocusScope scope, float now, float dt)
    {
        if (!FocusVisible && ActiveDevice == AvInputDevice.KeyboardMouse)
        {
            reticle?.Hide();
            promptBar?.Hide();
            return;
        }
        Canvas canvas = scope.Root.GetComponentInParent<Canvas>();
        RectTransform canvasRoot = canvas != null ? canvas.rootCanvas.transform as RectTransform : null;
        if (canvasRoot == null) return;

        if (FocusVisible && focused != null && focused.isActiveAndEnabled)
        {
            if (reticle == null || reticle.CanvasRoot != canvasRoot)
            {
                reticle?.Destroy();
                reticle = new AvFocusReticle(canvasRoot);
            }
            reticle.Track(focused.transform as RectTransform, now, dt);

            if (!focusTipShown && now >= focusTipAt)
            {
                focusTipShown = true;
                AvTip tip = focused.GetComponentInParent<AvTip>();
                if (tip != null && !string.IsNullOrWhiteSpace(tip.Message))
                    AvTip.ShowForFocus(tip);
            }
        }
        else
        {
            reticle?.Hide();
        }

        if (ActiveDevice != AvInputDevice.KeyboardMouse)
        {
            if (promptBar == null || promptBar.CanvasRoot != canvasRoot)
            {
                promptBar?.Destroy();
                promptBar = new AvPromptBar(canvasRoot);
            }
            promptBar.Show(ActiveDevice, scope.Context);
        }
        else
        {
            promptBar?.Hide();
        }
    }

    private sealed class AvFocusReticle
    {
        public readonly RectTransform CanvasRoot;
        private readonly GameObject host;
        private readonly RectTransform box;
        private readonly AvFrame frame;
        private Rect curRect;
        private bool placed;

        public AvFocusReticle(RectTransform canvasRoot)
        {
            CanvasRoot = canvasRoot;
            host = new GameObject("AvFocusReticle", typeof(RectTransform));
            var rt = (RectTransform)host.transform;
            rt.SetParent(canvasRoot, false);
            AvLay.Fill(rt);
            Canvas layer = AvLay.Nest(rt, false, tmpChannels: false);
            layer.overrideSorting = true;
            layer.sortingOrder = Mathf.Min(32766, layer.rootCanvas.sortingOrder + 2);

            box = AvLay.Child(rt, "Box");
            frame = AvFrame.Add(box, "Brackets", default);
            frame.Fill = false;
            frame.Stroke = 3f;
            frame.Shade = 0f;
            frame.raycastTarget = false;
            AvLay.Fill(frame.rectTransform);
            host.SetActive(false);
        }

        public void Track(RectTransform target, float now, float dt)
        {
            if (target == null) { Hide(); return; }
            target.GetWorldCorners(cornerBuf);
            float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
            float minY = float.PositiveInfinity, maxY = float.NegativeInfinity;
            for (int i = 0; i < 4; i++)
            {
                Vector3 p = CanvasRoot.InverseTransformPoint(cornerBuf[i]);
                if (p.x < minX) minX = p.x;
                if (p.x > maxX) maxX = p.x;
                if (p.y < minY) minY = p.y;
                if (p.y > maxY) maxY = p.y;
            }
            var dst = new Rect(minX - 2f, minY - 2f, (maxX - minX) + 4f, (maxY - minY) + 4f);
            if (!placed || AvMotion.ReducedMotion)
            {
                curRect = dst;
                placed = true;
            }
            else
            {
                float k = 1f - Mathf.Exp(-ReticleGlideSpeed * Mathf.Max(0.001f, dt));
                curRect = new Rect(
                    Mathf.Lerp(curRect.x, dst.x, k),
                    Mathf.Lerp(curRect.y, dst.y, k),
                    Mathf.Lerp(curRect.width, dst.width, k),
                    Mathf.Lerp(curRect.height, dst.height, k));
            }
            if (!host.activeSelf) host.SetActive(true);
            Rect rootBounds = CanvasRoot.rect;
            AvLay.Place(box, curRect.x - rootBounds.xMin, rootBounds.yMax - (curRect.y + curRect.height), curRect.width, curRect.height);

            frame.Paint(Color.clear, AvInk.Ink);
        }

        public void Hide()
        {
            if (host != null && host.activeSelf) host.SetActive(false);
            placed = false;
        }

        public void Destroy()
        {
            if (host != null) UnityEngine.Object.Destroy(host);
        }
    }

    private sealed class AvPromptBar
    {
        public readonly RectTransform CanvasRoot;
        private readonly GameObject host;
        private readonly AvFrame back;
        private readonly TMP_Text icon;
        private readonly TMP_Text text;
        private AvInputDevice lastDevice;
        private string lastContext;
        private int lastStyleGen = -1;

        public AvPromptBar(RectTransform canvasRoot)
        {
            CanvasRoot = canvasRoot;
            host = new GameObject("AvPromptBar", typeof(RectTransform));
            var rt = (RectTransform)host.transform;
            rt.SetParent(canvasRoot, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = new Vector2(0f, 10f);
            Canvas layer = AvLay.Nest(rt, false);
            layer.overrideSorting = true;
            layer.sortingOrder = Mathf.Min(32766, layer.rootCanvas.sortingOrder + 2);

            back = AvFrame.Add(rt, "Back", default);
            back.Radius = 2f;
            back.Stroke = 1f;
            back.Shade = 0.05f;
            back.raycastTarget = false;
            AvLay.Fill(back.rectTransform);

            icon = AvIcons.Make(rt, AvIcon.Gamepad, 14f, Color.white);
            icon.raycastTarget = false;
            text = AvText.Make(rt, "Text", AvTextRole.Micro, "", TextAlignmentOptions.MidlineLeft);
            text.raycastTarget = false;
            AvText.Fit(text, false);
            host.SetActive(false);
        }

        public void Show(AvInputDevice device, string context)
        {
            if (!host.activeSelf) host.SetActive(true);
            int gen = AvStyleHost.FuiGeneration;
            if (device == lastDevice && context == lastContext && gen == lastStyleGen) return;
            lastDevice = device;
            lastContext = context;
            lastStyleGen = gen;

            AvIcons.Set(icon, device == AvInputDevice.Hotas ? AvIcon.Joystick : AvIcon.Gamepad, 14f);
            string nav = AvStyleHost.NavPrompt("move", "NAV");
            string sel = AvStyleHost.NavPrompt("select", "SELECT");
            string backLbl = AvStyleHost.NavPrompt("back", "BACK");
            string page = AvStyleHost.NavPrompt("page", "PAGE");
            string extra = context == "hangar"
                ? "  ·  [LT/RT] " + AvStyleHost.NavPrompt("station", "STATION") +
                  "  ·  [Y] " + AvStyleHost.NavPrompt("fly", "FLY")
                : context == "mfd"
                    ? "  ·  [LT/RT] " + AvStyleHost.NavPrompt("tab", "TAB") +
                      "  ·  [Y] " + AvStyleHost.NavPrompt("fold", "FOLD")
                    : "";
            string moveKey = device == AvInputDevice.Hotas ? "[HAT]" : "[D-PAD]";
            string selKey = device == AvInputDevice.Hotas ? "[TRIG]" : "[A]";
            string cancelKey = device == AvInputDevice.Hotas ? "[PINKY]" : "[B]";
            string line = AvStyleHost.DeviceLabel(device) + "  ·  " +
                moveKey + " " + nav + "  ·  " +
                selKey + " " + sel + "  ·  " +
                cancelKey + " " + backLbl + "  ·  " +
                "[LB/RB] " + page + extra;
            AvText.Set(text, line);

            float tw = AvText.Width(text) + 4f;
            float w = tw + 40f;
            var rt = (RectTransform)host.transform;
            rt.sizeDelta = new Vector2(w, 26f);
            AvLay.Place(icon.rectTransform, 10f, 6f, 14f, 14f);
            AvLay.Place(text.rectTransform, 30f, 0f, tw, 26f);

            back.Paint(AvInk.Ground.WithAlpha(0.92f), AvInk.Hairline.WithAlpha(0.75f));
            back.SetLeftBar(2f, AvInk.Select);
            back.SetBracket(5f, AvInk.Select.WithAlpha(0.65f));
            icon.color = AvInk.Select;
            text.color = AvInk.Ink;
        }

        public void Hide()
        {
            if (host != null && host.activeSelf) host.SetActive(false);
        }

        public void Destroy()
        {
            if (host != null) UnityEngine.Object.Destroy(host);
        }
    }
}
