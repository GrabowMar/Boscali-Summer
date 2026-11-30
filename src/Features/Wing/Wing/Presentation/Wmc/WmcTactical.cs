using UnityEngine;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;
using BoscaliSummer.Features.Wing.Runtime;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;
namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    // The ORDERS tab, and the owner of the flight strip that sits above every tab.
    internal sealed partial class WmcTactical : IWmcPage
    {
        private WmcWingTable table;
        private AvFlow flow;
        private int page;
        private WmcContext last;
        private bool relayout;
        private readonly bool[] tableOpen = { true, false, false, false, false };

        public WmcWingTable Table => table;

        public string Hint => last != null && last.Client ? "Orders are host only for now."
            : last == null || last.Count == 0 ? ""
            : "SCOPE picks who: ALL, an element, or a flight-list row (shift adds). A profile sets how they fight.";

        public string Alert => alertText;

        public void Build(AvFlow pageFlow, AvTicker pageTicker, int index)
        {
            flow = pageFlow;
            BuildOrders(flow);
        }

        public void Shown(WmcContext c)
        {
        }

        // Runs on every tab: the strip shows the wing whatever page is open.
        public void RefreshBand(WmcContext c, int shownPage)
        {
            last = c;
            page = Mathf.Clamp(shownPage, 0, tableOpen.Length - 1);
            LaunchRequest draft = default;
            if (page == WmcTabs.Orders || c.Count == 0)
                callBlocker = c.CanOrder ? OrderExecutor.CallBlocker(c.Wing, out draft) : WmcPostureActions.Cannot(c);

            RefreshAlertList(c);
            table.FlashUntil = flashUntil;
            table.SeatsAllowed = table.ScopeAllowed = page != WmcTabs.Supply;
            table.SetMode(c.Count > 0, !tableOpen[page]);
            if (c.Count == 0) table.SetCallAvailability(c, callBlocker, draft);
            table.Refresh(c, AlertWord(out AvState alertAs), alertAs);
        }

        public void Refresh(WmcContext c)
        {
            last = c;
            RefreshOrders(c);
            if (!relayout) return;
            relayout = false;
            flow.RequestRelayout();
        }
    }
}
