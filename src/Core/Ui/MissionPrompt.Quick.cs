using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui.Pure;
using TMPro;
using UnityEngine;

namespace BoscaliSummer.Core.Ui
{
    // What a new player meets first: two whole answers, and the tiles only for whoever asks for them.
    internal sealed partial class MissionPrompt
    {
        // The battlefield systems that are only something new to fly or carry.
        private static readonly string[] FlyingExtras = { "vanguard", "skylark" };

        private RectTransform quick;
        private string pickingFor;   // the mission whose player asked for the tiles

        private bool QuickWanted => BoscaliMission.PendingMission != null && pickingFor != mission;

        private void BuildQuick()
        {
            const float w = 520f, gap = 28f, x = (Width - 2f * w - gap) * .5f;
            quick = AvLay.Child(window.Root, "QuickStage");
            AvLay.Place(quick, 0f, DashboardDeck.Top, Width, DashboardDeck.H);
            QuickText(MfdStrings.Mission.QuickTitle, AvTextRole.Headline, 30f, x, 100f, 2f * w + gap, 44f);
            QuickChoice(x, w, MfdStrings.Mission.EverythingOn, MfdStrings.Mission.EverythingOnHelp, AvIcon.CircleCheck, null);
            QuickChoice(x + w + gap, w, MfdStrings.Mission.FlyingExtrasOnly, MfdStrings.Mission.FlyingExtrasOnlyHelp, AvIcon.Plane, FlyingExtras);
            AvControl choose = AvControl.Make(quick, new AvControl.Spec(MfdStrings.Mission.ChooseSystems, ChooseSystems,
                icon: AvIcon.AdjustmentsHorizontal));
            SizeControl(choose);
            AvLay.Place(choose.Rect, (Width - 320f) * .5f, 400f, 320f, 44f);
            quick.gameObject.SetActive(false);
        }

        private void QuickChoice(float x, float w, string label, string help, AvIcon icon, string[] keep)
        {
            // Not Primary: its amber fill washes the large label out.
            AvControl button = AvControl.Make(quick, new AvControl.Spec(label, () => { Preset(keep); Done(false, false); }, icon: icon));
            SizeControl(button);
            TMP_Text caption = button.Rect.Find("Label").GetComponent<TMP_Text>();
            caption.fontSize = caption.fontSizeMax = 24f;
            button.Accent = new Color(.72f, .85f, .93f);
            AvLay.Place(button.Rect, x, 190f, w, 92f);
            QuickText(help, AvTextRole.Prose, 16f, x, 296f, w, 66f);
        }

        private void QuickText(string value, AvTextRole role, float size, float x, float y, float w, float h)
        {
            TMP_Text text = AvText.Make(quick, "Quick", role, value, TextAlignmentOptions.Top, true);
            text.fontSize = size;
            text.raycastTarget = false;
            AvLay.Place(text.rectTransform, x, y, w, h);
        }

        private void ChooseSystems()
        {
            pickingFor = mission;
            SelectPage(true);
        }
    }
}
