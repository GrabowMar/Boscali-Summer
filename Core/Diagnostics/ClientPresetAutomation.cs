using System.Collections.Generic;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Core.Diagnostics
{
    public static class ClientPresetAutomation
    {
        public static Dictionary<string, object> Step(Dictionary<string, object> args)
        {
            ClientSettingsBoard board = ClientSettingsBoard.Live;
            if (board == null) return new Dictionary<string, object> { ["ok"] = false };
            if (args != null && args.TryGetValue("preset", out object p)) board.ApplyPreset(System.Convert.ToInt32(p));

            if (args != null && args.TryGetValue("off", out object off))
                BoscaliSummer.Core.Game.MissionProfile.SetDisabled(BoscaliSummer.Core.Game.MissionProfile.Parse(off as string ?? ""));
            var result = new Dictionary<string, object> { ["ok"] = true };
            for (int i = 0; i < 3; i++) result["matches" + i] = board.MatchesPreset(i);
            foreach (ClientSetting row in board.Rows)
                if (row is ClientSettingToggle t && t.Presets != null) result[row.Label] = t.Value;
                else if (row is ClientSettingChoice c && c.Presets != null) result[row.Label] = c.Entry.BoxedValue.ToString();
            return result;
        }
    }
}
