using System;
using System.Runtime.CompilerServices;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Spooktober.Presentation
{
    internal sealed class SpookSetExtras : ISetExtras
    {
        private readonly Func<bool> kaijuAvailable;

        private readonly ConditionalWeakTable<AvConsole, SpookConsole> consoles = new ConditionalWeakTable<AvConsole, SpookConsole>();

        public SpookSetExtras(Func<bool> kaijuAvailable)
        {
            this.kaijuAvailable = kaijuAvailable ?? (() => true);
        }

        public string ExtraTabLabel => "SPOOKTOBER";
        public string ExtraTabTitle => "MISC · SPOOKTOBER";

        public void BuildExtraPage(int page, AvFlow flow, AvConsole console) =>
            SpookMenuPage.Build(page, flow, console, consoles.GetValue(console, c => new SpookConsole(c)), kaijuAvailable);
    }
}
