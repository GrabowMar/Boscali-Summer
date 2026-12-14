using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public sealed class AvCell : AvPart
{
    private const float PadX = 10f, PadY = 7f, Led = 6f, StateW = 34f, StateGap = 8f, TileIconSize = 26f;
    private AvFrame frame, led;
    private Image spriteImg;
    private TMP_Text title, sub, stateWord, glyph;
    private Func<bool> get;
    private Action<bool> set;
    private string onWord, offWord;
    private bool on, hover, pressed, interactable = true, tileMode;
    private AvHit hit;
    private CellMotion motion;
    private AvSlot lastSlot;
    private bool placed;
    private int styledLook = -1, styledGen = -1;

    public Action OnRightClick;
    public Action<bool> Hovered;


    public static AvCell Toggle(RectTransform parent, string titleText, string subText, Func<bool> get, Action<bool> set,
        string onWord = "ON", string offWord = "OFF", AvIcon icon = AvIcon.None, Sprite spriteIcon = null, bool tile = false)
    {
        var c = new AvCell { get = get, set = set, onWord = onWord, offWord = offWord, tileMode = tile };
        c.Rect = AvLay.Child(parent, "Cell " + titleText);
        c.frame = AvFrame.Add(c.Rect, "Frame", default);
        c.frame.Radius = 0f; c.frame.Stroke = 0f; c.frame.Bracket = 0f;
        AvLay.Fill(c.frame.rectTransform);
        c.led = AvFrame.Add(c.Rect, "Led", default);
        c.led.Radius = 0f; c.led.Stroke = 0f; c.led.Bracket = 0f;

        if (spriteIcon != null)
        {
            c.spriteImg = AvLay.Solid(c.Rect, "Sprite", Color.white);
            c.spriteImg.sprite = spriteIcon;
            c.spriteImg.preserveAspect = true;
            c.led.enabled = false;
        }
        else if (icon != AvIcon.None)
        {
            c.glyph = AvIcons.Make(c.Rect, icon, tile ? TileIconSize : AvGridTokens.IconTool, Color.clear);
            c.led.enabled = false;
        }

        c.title = AvText.Make(c.Rect, "Title", AvTextRole.Head, titleText, tile ? TextAlignmentOptions.Center : TextAlignmentOptions.TopLeft, true);
        c.sub = AvText.Make(c.Rect, "Sub", AvTextRole.ProseSmall, subText ?? "", tile ? TextAlignmentOptions.Center : TextAlignmentOptions.TopLeft, true);
        c.stateWord = AvText.Make(c.Rect, "State", AvTextRole.Label, "", TextAlignmentOptions.TopRight);
        AvText.Fit(c.stateWord, false);
        c.motion = c.Rect.gameObject.AddComponent<CellMotion>();
        c.motion.Frame = c.frame;
        c.motion.enabled = false;
        AvHit hit = c.hit = AvHit.On(c.frame);
        hit.Hover = h => { c.hover = h; c.Restyle(); c.Hovered?.Invoke(h); };
        hit.Press = p => { c.pressed = p; c.Restyle(); };
        hit.Click = e =>
        {
            if (e.button == PointerEventData.InputButton.Right)
            {
                c.OnRightClick?.Invoke();
                c.Refresh();
                hit.Cue = AvUiCue.Press;
                return;
            }
            if (e.button != PointerEventData.InputButton.Left || c.set == null) return;
            bool was = c.on;
            c.set(!c.on);
            c.Refresh();
            hit.Cue = c.on == was ? AvUiCue.Press : c.on ? AvUiCue.Engage : AvUiCue.Release;
        };
        c.Refresh();
        return c;
    }

    public static AvCell Tile(RectTransform parent, string titleText, string subText, Func<bool> get, Action<bool> set,
        Sprite spriteIcon = null, AvIcon icon = AvIcon.None, string onWord = "ON", string offWord = "OFF") =>
        Toggle(parent, titleText, subText, get, set, onWord, offWord, icon, spriteIcon, tile: true);

    public bool Interactable
    {
        get => interactable;
        set { if (interactable == value) return; interactable = value; hit.Interactable = value; Restyle(); }
    }

    public bool SetTitle(string titleText, string subText)
    {
        bool changed = AvText.Set(title, titleText);
        changed |= AvText.Set(sub, subText);
        if (!changed) return false;
        if (placed) Place(lastSlot);
        Changed();
        return true;
    }

    public void SetSprite(Sprite sprite)
    {
        if (sprite == null)
        {
            if (spriteImg != null) AvBind.Active(spriteImg, false);
            led.enabled = !HasGlyph;
            if (placed) Place(lastSlot);
            Changed();
            return;
        }
        if (spriteImg == null)
        {
            spriteImg = AvLay.Solid(Rect, "Sprite", Color.white);
            spriteImg.preserveAspect = true;
        }
        spriteImg.sprite = sprite;
        AvBind.Active(spriteImg, true);
        if (glyph != null) AvBind.Active(glyph, false);
        led.enabled = false;
        styledLook = -1;
        Restyle();
        if (placed) Place(lastSlot);
        Changed();
    }

    public bool SetGlyph(AvIcon icon)
    {
        if (icon == AvIcon.None)
        {
            if (glyph == null || !glyph.gameObject.activeSelf) return false;
            AvLay.Show(glyph, false);
            led.enabled = !HasSprite;
            if (placed) Place(lastSlot);
            Changed();
            return true;
        }
        bool created = glyph == null;
        float iconSize = tileMode ? TileIconSize : AvGridTokens.IconTool;
        if (created) glyph = AvIcons.Make(Rect, icon, iconSize, Color.clear);
        else AvIcons.Set(glyph, icon, iconSize);
        AvLay.Show(glyph, true);
        if (spriteImg != null) AvBind.Active(spriteImg, false);
        led.enabled = false;
        styledLook = -1;
        Restyle();
        if (placed && created) Place(lastSlot);
        if (created) Changed();
        return created;
    }

    public void Refresh()
    {
        bool now = get != null && get();
        if (now != on) on = now;
        bool hadState = stateWord.text.Length > 0;
        AvText.Set(stateWord, on ? onWord : offWord);
        if (hadState != (stateWord.text.Length > 0))
        {
            if (placed) Place(lastSlot);
            Changed();
        }
        Restyle();
    }

    public override float Measure(float width)
    {
        if (tileMode)
        {
            float w = Mathf.Max(1f, width - 2f * PadX);
            float iconH = (HasSprite || HasGlyph) ? TileIconSize + 4f : 0f;
            float subH = sub.text.Length > 0 ? 2f + AvText.Height(sub, w) : 0f;
            return Mathf.Max(AvGridTokens.ToolCell, PadY + iconH + AvText.Height(title, w) + subH + PadY);
        }
        float textW = TextWidth(width);
        float h = PadY + AvText.Height(title, textW) + (sub.text.Length > 0 ? 2f + AvText.Height(sub, textW) : 0f) + PadY;
        return Mathf.Max(AvGridTokens.ToolCell, h);
    }

    public override void Place(AvSlot s)
    {
        base.Place(s);
        lastSlot = s; placed = true;
        if (tileMode)
        {
            float w = Mathf.Max(1f, s.W - 2f * PadX);
            float y = PadY;
            if (HasSprite)
            {
                AvLay.Place(spriteImg.rectTransform, (s.W - TileIconSize) * 0.5f, y, TileIconSize, TileIconSize);
                y += TileIconSize + 4f;
            }
            else if (HasGlyph)
            {
                AvLay.Place(glyph.rectTransform, (s.W - TileIconSize) * 0.5f, y, TileIconSize, TileIconSize);
                y += TileIconSize + 4f;
            }
            else
            {
                AvLay.Place(led.rectTransform, PadX, PadY + 4f, Led, Led);
            }
            float th = AvText.Height(title, w);
            AvLay.Place(title.rectTransform, PadX, y, w, th);
            AvLay.Place(sub.rectTransform, PadX, y + th + 2f, w, AvText.Height(sub, w));
            AvLay.Place(stateWord.rectTransform, s.W - PadX - StateW, PadY, StateW, 16f);
            return;
        }

        float x = PadX + Lead + 6f, textW = TextWidth(s.W);
        float titleH = AvText.Height(title, textW);
        AvLay.Place(led.rectTransform, PadX, PadY + 5f, Led, Led);
        if (HasSprite) AvLay.Place(spriteImg.rectTransform, PadX, PadY, Lead, Lead);
        if (HasGlyph) AvLay.Place(glyph.rectTransform, PadX, PadY, Lead, Lead);
        AvLay.Place(title.rectTransform, x, PadY, textW, titleH);
        AvLay.Place(sub.rectTransform, x, PadY + titleH + 2f, textW, AvText.Height(sub, textW));
        AvLay.Place(stateWord.rectTransform, s.W - PadX - StateW, PadY, StateW, 16f);
    }

    public override void Restyle()
    {
        int look = (interactable ? 0 : 1) | (on ? 2 : 0) | (hover ? 4 : 0) | (pressed ? 8 : 0);
        if (look == styledLook && styledGen == AvStyleHost.FuiGeneration) return;
        styledLook = look; styledGen = AvStyleHost.FuiGeneration;
        string st = !interactable ? "disabled" : pressed ? "pressed" : on ? "on" : hover ? "hover" : null;
        AvStyle c = AvStyleHost.FuiStyle("cell", st);
        Color fill = AvStyleHost.Resolve(c.Background, AvTheme.Surface);
        Color edge = c.Border.HasValue ? AvStyleHost.Resolve(c.Border, Color.clear) : Color.clear;
        if (on && !interactable)
        {
            AvStyle selected = AvStyleHost.FuiStyle("cell", "on");
            fill = AvStyleHost.Resolve(selected.Background, fill); fill.a *= .7f;
            edge = selected.Border.HasValue ? AvStyleHost.Resolve(selected.Border, Color.clear).WithAlpha(.75f) : Color.clear;
        }
        if (on && interactable && hover && !pressed && edge.a > 0f) edge = Color.Lerp(edge, AvInk.Ink, .35f);
        frame.Stroke = edge.a > 0f ? 1f : 0f;
        motion.SetTarget(fill, edge, pressed ? AvMotion.PressSeconds : AvMotion.HoverSeconds);
        title.color = AvStyleHost.Resolve(c.Color, AvTheme.TextPrimary);
        sub.color = interactable ? AvStyleHost.FuiInk("cell-sub", AvTheme.Dim) : AvInk.Muted;
        stateWord.color = AvStyleHost.FuiInk("cell-state", AvTheme.Disabled, on ? "on" : null);
        if (!interactable) stateWord.color = Color.Lerp(sub.color, stateWord.color, .5f);
        Color ledColor = AvStyleHost.FuiFill("cell-led", AvTheme.RailInert, on ? "on" : null);
        if (!interactable) ledColor = ledColor.WithAlpha(.75f);
        led.Paint(ledColor, Color.clear);
        frame.SetLeftBar(on && !tileMode ? 3f : 0f, ledColor);
        frame.SetBottomBar(on && tileMode ? 2f : 0f, ledColor);
        if (HasGlyph) glyph.color = on ? ledColor : sub.color;
        if (HasSprite) spriteImg.color = interactable ? Color.white : new Color(1f, 1f, 1f, 0.55f);
    }

    private bool HasSprite => spriteImg != null && spriteImg.gameObject.activeSelf;
    private bool HasGlyph => glyph != null && glyph.gameObject.activeSelf;
    private float Lead => (HasSprite || HasGlyph) ? AvGridTokens.IconTool : Led;
    private float TextWidth(float width) => Mathf.Max(1f, width - 2f * PadX - Lead - 6f -
        (stateWord.text.Length > 0 ? StateW + StateGap : 0f));

    private sealed class CellMotion : MonoBehaviour
    {
        public AvFrame Frame;
        private Color curFill, curEdge, targetFill, targetEdge;
        private float duration = AvMotion.HoverSeconds;
        private bool hasPainted;

        public void SetTarget(Color fill, Color edge, float seconds)
        {
            targetFill = fill;
            targetEdge = edge;
            duration = seconds;
            if (Frame == null) { enabled = false; return; }
            if (!hasPainted || !Application.isPlaying || AvMotion.ReducedMotion || !isActiveAndEnabled)
            {
                curFill = fill; curEdge = edge;
                hasPainted = true;
                enabled = false;
                Frame.Paint(curFill, curEdge);
                return;
            }
            enabled = !AvMotion.ColorEqual(curFill, targetFill) || !AvMotion.ColorEqual(curEdge, targetEdge);
        }

        private void OnDisable()
        {
            if (hasPainted && Frame != null)
            {
                curFill = targetFill; curEdge = targetEdge;
                Frame.Paint(curFill, curEdge);
            }
            enabled = false;
        }

        private void Update()
        {
            if (Frame == null) { enabled = false; return; }
            float dt = Time.unscaledDeltaTime;
            curFill = AvMotion.StepColor(curFill, targetFill, dt, duration);
            curEdge = AvMotion.StepColor(curEdge, targetEdge, dt, duration);
            Frame.Paint(curFill, curEdge);
            if (AvMotion.ColorEqual(curFill, targetFill) && AvMotion.ColorEqual(curEdge, targetEdge))
            {
                curFill = targetFill; curEdge = targetEdge;
                Frame.Paint(curFill, curEdge);
                enabled = false;
            }
        }
    }
}
