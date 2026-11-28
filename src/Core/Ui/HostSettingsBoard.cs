using System.Collections.Generic;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Core.Ui
{
    internal sealed class HostSettingsBoard
    {
        private readonly List<IHostSettingsView> views = new List<IHostSettingsView>();

        public IReadOnlyList<IHostSettingsView> Views => views;

        public void Add(IHostSettingsView view)
        {
            if (view == null || views.Contains(view)) return;
            views.Add(view);
        }

        public void Remove(IHostSettingsView view)
        {
            if (view != null) views.Remove(view);
        }
    }
}
