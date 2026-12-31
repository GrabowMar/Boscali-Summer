using BoscaliSummer.Core.Ai.Chatter;

namespace BoscaliSummer.Features.Radio.Runtime;

/// <summary>
/// Turns theatre news into command radio calls: friendly paratroopers landing near the player, and rooftop strongpoints
/// holding, falling or breached.
/// </summary>
internal sealed class CommandNet
{
    private const float InsertionRange = 20000f;

    private bool insertion;
    private TheaterState.IAirAssaultHandler assault;
    private TheaterState.IUrbanSiegeHandler urbanSiege;
    private ChatterService radio;
    private Aircraft player;
    // In UrbanSiegeEventKind order; "ours" is appended when the strongpoints are our own.
    private static readonly string[] SiegeEvents =
    {
        "command.siege.held", "command.siege.collapsed", "command.siege.breach",
        "command.siege.cleared", "command.siege.surrendered", "command.siege.open",
    };
    private readonly float[] siegeCooldowns = new float[SiegeEvents.Length];

    public void Reset()
    {
        if (assault != null) assault.Landed -= InsertionLanded;
        if (urbanSiege != null) urbanSiege.OnSiegeEvent -= SiegeEventRaised;
        radio = null;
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
        bool ours = defender == player.NetworkHQ; // our own strongpoints: the same news is bad news
        bool assault = !ours && (kind == UrbanSiegeEventKind.BreachStarted || kind == UrbanSiegeEventKind.BreachCleared);
        ChatterSpeaker speaker = radio.Station(ChatterNet.Command, assault ? "DROP LEAD" : "GROUND CONTROL");
        speaker.Character = assault ? "paratrooper" : "ground";
        radio.Raise(SiegeEvents[idx] + (ours ? "ours" : ""), speaker, $"urban:{kind}:{zone}",
            ("zone", zone), ("n", remaining.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }
}
