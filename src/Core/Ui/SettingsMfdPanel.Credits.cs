using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

internal sealed partial class SettingsMfdPanel
{
    private void BuildCreditsPage(AvFlow flow, int page)
    {
        _ = page;
        flow.Section(AvIcon.Heart, MfdStrings.Credits.BannerTitle, MfdStrings.SettingsUi.ModVersionCaption(Plugin.PluginVersion));
        flow.Add(new AvNote(flow.Content, AvTextRole.ProseSmall, emphasize: true))
            .Set(MfdStrings.Credits.Intro);

        AddCreditSection(flow, AvIcon.Star, MfdStrings.Credits.SectionTeam, MfdStrings.Credits.TeamAndThanks);
        AddCreditSection(flow, AvIcon.Terminal, MfdStrings.Credits.SectionCode, MfdStrings.Credits.ContributedCode);
        AddCreditSection(flow, AvIcon.Bolt, MfdStrings.Credits.SectionInspirations, MfdStrings.Credits.Inspirations);
        AddCreditSection(flow, AvIcon.Music, MfdStrings.Credits.SectionAssets, MfdStrings.Credits.AssetsAndAudio);

        flow.Section(AvIcon.Shield, MfdStrings.Credits.SectionLicence);
        flow.Add(new AvNote(flow.Content, AvTextRole.ProseSmall)).Set(MfdStrings.Credits.LicenceBody);
        flow.Add(new AvNote(flow.Content, AvTextRole.ProseSmall)).Set(MfdStrings.Credits.DisclaimerBody);
    }

    private static void AddCreditSection(AvFlow flow, AvIcon icon, string title, MfdStrings.Credits.CreditEntry[] entries)
    {
        AvSection head = flow.Section(icon, title, MfdStrings.Credits.EntriesCount(entries.Length));
        var rows = new AvRow[entries.Length];
        for (int i = 0; i < entries.Length; i++)
        {
            MfdStrings.Credits.CreditEntry entry = entries[i];
            AvRow row = flow.Add(new AvRow(flow.Content) { Dense = true });
            row.Set(entry.Name, entry.Detail, entry.Tag, entry.Highlight ? AvState.Ready : AvState.Info);
            rows[i] = row;
        }
        head.SetCollapsible(false, collapsed =>
        {
            for (int i = 0; i < rows.Length; i++) rows[i].SetShown(!collapsed);
            flow.RequestRelayout();
        });
    }
}
