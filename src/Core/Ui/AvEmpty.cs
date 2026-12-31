using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Fills a panel page that has nothing to list yet with a drawing, or a large faint sign where pictures are off, a line that says so and a hint of what to do next.
/// </summary>
public sealed class AvEmpty : AvPart
{
    private const float IconSize = 84f, Above = 40f, ArtAbove = 24f, Below = 28f, ActionH = 36f;
    private readonly float artSide;
    private readonly TMP_Text icon, title, hint;
    private readonly MfdPlateArt art;
    private readonly AvControl action;
    private AvState state = AvState.Inert;

    public AvEmpty(RectTransform parent, AvIcon picture, MfdPlate drawing, string titleText = "", string hintText = "", float artSide = 212f, AvControl.Spec? action = null)
    {
        this.artSide = artSide;
        Rect = AvLay.Child(parent, "Empty");
        Grow = 1f; // takes the rest of the page, so the drawing sits in the middle and not under the header
        art = AvLay.Child(Rect, "Art").gameObject.AddComponent<MfdPlateArt>();
        MfdPlates.Apply(art, drawing);
        icon = AvIcons.Make(Rect, picture, IconSize, Color.white);
        icon.raycastTarget = false;
        title = AvText.Make(Rect, "Title", AvTextRole.Title, titleText, TextAlignmentOptions.Top, true);
        title.raycastTarget = false;
        hint = AvText.Make(Rect, "Hint", AvTextRole.Prose, hintText, TextAlignmentOptions.Top, true);
        hint.raycastTarget = false;
        if (action.HasValue) this.action = AvControl.Make(Rect, action.Value);
        Restyle();
    }

    public AvControl Action => action;

    public void Set(string titleText, string hintText, AvState next = AvState.Inert)
    {
        bool other = next != state;
        if (other) { state = next; Restyle(); }
        if (AvText.Set(title, titleText) | AvText.Set(hint, hintText) | other) Changed();
    }

    // A warning keeps its coloured sign: the drawing says only that nothing is here yet.
    private bool ShowArt => state == AvState.Inert && AvConsoleLook.Art && art.texture != null;
    private float PictureBottom => ShowArt ? ArtAbove + artSide + 14f : Above + IconSize + 14f;

    private static float TextWidth(float width) => Mathf.Max(60f, width - 48f);

    private float HintHeight(float width) => string.IsNullOrEmpty(hint.text) ? 0f : AvText.Height(hint, TextWidth(width)) + 6f;

    private float ActionHeight => action == null ? 0f : ActionH + 16f;

    public override float Measure(float width) =>
        PictureBottom + AvText.Height(title, TextWidth(width)) + HintHeight(width) + ActionHeight + Below;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        float w = TextWidth(s.W), x = (s.W - w) * .5f, top = Mathf.Max(0f, s.H - Measure(s.W)) * .36f, y = top + PictureBottom;
        art.enabled = ShowArt;
        icon.enabled = !ShowArt;
        AvLay.Place(art.rectTransform, (s.W - artSide) * .5f, top + ArtAbove, artSide, artSide);
        AvLay.Place(icon.rectTransform, (s.W - IconSize) * .5f, top + Above, IconSize, IconSize);
        float h = AvText.Height(title, w);
        AvLay.Place(title.rectTransform, x, y, w, h);
        AvLay.Place(hint.rectTransform, x, y + h + 6f, w, Mathf.Max(1f, HintHeight(s.W)));
        if (action != null)
        {
            float aw = Mathf.Min(w, Mathf.Max(170f, action.PreferredWidth + 24f));
            AvLay.Place(action.Rect, (s.W - aw) * .5f, y + h + HintHeight(s.W) + 16f, aw, ActionH);
        }
    }

    public override void Restyle()
    {
        icon.color = state == AvState.Inert ? AvInk.Select.WithAlpha(.3f) : AvInk.State(state);
        art.color = MfdPlates.Tint();
        title.color = AvInk.Ink;
        hint.color = AvInk.Dim;
        if (action != null) action.Restyle();
    }
}
