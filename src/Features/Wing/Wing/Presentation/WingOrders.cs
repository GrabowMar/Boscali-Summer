using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Runtime;
namespace BoscaliSummer.Features.Wing.Presentation
{
    internal static class WingOrders
    {
        public static OrderResult Run(WingOrder o)
        {
            OrderResult r = OrderExecutor.Execute(o);
            WingAcks.Push(o, r);
            string text = r.Accepted ? r.Ack : r.Reason;
            if (!string.IsNullOrEmpty(text)) WingToast.Show(text);
            if (r.Accepted && o.Source == OrderSource.Player) WingSortieOrders.OnPlayerOrder(o);
            return r;
        }
    }
}
