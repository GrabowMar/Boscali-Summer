using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Scenario.Presentation
{
    internal sealed partial class ScenarioStageView
    {
        private RectTransform clockBox;
        private Image clockPlate;
        private TextMeshProUGUI clockLabel, clockDigits;
        private float clockEnds = -1f;

        internal void Countdown(string label, float endsAt)
        {
            if (label == null) { clockEnds = -1f; return; }
            BuildCombat();
            clockLabel.text = label.ToUpperInvariant();
            clockEnds = endsAt;
        }

        private bool CombatShown => clockEnds >= 0f;

        private void BuildCombat()
        {
            if (clockBox != null) return;
            clockBox = AvLay.Child(root, "Countdown");
            Anchor(clockBox, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -86f), new Vector2(300f, 82f));
            clockPlate = AvLay.Solid(clockBox, "Plate", Color.clear);
            AvLay.Fill(clockPlate.rectTransform);
            clockLabel = Text(clockBox, "Label", AvTextRole.Label, 15f, TextAlignmentOptions.Top, false);
            clockLabel.characterSpacing = 6f;
            Anchor(clockLabel.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -8f), new Vector2(0f, 20f));
            clockDigits = Text(clockBox, "Digits", AvTextRole.DataStrong, 44f, TextAlignmentOptions.Bottom, false);
            Anchor(clockDigits.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 4f), new Vector2(0f, 52f));

        }

        private void PaintCombat(float game, float real)
        {
            if (clockBox == null) return;
            float clockAlpha = clockEnds >= 0f ? 1f : 0f;
            float left = Mathf.Max(0f, clockEnds - game);
            Color tone = left < 30f ? AvTheme.Hostile : AvTheme.Warning;

            float blink = left < 10f && Mathf.Repeat(real * 2f, 1f) > 0.6f ? 0.35f : 1f;
            clockPlate.color = AvTheme.Ground.WithAlpha(0.72f * clockAlpha);
            clockLabel.color = AvTheme.Dim.WithAlpha(clockAlpha);
            clockDigits.color = tone.WithAlpha(clockAlpha * blink);
            if (clockAlpha > 0f)
            {
                int tenths = Mathf.FloorToInt(left * 10f);
                clockDigits.text = (tenths / 600).ToString("00") + ":" + (tenths / 10 % 60).ToString("00") + "." + (tenths % 10);
            }

        }
    }
}
