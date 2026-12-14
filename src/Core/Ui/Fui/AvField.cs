using System;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public sealed class AvField : AvPart
{
    private readonly AvFrame frame;
    private readonly TMP_InputField input;
    private readonly TMP_Text text, hint;
    private bool focused, guarded;
    private AvMenuSkin menuSkin;

    public AvField(RectTransform parent, string placeholder, int maxChars, Action<string> submit, Action<string> onChange = null)
    {
        Rect = AvLay.Child(parent, "Field");
        frame = AvFrame.Add(Rect, "Frame", default);
        frame.Radius = 0f; frame.Stroke = 1f; frame.Bracket = 0f; frame.Recessed = true;
        AvLay.Fill(frame.rectTransform);
        frame.raycastTarget = true;
        RectTransform area = AvLay.Child(Rect, "TextArea"); AvLay.Fill(area, 0f);
        area.offsetMin = new Vector2(10f, 4f); area.offsetMax = new Vector2(-10f, -4f);
        area.gameObject.AddComponent<UnityEngine.UI.RectMask2D>();
        text = AvText.Make(area, "Text", AvTextRole.Prose); AvLay.Fill(text.rectTransform);
        hint = AvText.Make(area, "Hint", AvTextRole.Prose, placeholder ?? ""); AvLay.Fill(hint.rectTransform);
        input = Rect.gameObject.AddComponent<TMP_InputField>();
        input.textViewport = area; input.textComponent = text; input.placeholder = hint;
        input.targetGraphic = frame; input.characterLimit = Mathf.Clamp(maxChars, 1, 256);
        input.lineType = TMP_InputField.LineType.SingleLine;
        AvInput.StripNavigation(input);
        input.onSelect.AddListener(_ => { focused = true; if (!guarded) { guarded = true; AvInput.KeyboardGuard.Acquire(); } Restyle(); });
        input.onDeselect.AddListener(_ => { focused = false; Release(); Restyle(); });
        if (onChange != null) input.onValueChanged.AddListener(v => onChange(v ?? ""));
        input.onSubmit.AddListener(v => { submit?.Invoke(v); Release(); AvInput.Deselect(input.gameObject); });
        Rect.gameObject.AddComponent<ReleaseOnDisable>().Owner = this;
        Restyle();
    }

    public string Text
    {
        get => input.text;
        set
        {
            string next = value ?? "";
            if (input.text != next) input.text = next;
        }
    }

    private void Release() { if (guarded) { guarded = false; AvInput.KeyboardGuard.Release(); } }

    public override float Measure(float width) => 32f;

    internal void MatchMenu(AvMenuSkin skin)
    {
        menuSkin = skin;
        skin.Match(text);
        skin.Match(hint);
        frame.Recessed = false;
        frame.SetBottomBar(0f, Color.clear);
        input.customCaretColor = true;
        input.caretColor = skin.Ink;
        input.selectionColor = skin.Fill.WithAlpha(.35f);
        Restyle();
    }

    public override void Restyle()
    {
        if (menuSkin != null)
        {
            frame.Paint(Color.black.WithAlpha(.55f), focused ? menuSkin.Fill : menuSkin.Rule);
            text.color = menuSkin.Ink;
            hint.color = menuSkin.Muted;
            return;
        }
        AvStyle f = AvStyleHost.FuiStyle("field", focused ? "focus" : null);
        AvStyle b = AvStyleHost.FuiStyle("field");
        input.customCaretColor = true;
        input.caretColor = AvInk.Select;
        input.selectionColor = AvInk.Select.WithAlpha(.22f);
        frame.Stroke = 1f;
        frame.SetBottomBar(focused ? 2f : 0f, AvInk.Select);
        frame.Paint(AvStyleHost.Resolve(f.Background.HasValue ? f.Background : b.Background, AvTheme.SurfaceSunken),
                    AvStyleHost.Resolve(f.Border, AvTheme.Frame));
        text.color = AvStyleHost.Resolve(b.Color, AvTheme.TextPrimary);
        hint.color = AvStyleHost.FuiInk("field-hint", AvTheme.Disabled);
    }

    private sealed class ReleaseOnDisable : MonoBehaviour
    {
        public AvField Owner;
        private void OnDisable() => Owner?.Release();
    }
}
