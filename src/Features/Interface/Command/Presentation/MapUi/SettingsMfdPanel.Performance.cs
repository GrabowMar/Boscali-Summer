using BoscaliSummer.Core.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi
{
    internal sealed partial class SettingsMfdPanel
    {
        private void BuildPerformancePage(AvFlow flow, int page)
        {
            if (clientSettings != null && clientSettings.Rows.Count > 0)
            {
                int[] fxTier = { (int)AvFxTier.Full, (int)AvFxTier.Lite, (int)AvFxTier.Off };
                flow.Section(AvIcon.Gauge, "PRESET", "ONE CLICK · ALSO SETS VISUALS, PANELS");
                var preset = flow.Add(AvSegmented.Strip(flow.Content, ClientPreset.Names,
                    () =>
                    {
                        for (int i = 0; i < fxTier.Length; i++)
                            if ((int)settings.AvionicsFxTier.Value == fxTier[i] &&
                                settings.AvionicsBlurBehind.Value == (i == 0) &&
                                clientSettings.MatchesPreset(i)) return i;
                        return -1;
                    },
                    i =>
                    {
                        BatchSave(() =>
                        {
                            clientSettings.ApplyPreset(i);
                            settings.AvionicsFxTier.Value = (AvFxTier)fxTier[i];
                            settings.AvionicsBlurBehind.Value = i == 0;
                        });
                        Echo("PRESET — " + ClientPreset.Names[i]);
                        Changed();
                    }));
                preset.Options[0].Help = "QUALITY: every Boscali visual on (wet ground, terrain detail, surface wakes, forest variety, ground vegetation, pilot reflection), HIGH clouds, game MSAA, full panel effects + frosted glass, no savings applied.";
                preset.Options[1].Help = "BALANCED: default profile. MEDIUM clouds, game MSAA, LITE panel effects, ADAPTIVE FX and invisible far-unit savings on; heaviest optional passes off.";
                preset.Options[2].Help = "FAST: faster than the unmodded game. Volumetric clouds, optional visuals & post-FX off, no MSAA, no sun shadows, LOD/detail cap, panel effects off, units past 8 km not drawn. Native resolution preserved.";
                flow.Ticker.Add(page, AvTickRate.Slow, preset.Refresh);
                BuildBoardRows(flow, page, CPerf);
            }

            flow.Section(AvIcon.Map2, "MAP GRID", "CPU");
            var grid = flow.Add(new SetRingRow(flow.Content));
            EntryRing(flow, grid, page, "SECTOR REFRESH", settings.GridRefreshInterval, .2f, 2f, .1f, v => AvNum.Seconds(v, 1),
                "How often the map's sector grid updates. Longer intervals reduce CPU work. Default: 0.75 s.");

            BuildMaintenance(flow, page);
        }
    }
}
