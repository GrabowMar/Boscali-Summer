using System.Collections.Generic;
using BoscaliSummer.Core;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Hud.Presentation
{
    internal static class BufferGuard
    {
        private static readonly HashSet<string> Warned = new HashSet<string>();

        public static void Check(AvQuadBuffer buffer, string surface)
        {
            if (buffer == null || !buffer.Overflowed || !Warned.Add(surface)) return;
            Plugin.Logger?.LogWarning("[Hud] " + surface + " vector buffer full (" + buffer.Capacity + " quads); some strokes were dropped.");
        }
    }
}
