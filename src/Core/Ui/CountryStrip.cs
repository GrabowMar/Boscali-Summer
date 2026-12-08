using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

// MSN header metrics: the local faction's funds and where its side stands in the theater war.
internal static class CountryStrip
{
    public static AvMetric[] Mount(AvConsole console)
    {
        AvMetric[] t = console.Metrics("FUNDS", "MORALE", "DOCTRINE", "TERRITORY");
        AvHelpTip.Attach(t[0].Rect.gameObject, "Your faction's funds. Waves, convoys and support are paid from them; FAC ECONOMY breaks them down.");
        AvHelpTip.Attach(t[1].Rect.gameObject, "Home-front morale, 0-100. Captures and won contracts raise it, losses drain it; under 50 contracts pay less. More on FAC POLITICS.");
        AvHelpTip.Attach(t[2].Rect.gameObject, "The theater doctrine in force. It is enacted on THEATER › CHAIN OF COMMAND.");
        AvHelpTip.Attach(t[3].Rect.gameObject, "Theater zones your side holds, out of every zone on the map.");
        console.Ticker.Add(-1, AvTickRate.Slow, () => Refresh(t));
        Refresh(t);
        return t;
    }

    private static void Refresh(AvMetric[] t)
    {
        if (!GameAccess.TryGetLocalFaction(out FactionHQ own)) t[0].Set("—", "NO HQ", 0f, AvState.Inert);
        else t[0].Set(AvNum.Money(own.factionFunds), own.factionFunds < 0f ? "OWED" : "", 0f, own.factionFunds < 0f ? AvState.Caution : AvState.Ready);

        byte side = WarState.Available ? WarState.LocalSide : (byte)0;
        if (side == 0)
        {
            for (int i = 1; i < t.Length; i++) t[i].Set("—", "OFF", 0f, AvState.Inert);
            return;
        }

        float morale = WarState.GetMorale(side);
        t[1].Set(AvNum.Fixed(morale, 0), morale >= 80f ? "MOBILIZED" : morale >= 50f ? "STEADY" : morale >= 25f ? "WEARY" : "CRISIS",
            morale / 100f, morale >= 50f ? AvState.Ready : morale >= 25f ? AvState.Caution : AvState.Danger);

        WarDoctrine doc = WarState.GetDoctrine(side);
        t[2].Set(doc switch
        {
            WarDoctrine.TotalWar => "TOTAL WAR",
            WarDoctrine.Fortress => "FORTRESS",
            WarDoctrine.ShadowWar => "SHADOW WAR",
            _ => "NONE",
        }, "", doc == WarDoctrine.None ? 0f : 1f, doc == WarDoctrine.None ? AvState.Inert : AvState.Info);

        int held = 0, total = 0;
        WarSnapshotView snap = WarState.Snapshot;
        if (snap.Zones != null)
        {
            total = snap.Zones.Count;
            for (int i = 0; i < total; i++) if (snap.Zones[i].Owner == side) held++;
        }
        float share = total > 0 ? held / (float)total : 0f;
        t[3].Set(held + "/" + total, "ZONES", share, share >= 0.5f ? AvState.Ready : AvState.Caution);
    }
}
