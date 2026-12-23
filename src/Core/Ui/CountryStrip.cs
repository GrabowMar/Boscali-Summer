using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

// Mission briefing statistics for the local faction and its side in the theater war.
internal static class CountryStrip
{
    public static void Mount(AvFlow page, int pageIndex)
    {
        var stats = new[]
        {
            new AvMetric(page.Content, MfdStrings.Faction.Funds), new AvMetric(page.Content, MfdStrings.Faction.Morale),
            new AvMetric(page.Content, MfdStrings.Theater.DoctrineUpper), new AvMetric(page.Content, MfdStrings.Faction.TerritoryUpper)
        };
        page.Row(stats);
        page.Ticker.Add(pageIndex, AvTickRate.Slow, () => Refresh(stats));
        Refresh(stats);
    }

    private static void Refresh(AvMetric[] t)
    {
        if (!GameAccess.TryGetLocalFaction(out FactionHQ own)) t[0].Set("—", MfdStrings.Faction.NoHq, 0f, AvState.Inert);
        else t[0].Set(UnitConverter.ValueReading(own.factionFunds), own.factionFunds < 0f ? MfdStrings.Faction.Owed : "", 0f, own.factionFunds < 0f ? AvState.Caution : AvState.Ready);

        byte side = WarState.Available ? WarState.LocalSide : (byte)0;
        if (side == 0)
        {
            for (int i = 1; i < t.Length; i++) t[i].Set("—", MfdStrings.Faction.Off, 0f, AvState.Inert);
            return;
        }

        float morale = WarState.GetMorale(side);
        t[1].Set(AvNum.Fixed(morale, 0), morale >= 80f ? MfdStrings.Faction.Mobilized : morale >= 50f ? MfdStrings.Faction.Steady :
            morale >= 25f ? MfdStrings.Faction.Weary : MfdStrings.Faction.Crisis,
            morale / 100f, morale >= 50f ? AvState.Ready : morale >= 25f ? AvState.Caution : AvState.Danger);

        WarDoctrine doc = WarState.GetDoctrine(side);
        t[2].Set(doc switch
        {
            WarDoctrine.TotalWar => MfdStrings.Faction.TotalWar,
            WarDoctrine.Fortress => MfdStrings.Faction.Fortress,
            WarDoctrine.ShadowWar => MfdStrings.Faction.ShadowWar,
            _ => MfdStrings.Faction.None,
        }, "", doc == WarDoctrine.None ? 0f : 1f, doc == WarDoctrine.None ? AvState.Inert : AvState.Info);

        int held = 0, total = 0;
        WarSnapshotView snap = WarState.Snapshot;
        if (snap.Zones != null)
        {
            total = snap.Zones.Count;
            for (int i = 0; i < total; i++) if (snap.Zones[i].Owner == side) held++;
        }
        float share = total > 0 ? held / (float)total : 0f;
        t[3].Set(held + "/" + total, MfdStrings.Faction.Zones, share, share >= 0.5f ? AvState.Ready : AvState.Caution);
    }
}
