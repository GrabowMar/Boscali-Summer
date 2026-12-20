using BoscaliSummer.Core.Ai.Chatter;

namespace BoscaliSummer.Features.Radio.Runtime;

internal sealed class CommandNet
{
    private const float InsertionRange = 20000f;

    private int operationId;
    private TheaterPhase operationPhase;
    private bool operationBaseline, insertion;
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
        operationId = 0;
        operationPhase = TheaterPhase.Awaiting;
        operationBaseline = insertion = false;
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
        TheaterState.IWarView theater = TheaterState.War;
        if (theater != null && theater.Available && theater.IsFresh)
        {
            TheaterOperationView operation = theater.ActiveOperation;
            if (operationBaseline && operation != null && (operation.Id != operationId || operation.Phase != operationPhase))
                chatter.Raise("command.operation", chatter.Station(ChatterNet.Command, "COMMAND"), "operation:" + operation.Id + ":" + operation.Phase,
                    ("name", operation.Name), ("phase", TheaterWords.Phase(operation.Phase, operation.PhaseNote)));
            operationId = operation?.Id ?? 0;
            operationPhase = operation?.Phase ?? TheaterPhase.Awaiting;
            operationBaseline = true;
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

    private void SiegeEventRaised(UrbanSiegeEventKind kind, string zoneName, int remaining)
    {
        if (radio == null || player == null) return;
        int idx = (int)kind;
        if (idx < 0 || idx >= siegeCooldowns.Length) return;
        if (radio.Now < siegeCooldowns[idx]) return;
        siegeCooldowns[idx] = radio.Now + 18f;

        string zone = string.IsNullOrEmpty(zoneName) ? "the sector" : zoneName.Replace("(Clone)", "").Trim();
        ChatterSpeaker speaker;
        string line;
        ChatterPriority prio = ChatterPriority.Status;
        switch (kind)
        {
            case UrbanSiegeEventKind.FloorHeld:
                speaker = radio.Station(ChatterNet.Command, "GROUND CONTROL");
                speaker.Character = "ground";
                line = $"Ground advance stalled at {zone}. {remaining} enemy rooftop {(remaining == 1 ? "strongpoint holds" : "strongpoints hold")} the sector.";
                prio = ChatterPriority.Tactical;
                break;
            case UrbanSiegeEventKind.StrongpointCollapsed:
                speaker = radio.Station(ChatterNet.Command, "COMMAND");
                line = remaining > 0
                    ? $"Good hit on {zone} strongpoint. {remaining} {(remaining == 1 ? "strongpoint" : "strongpoints")} still standing."
                    : $"Last strongpoint down in {zone}.";
                break;
            case UrbanSiegeEventKind.BreachStarted:
                speaker = radio.Station(ChatterNet.Command, "DROP LEAD");
                speaker.Character = "paratrooper";
                line = $"Assault team on the roof at {zone}. Breaching enemy strongpoint.";
                prio = ChatterPriority.Tactical;
                break;
            case UrbanSiegeEventKind.BreachCleared:
                speaker = radio.Station(ChatterNet.Command, "DROP LEAD");
                speaker.Character = "paratrooper";
                line = $"Strongpoint in {zone} cleared intact.";
                break;
            case UrbanSiegeEventKind.StrongpointSurrendered:
                speaker = radio.Station(ChatterNet.Command, "GROUND CONTROL");
                speaker.Character = "ground";
                line = $"Isolated garrison in {zone} has surrendered to advancing armor.";
                break;
            case UrbanSiegeEventKind.CityCleared:
                speaker = radio.Station(ChatterNet.Command, "GROUND CONTROL");
                speaker.Character = "ground";
                line = $"All urban strongpoints neutralized in {zone}. Sector open for capture.";
                prio = ChatterPriority.Tactical;
                break;
            default:
                return;
        }
        radio.Say(speaker, $"urban:{kind}:{zone}", line, prio);
    }
}
