using System.Collections.Generic;

namespace BoscaliSummer.Core.Ui
{
    internal static class PauseKey
    {
        private static readonly List<string> holders = new List<string>(4);
        private static bool applied, was;

        internal static void Hold(string owner, bool on)
        {
            int at = holders.IndexOf(owner);
            if (on && at < 0) holders.Add(owner);
            else if (!on && at >= 0) holders.RemoveAt(at);
            if (holders.Count > 0)
            {
                if (!applied)
                {
                    was = GameplayUI.AllowPauseKeybind;
                    applied = true;
                }
                GameplayUI.AllowPauseKeybind = false;
                return;
            }
            if (!applied) return;
            applied = false;
            GameplayUI.AllowPauseKeybind = was;
        }
    }
}
