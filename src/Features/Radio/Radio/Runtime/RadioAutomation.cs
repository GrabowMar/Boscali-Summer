#if !PUBLIC_RELEASE
using System.Collections.Generic;
using static BoscaliSummer.Core.Diagnostics.AutomationArgs;

namespace BoscaliSummer.Features.Radio.Runtime
{
    public static class RadioAutomation
    {
        public static Dictionary<string, object> Step(Dictionary<string, object> args)
        {
            Dictionary<string, object> state = RadioManager.AutomationStep(
                Has(args, "station") ? Text(args, "station") : null,
                Has(args, "faction") ? Text(args, "faction") : null,
                Has(args, "advance") && Bool(args, "advance"),
                Text(args, "action"),
                Has(args, "receive") ? (bool?)Bool(args, "receive") : null,
                Has(args, "military_volume") ? (float?)Number(args, "military_volume", .9f) : null,
                Has(args, "music_volume") ? (float?)Number(args, "music_volume", .8f) : null);
            return state ?? Failure("RadioAutomation", "Step", "no radio in this scene");
        }
    }
}
#endif
