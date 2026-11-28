using BoscaliSummer.Features.Comms.Domain;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Comms.Presentation
{
    internal sealed partial class CommsMfdPanel
    {
        private static readonly AvIcon[] CallIcons =
        {
            AvIcon.ArrowUpRight, AvIcon.AlertTriangle, AvIcon.Target, AvIcon.Radar2, AvIcon.AlertCircle,
            AvIcon.Clock, AvIcon.ArrowBackUp, AvIcon.CircleCheck, AvIcon.InfoCircle, AvIcon.X, AvIcon.Heart, AvIcon.Flag,
        };

        private void BuildCallsPage(AvFlow p)
        {
            p.Section(AvIcon.Message2, "BREVITY CALLS", "ALWAYS TO TEAM");
            var callSpecs = new AvControl.Spec[CommsCatalog.Calls.Length];
            var callHelps = new string[callSpecs.Length];
            for (int i = 0; i < callSpecs.Length; i++)
            {
                int call = i;
                BrevityCall brevity = CommsCatalog.Calls[i];
                callSpecs[i] = new AvControl.Spec(brevity.Code, () => comms.Call(call), ToneStyle(brevity.Tone), CallIcons[i % CallIcons.Length]);
                callHelps[i] = brevity.Code + ": " + brevity.Meaning +
                    (brevity.MarksPosition ? " Also pins a ping to your aircraft." : "") +
                    " Always goes to your team.";
            }
            ButtonGrid(p, callSpecs, 3, callHelps);
        }
    }
}
