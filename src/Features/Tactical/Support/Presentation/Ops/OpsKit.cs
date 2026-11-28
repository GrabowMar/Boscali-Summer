using System;
using BoscaliSummer.Features.Support.Domain;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Support.Presentation.Ops
{
    internal static class OpsKit
    {
        public static string Grid(float x, float z)
        {
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (map != null && map.gridLabels != null)
            {
                try { return map.gridLabels.GetGridPosition(new GlobalPosition(x, 0f, z)).ToUpperInvariant(); }
                catch (Exception) {  }
            }
            return FallbackGrid(x, z);
        }

        internal static Func<float, float, string> FallbackGrid = (x, z) => TheaterGrid.Kilometres(x, z);

        public static AvControl.Spec Spec(string label, Action click, AvButtonStyle style = AvButtonStyle.Default, AvIcon icon = AvIcon.None) =>
            new AvControl.Spec(label, click, style, icon);

        public static void Enable(AvControl c, bool on) { if (c != null && c.Interactable != on) c.Interactable = on; }
        public static void Label(AvControl c, string text) { if (c != null && c.Label != text) c.Label = text; }
    }
}
