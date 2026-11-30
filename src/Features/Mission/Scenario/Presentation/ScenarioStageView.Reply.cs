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
        private const float ReplyWidth = 1040f, ReplyPad = 24f;
        private static readonly Color PeacemakerTone = new Color(0.36f, 0.64f, 1f, 1f);

        private RectTransform replyBox;
        private Image replyPlate, replyPeacemakerBar, replyProfiteerBar, replyTimer;
        private TextMeshProUGUI replyPrompt, replyPeacemaker, replyProfiteer;
        private float replyFrom, replyUntil = -1f;

        private bool ReplyShown => replyUntil >= 0f;

        internal void Reply(string prompt, string peacemaker, string profiteer, float from, float until)
        {
            if (peacemaker == null) { replyUntil = -1f; Paint(); return; }
            BuildReply();
            replyPrompt.text = prompt ?? "";
            replyPeacemaker.text = "[Y]  PEACEMAKER   " + peacemaker;
            replyProfiteer.text = "[N]  PROFITEER   " + profiteer;
            float width = ReplyWidth - 2f * ReplyPad;
            float promptHeight = string.IsNullOrEmpty(prompt) ? 0f : Mathf.Ceil(replyPrompt.GetPreferredValues(prompt, width, 0f).y) + 10f;
            float peacemakerHeight = Mathf.Ceil(replyPeacemaker.GetPreferredValues(replyPeacemaker.text, width - 12f, 0f).y) + 14f;
            float profiteerHeight = Mathf.Ceil(replyProfiteer.GetPreferredValues(replyProfiteer.text, width - 12f, 0f).y) + 14f;
            replyBox.sizeDelta = new Vector2(ReplyWidth, 20f + promptHeight + peacemakerHeight + profiteerHeight + 14f);
            Anchor(replyPrompt.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(ReplyPad, -12f), new Vector2(-2f * ReplyPad, promptHeight));
            Anchor(replyPeacemaker.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(ReplyPad + 12f, -12f - promptHeight), new Vector2(-2f * ReplyPad - 12f, peacemakerHeight));
            Anchor(replyPeacemakerBar.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(ReplyPad, -12f - promptHeight), new Vector2(4f, peacemakerHeight));
            Anchor(replyProfiteer.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(ReplyPad + 12f, -12f - promptHeight - peacemakerHeight), new Vector2(-2f * ReplyPad - 12f, profiteerHeight));
            Anchor(replyProfiteerBar.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(ReplyPad, -12f - promptHeight - peacemakerHeight), new Vector2(4f, profiteerHeight));
            replyFrom = from;
            replyUntil = until;
            Paint();
        }

        private void BuildReply()
        {
            if (replyBox != null) return;
            replyBox = AvLay.Child(root, "Reply");
            Anchor(replyBox, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 150f), new Vector2(ReplyWidth, 160f));
            replyPlate = AvLay.Solid(replyBox, "Plate", Color.clear);
            AvLay.Fill(replyPlate.rectTransform);
            replyPrompt = Text(replyBox, "Prompt", AvTextRole.Label, 18f, TextAlignmentOptions.TopLeft, true);
            replyPeacemakerBar = AvLay.Solid(replyBox, "PeacemakerBar", Color.clear);
            replyPeacemaker = Text(replyBox, "Peacemaker", AvTextRole.Prose, 24f, TextAlignmentOptions.TopLeft, true);
            replyProfiteerBar = AvLay.Solid(replyBox, "ProfiteerBar", Color.clear);
            replyProfiteer = Text(replyBox, "Profiteer", AvTextRole.Prose, 24f, TextAlignmentOptions.TopLeft, true);
            replyTimer = AvLay.Solid(replyBox, "Timer", Color.clear);
            Anchor(replyTimer.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(ReplyPad, 8f), new Vector2(ReplyWidth - 2f * ReplyPad, 3f));
        }

        private void PaintReply(float game)
        {
            if (replyBox == null) return;
            float alpha = ReplyShown ? 1f : 0f;
            replyPlate.color = AvTheme.Ground.WithAlpha(0.88f * alpha);
            replyPrompt.color = AvTheme.Dim.WithAlpha(alpha);
            replyPeacemaker.color = PeacemakerTone.WithAlpha(alpha);
            replyPeacemakerBar.color = PeacemakerTone.WithAlpha(alpha);
            replyProfiteer.color = AvTheme.Hostile.WithAlpha(alpha);
            replyProfiteerBar.color = AvTheme.Hostile.WithAlpha(alpha);
            replyTimer.color = AvTheme.Dim.WithAlpha(0.5f * alpha);
            if (!ReplyShown) return;
            float share = Mathf.Clamp01((replyUntil - game) / Mathf.Max(0.01f, replyUntil - replyFrom));
            replyTimer.rectTransform.sizeDelta = new Vector2((ReplyWidth - 2f * ReplyPad) * share, 3f);
        }
    }
}
