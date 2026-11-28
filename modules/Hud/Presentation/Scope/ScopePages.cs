using BoscaliSummer.Modules.Hud.Domain;

namespace BoscaliSummer.Modules.Hud.Presentation
{
    internal static class ScopePages
    {
        public static ScopePageBase[] Create() => new ScopePageBase[CuePriority.PageCount]
        {
            new ThreatPage(), new ShotPage(), new MissileCamPage(), new ApproachPage(), new WingPage(),
            new StrikePage(), new DockPage(), new ObjectivePage(), new SystemsPage(), new CargoPage(),
        };
    }
}
