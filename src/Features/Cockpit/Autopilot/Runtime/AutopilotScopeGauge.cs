using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.Autopilot.Runtime
{
    internal sealed class AutopilotScopeGauge
    {
        public void Register() => ScopeGauges.Register("land", Read);

        public void Unregister() => ScopeGauges.Unregister("land", Read);

        public bool Read(out GaugeSpec gauge)
        {
            gauge = default;
            if (!ScopeFeeds.TryRead(out ApproachScope d) || !d.Autoland) return false;
            gauge = new GaugeSpec { Id = "land", Label = "AUTOPILOT", Kind = GaugeKind.Mode, Text = ApproachWords.Of(d.Stage, d.Pad), Sub = d.Pad ? d.Field : d.Runway, Value = 0f, Tone = ScopeTone.Ink, Rank = 45 };
            return true;
        }
    }
}
