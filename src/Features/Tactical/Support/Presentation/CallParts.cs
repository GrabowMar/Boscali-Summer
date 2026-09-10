using TMPro;
using UnityEngine;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Support.Presentation
{
    internal static class OpsInk
    {
        public static Color Rail(AvState state) =>
            AvStyleHost.Resolve(AvStyleHost.FuiStyle("chip " + AvStates.Class(state)).Rail, AvTheme.RailInert);

        public static Color Word(AvState state) => state == AvState.Inert
            ? AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary)
            : AvStyleHost.FuiInk("chip " + AvStates.Class(state), AvTheme.TextPrimary);
    }

    internal static class OpsText
    {
        public static TMP_Text Line(RectTransform parent, string name, AvTextRole role, TextAlignmentOptions align)
        {
            TMP_Text t = AvText.Make(parent, name, role, "", align, false);
            AvText.Fit(t, false);
            return t;
        }
    }
}
