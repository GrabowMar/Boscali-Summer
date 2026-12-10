using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

// Draw the key on the console rather than obscuring the part of the map it describes.
internal sealed class SatelliteTerritoryKey : MaskableGraphic
{
    private const float Row = 26f;
    private static readonly string[] Names = { MfdStrings.Map.Friendly, MfdStrings.Map.HostileLabel,
        MfdStrings.Map.Contested, MfdStrings.Map.FrontLine, MfdStrings.Map.HighPressure };
    private TMP_Text[] labels;
    private Vector2[] swatches;
    internal bool SidesOnly { get; private set; }

    internal static float Height(float width) => width < 410f ? Row * 2f : Row;
    internal float PairWidth => 43f + AvText.Width(labels[0]) + AvText.Width(labels[1]);

    internal static SatelliteTerritoryKey Create(RectTransform parent, bool sidesOnly = false)
    {
        var key = AvLay.Child(parent, sidesOnly ? "Front sides" : "Territory key").gameObject.AddComponent<SatelliteTerritoryKey>();
        key.SidesOnly = sidesOnly;
        key.raycastTarget = false;
        int count = sidesOnly ? 2 : Names.Length;
        key.labels = new TMP_Text[count];
        key.swatches = new Vector2[count];
        for (int i = 0; i < count; i++)
        {
            TMP_Text label = AvText.Make(key.rectTransform, Names[i], AvTextRole.Prose, Names[i]);
            label.raycastTarget = false;
            label.color = AvStyleHost.FuiInk("row-sub", AvInk.Dim);
            key.labels[i] = label;
        }
        return key;
    }

    internal void Layout(float left, float top, float width, float height)
    {
        AvLay.Place(rectTransform, left, top, width, height);
        bool wrap = !SidesOnly && width < 410f;
        float rowHeight = wrap ? height * .5f : height;
        float inset = SidesOnly ? 0f : 10f;
        float x = inset, y = 0f;
        for (int i = 0; i < labels.Length; i++)
        {
            if (i == 3 && wrap) { x = inset; y = rowHeight; }
            float textWidth = AvText.Width(labels[i]);
            swatches[i] = new Vector2(x, -y - rowHeight * .5f);
            AvLay.Place(labels[i], x + 17f, y, textWidth + 2f, rowHeight);
            x += 17f + textWidth + (SidesOnly ? 7f : width < 490f ? 8f : 20f);
        }
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        if (swatches == null) return;
        Rect r = rectTransform.rect;
        if (!SidesOnly)
            SatelliteOverlay.Line(vh, new Vector2(0, r.yMin + .5f), new Vector2(r.xMax, r.yMin + .5f), 1f,
                AvStyleHost.FuiInk("hairline", AvInk.Hairline));
        for (int i = 0; i < swatches.Length; i++)
        {
            Vector2 a = swatches[i], b = a + Vector2.right * 12f;
            switch (i)
            {
                case 0:
                case 1:
                    bool friendly = i == 0;
                    Vector2 outward = friendly ? Vector2.up : Vector2.down;
                    SatelliteOverlay.Line(vh, a, b, 1f, SatelliteInk.FrontInk);
                    SatelliteInk.DrawBankMark(vh, (a + b) * .5f + outward * 3.5f, Vector2.right, outward, 1f, friendly);
                    break;
                case 2:
                    for (int x = 0; x < 12; x += 4)
                        SatelliteOverlay.Line(vh, a + new Vector2(x, -3f), a + new Vector2(x + 3f, 3f), 2f,
                            TacticalSectorGrid.SatelliteContestedTint);
                    break;
                case 3: SatelliteOverlay.Line(vh, a, b, 2f, SatelliteInk.FrontInk); break;
                case 4: SatelliteOverlay.Line(vh, a, b, 4f, SatelliteInk.PressureInk); break;
            }
        }
    }
}
