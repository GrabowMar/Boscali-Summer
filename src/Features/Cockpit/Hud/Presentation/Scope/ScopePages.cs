using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;
using BoscaliSummer.Features.Hud.Presentation.Scope.Pages;

namespace BoscaliSummer.Features.Hud.Presentation.Scope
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
