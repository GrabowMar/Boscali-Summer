using System;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// A single-line text box for names and searches that switches off the game's keyboard controls while the player types, so
/// letters do not fly the aircraft.
/// </summary>
public sealed class AvField : AvPart
{
    private const float IconMinWidth = 155f;
    private readonly AvFrame frame;
    private readonly RectTransform area;
    private readonly TMP_InputField input;
    private readonly TMP_Text text, hint, leadingGlyph;
    private readonly AvControl clearBtn;
    private readonly Action<string> onChange;
    private float currentWidth = 220f;
    private bool focused, guarded;

    public AvField(RectTransform parent, string placeholder, int maxChars, Action<string> submit, Action<string> onChange = null, AvIcon leadingIcon = AvIcon.None, bool clearable = false)
    {
        this.onChange = onChange;
        Rect = AvLay.Child(parent, "Field");
        frame = AvFrame.Add(Rect, "Frame", default);
        frame.Radius = 0f; frame.Stroke = 1f; frame.Bracket = 0f; frame.Recessed = true;
        AvLay.Fill(frame.rectTransform);
        frame.raycastTarget = true;
        area = AvLay.Child(Rect, "TextArea"); AvLay.Fill(area, 0f);
        area.offsetMin = new Vector2(10f, 4f); area.offsetMax = new Vector2(-10f, -4f);
        area.gameObject.AddComponent<UnityEngine.UI.RectMask2D>();
        text = AvText.Make(area, "Text", AvTextRole.Prose); AvLay.Fill(text.rectTransform);
        hint = AvText.Make(area, "Hint", AvTextRole.Prose, placeholder ?? ""); AvLay.Fill(hint.rectTransform);
        if (leadingIcon != AvIcon.None)
        {
            leadingGlyph = AvIcons.Make(Rect, leadingIcon, 14f, Color.white);
            leadingGlyph.raycastTarget = false;
            AvLay.Place(leadingGlyph, 8f, 8f, 16f, 16f);
        }
        if (clearable)
        {
            clearBtn = AvControl.Make(Rect, new AvControl.Spec("", ClearText, AvButtonStyle.Quiet, AvIcon.X));
            clearBtn.SetGlyphSize(12f);
            clearBtn.Bracket = 0f;
            AvLay.Show(clearBtn.Rect, false);
        }
        input = Rect.gameObject.AddComponent<TMP_InputField>();
        input.textViewport = area; input.textComponent = text; input.placeholder = hint;
        input.targetGraphic = frame; input.characterLimit = Mathf.Clamp(maxChars, 1, 256);
        input.lineType = TMP_InputField.LineType.SingleLine;
        AvInput.StripNavigation(input);
        input.onSelect.AddListener(_ => { focused = true; if (!guarded) { guarded = true; AvInput.KeyboardGuard.Acquire(); } Restyle(); });
        input.onDeselect.AddListener(_ => { focused = false; Release(); Restyle(); });
        input.onValueChanged.AddListener(v =>
        {
            UpdateInsets();
            this.onChange?.Invoke(v ?? "");
        });
        input.onSubmit.AddListener(v => { submit?.Invoke(v); Release(); AvInput.Deselect(input.gameObject); });
        Rect.gameObject.AddComponent<ReleaseOnDisable>().Owner = this;
        UpdateInsets();
        Restyle();
    }

    public string Text
    {
        get => input.text;
        set
        {
            string next = value ?? "";
            if (input.text != next) input.text = next;
            UpdateInsets();
        }
    }

    private void ClearText()
    {
        if (string.IsNullOrEmpty(input.text)) return;
        input.text = "";
        UpdateInsets();
        onChange?.Invoke("");
    }

    private void UpdateInsets()
    {
        bool showIcon = leadingGlyph != null && currentWidth >= IconMinWidth;
        bool hasText = !string.IsNullOrEmpty(input != null ? input.text : null);
        bool showClear = clearBtn != null && hasText;
        if (leadingGlyph != null) AvLay.Show(leadingGlyph, showIcon);
        if (clearBtn != null)
        {
            AvLay.Show(clearBtn.Rect, showClear);
            if (showClear) AvLay.Place(clearBtn.Rect, Mathf.Max(2f, currentWidth - 26f), 4f, 24f, 24f);
        }
        float left = showIcon ? 28f : 10f;
        float right = showClear ? -28f : -10f;
        Vector2 min = new Vector2(left, 4f);
        Vector2 max = new Vector2(right, -4f);
        if (area.offsetMin != min) area.offsetMin = min;
        if (area.offsetMax != max) area.offsetMax = max;
    }

    private void Release() { if (guarded) { guarded = false; AvInput.KeyboardGuard.Release(); } }

    public override float Measure(float width) => 32f;

    public override void Place(AvSlot slot)
    {
        base.Place(slot);
        currentWidth = slot.W;
        if (leadingGlyph != null) AvLay.Place(leadingGlyph, 8f, (slot.H - 16f) * 0.5f, 16f, 16f);
        if (clearBtn != null) AvLay.Place(clearBtn.Rect, Mathf.Max(2f, slot.W - 26f), (slot.H - 24f) * 0.5f, 24f, 24f);
        UpdateInsets();
    }

    public override void Restyle()
    {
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
        if (leadingGlyph != null) leadingGlyph.color = focused ? AvInk.Select : AvInk.Muted;
        if (clearBtn != null) clearBtn.Restyle();
    }

    private sealed class ReleaseOnDisable : MonoBehaviour
    {
        public AvField Owner;
        private void OnDisable() => Owner?.Release();
    }
}
