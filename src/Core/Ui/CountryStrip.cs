using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

// Mission briefing statistics for the local faction and its side in the strategic sector war.
internal static class CountryStrip
{
    public static void Mount(AvFlow page, int pageIndex)
    {
        var stats = new[]
        {
            new AvMetric(page.Content, MfdStrings.Faction.Funds),
            new AvMetric(page.Content, "Sectors"),
            new AvMetric(page.Content, "Supply"),
            new AvMetric(page.Content, "War pool"),
        };
        page.Row(stats);
        page.Ticker.Add(pageIndex, AvTickRate.Slow, () => Refresh(stats));
        Refresh(stats);
    }

    private static void Refresh(AvMetric[] t)
    {
        if (!GameAccess.TryGetLocalFaction(out FactionHQ own)) t[0].Set("--", MfdStrings.Faction.NoHq, 0f, AvState.Inert);
        else t[0].Set(UnitConverter.ValueReading(own.factionFunds), own.factionFunds < 0f ? MfdStrings.Faction.Owed : "", 0f, own.factionFunds < 0f ? AvState.Caution : AvState.Ready);

        byte side = WarState.Available ? WarState.LocalSide : (byte)0;
        if (side == 0)
        {
            for (int i = 1; i < t.Length; i++) t[i].Set("--", MfdStrings.Faction.Off, 0f, AvState.Inert);
            return;
        }

        int held = 0, total = 0, contested = 0;
        float supplySum = 0f;
        WarSnapshotView snap = WarState.Snapshot;
        if (snap.Sectors != null && snap.Sectors.Count > 0)
        {
            total = snap.Sectors.Count;
            for (int i = 0; i < total; i++)
            {
                WarSectorView s = snap.Sectors[i];
                if (s.Owner == side)
                {
                    held++;
                    supplySum += s.Supply01;
                }
                if (s.IsContested) contested++;
            }
            float share = total > 0 ? held / (float)total : 0f;
            t[1].Set(held + "/" + total, contested > 0 ? contested + " contested" : "Held", share,
                contested > 0 ? AvState.Caution : share >= 0.5f ? AvState.Ready : AvState.Info);
            float avgSup = held > 0 ? supplySum / held : 0f;
            t[2].Set(AvNum.Fixed(avgSup * 100f, 0) + "%", avgSup < 0.35f ? "Low" : "Nominal", avgSup,
                avgSup >= 0.6f ? AvState.Ready : avgSup >= 0.35f ? AvState.Caution : AvState.Danger);
        }
        else
        {
            int zHeld = 0, zTotal = snap.Zones != null ? snap.Zones.Count : 0;
            for (int i = 0; i < zTotal; i++) if (snap.Zones[i].Owner == side) zHeld++;
            float share = zTotal > 0 ? zHeld / (float)zTotal : 0f;
            t[1].Set(zHeld + "/" + zTotal, MfdStrings.Faction.Zones, share, share >= 0.5f ? AvState.Ready : AvState.Caution);
            t[2].Set("--", "", 0f, AvState.Inert);
        }

        if (WarState.TryGetPool(side, out WarPoolView pool))
        {
            t[3].Set("$" + AvNum.Fixed(pool.Balance, 0) + "M", "+" + AvNum.Fixed(pool.IncomePerMin, 0) + "M/m",
                pool.Balance > 0f ? 1f : 0f, pool.Balance > 0f ? AvState.Ready : AvState.Caution);
        }
        else
        {
            t[3].Set("--", "", 0f, AvState.Inert);
        }
    }
}
