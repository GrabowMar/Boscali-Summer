using System;
using UnityEngine;

namespace BoscaliSummer.Ui.Fui
{
    public sealed class AvList : AvPagedStack<AvRow>
    {
        public const int MaxPageSize = 64;

        public AvList(RectTransform parent, AvTicker ticker, int pageSize, Action<int, AvRow> binder)
            : base(parent, ticker, pageSize, 2f, NewRow, (item, row) => { binder?.Invoke(item, row); row.Restyle(); },
                "List", MaxPageSize, pagerLead: 2f, startHidden: false, trailingGap: true)
        {
        }

        public Action<int> RowClicked;

        private static AvRow NewRow(RectTransform parent, int slot)
        {
            AvRow row = null;
            row = new AvRow(parent, () => { var list = (AvList)row.Parent; list.RowClicked?.Invoke(list.Page * list.PageSize + slot); });
            return row;
        }

        public override void Restyle() { }
    }
}
