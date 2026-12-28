using BoscaliSummer.Core.Ai.Chatter;

namespace BoscaliSummer.Features.Radio.Runtime;

/// <summary>
/// Turns theatre news into command radio calls: world events starting, friendly paratroopers landing near the player, and
/// rooftop strongpoints holding, falling or breached.
/// </summary>
internal sealed class CommandNet
{
    private const float InsertionRange = 20000f;

    private bool insertion;
    private TheaterState.IAirAssaultHandler assault;
    private TheaterState.IUrbanSiegeHandler urbanSiege;
    private TheaterState.IActiveEventsHandler eventSource;
    private ChatterService radio;
    private string lastEvent;
    private Aircraft player;
    private readonly float[] siegeCooldowns = new float[6];

    public void Reset()
    {
        if (assault != null) assault.Landed -= InsertionLanded;
        if (urbanSiege != null) urbanSiege.OnSiegeEvent -= SiegeEventRaised;
        if (eventSource != null) eventSource.EventStarted -= EventStarted;
        eventSource = null;
        radio = null;
        lastEvent = null;
        assault = null;
        urbanSiege = null;
        player = null;
        insertion = false;
        System.Array.Clear(siegeCooldowns, 0, siegeCooldowns.Length);
    }

    public void Tick(ChatterService chatter, Aircraft me)
    {
        radio = chatter;
        player = me;
        TheaterState.IActiveEventsHandler events = TheaterState.ActiveEvents;
        if (!ReferenceEquals(eventSource, events))
        {
            if (eventSource != null) eventSource.EventStarted -= EventStarted;
            eventSource = events;
            if (eventSource != null)
            {
                eventSource.EventStarted += EventStarted;
                ActiveEventView current = eventSource.Current;
                if (current != null && (current.IsSuper || chatter.Now - current.StartedAtMissionTime < 3f)) EventStarted(current);
            }
        }
        TheaterState.IAirAssaultHandler observation = TheaterState.AirAssault.Events;
        if (!ReferenceEquals(assault, observation))
        {
            if (assault != null) assault.Landed -= InsertionLanded;
            assault = observation;
            if (assault != null) assault.Landed += InsertionLanded;
        }
        TheaterState.IUrbanSiegeHandler siege = TheaterState.UrbanSiege;
        if (!ReferenceEquals(urbanSiege, siege))
        {
            if (urbanSiege != null) urbanSiege.OnSiegeEvent -= SiegeEventRaised;
            urbanSiege = siege;
            if (urbanSiege != null) urbanSiege.OnSiegeEvent += SiegeEventRaised;
        }
        if (insertion)
        {
            insertion = false;
            ChatterSpeaker drop = chatter.Station(ChatterNet.Command, "DROP LEAD");
            drop.Character = "paratrooper";
            chatter.Raise("command.insertion", drop);
        }
    }

    private void EventStarted(ActiveEventView current)
    {
        if (radio == null || current == null) return;
        string key = "event:" + current.Id + ":" + current.StartedAtMissionTime.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (key == lastEvent) return;
        lastEvent = key;
        string evt = current.IsSuper ? "command.superevent" : "command.event";
        string specific = evt + "." + current.Id;
        if (current.IsSuper && !radio.Director.Library.Events.ContainsKey(specific)) specific = "command.event." + current.Id;
        if (radio.Director.Library.Events.ContainsKey(specific)) evt = specific;
        radio.Raise(evt, radio.Station(ChatterNet.Command, "COMMAND"), key, ("title", current.Title));
    }

    private void InsertionLanded(int faction, float x, float z, int shell)
    {
        if (player == null || player.NetworkHQ == null || player.NetworkHQ.GetInstanceID() != faction || !float.IsFinite(x) || !float.IsFinite(z)) return;
        GlobalPosition at = player.GlobalPosition();
        if ((at.x - x) * (at.x - x) + (at.z - z) * (at.z - z) <= InsertionRange * InsertionRange) insertion = true;
    }

    private void SiegeEventRaised(UrbanSiegeEventKind kind, string zoneName, int remaining, FactionHQ defender)
    {
        if (radio == null || player == null || player.NetworkHQ == null) return;
        int idx = (int)kind;
        if (idx < 0 || idx >= siegeCooldowns.Length) return;
        if (radio.Now < siegeCooldowns[idx]) return;
        siegeCooldowns[idx] = radio.Now + 18f;

        string zone = string.IsNullOrEmpty(zoneName) ? "the sector" : zoneName.Replace("(Clone)", "").Trim();
        ChatterSpeaker speaker;
        string line;
        ChatterPriority prio = ChatterPriority.Status;
        bool ours = defender == player.NetworkHQ; // our own strongpoints: the same news is bad news
        switch (kind)
        {
            case UrbanSiegeEventKind.FloorHeld:
                speaker = radio.Station(ChatterNet.Command, "GROUND CONTROL");
                speaker.Character = "ground";
                line = ours
                    ? $"Enemy ground advance stalled at {zone}. {remaining} of our rooftop {(remaining == 1 ? "strongpoint holds" : "strongpoints hold")} the sector."
                    : $"Our ground advance is stalled at {zone}. {remaining} enemy rooftop {(remaining == 1 ? "strongpoint holds" : "strongpoints hold")} the sector.";
                prio = ChatterPriority.Tactical;
                break;
            case UrbanSiegeEventKind.StrongpointCollapsed:
                speaker = radio.Station(ChatterNet.Command, "COMMAND");
                line = ours
                    ? remaining > 0 ? $"We lost a strongpoint in {zone}. {remaining} of ours still standing." : $"Our last strongpoint in {zone} is down."
                    : remaining > 0
                        ? $"Good hit on {zone} strongpoint. {remaining} enemy {(remaining == 1 ? "strongpoint" : "strongpoints")} still standing."
                        : $"Last enemy strongpoint down in {zone}.";
                break;
            case UrbanSiegeEventKind.BreachStarted:
                speaker = radio.Station(ChatterNet.Command, ours ? "GROUND CONTROL" : "DROP LEAD");
                speaker.Character = ours ? "ground" : "paratrooper";
                line = ours ? $"Enemy assault team on our roof at {zone}." : $"Assault team on the roof at {zone}. Breaching enemy strongpoint.";
                prio = ChatterPriority.Tactical;
                break;
            case UrbanSiegeEventKind.BreachCleared:
                speaker = radio.Station(ChatterNet.Command, ours ? "GROUND CONTROL" : "DROP LEAD");
                speaker.Character = ours ? "ground" : "paratrooper";
                line = ours ? $"The enemy took our strongpoint in {zone}." : $"Enemy strongpoint in {zone} cleared intact.";
                break;
            case UrbanSiegeEventKind.StrongpointSurrendered:
                speaker = radio.Station(ChatterNet.Command, "GROUND CONTROL");
                speaker.Character = "ground";
                line = ours ? $"Our cut-off garrison in {zone} has surrendered." : $"Isolated enemy garrison in {zone} has surrendered to our armor.";
                break;
            case UrbanSiegeEventKind.CityCleared:
                speaker = radio.Station(ChatterNet.Command, "GROUND CONTROL");
                speaker.Character = "ground";
                line = ours ? $"All our strongpoints in {zone} are gone. The enemy can take it."
                    : $"All enemy strongpoints neutralized in {zone}. Sector open for capture.";
                prio = ChatterPriority.Tactical;
                break;
            default:
                return;
        }
        radio.Say(speaker, $"urban:{kind}:{zone}", line, prio);
    }
}
