namespace BoscaliSummer.Core.Ui;

internal static class TabHelp
{
    public static void Apply(AvTabBar bar, params string[] hints)
    {
        if (bar == null || hints == null) return;
        AvControl[] tabs = bar.Rect.GetComponentsInChildren<AvControl>(true);
        for (int i = 0; i < tabs.Length && i < hints.Length; i++)
            if (hints[i] != null) tabs[i].Help = hints[i];
    }
}
