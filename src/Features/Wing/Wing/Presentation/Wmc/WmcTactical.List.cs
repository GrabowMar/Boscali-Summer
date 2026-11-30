using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;
using BoscaliSummer.Features.Wing.Networking;
using BoscaliSummer.Ui.Fui;

namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    internal sealed partial class WmcTactical
    {
        private const float FlashSeconds = 0.35f;

        private readonly List<uint> pickMembers = new List<uint>(WcSnapshot.MaxMembers);
        private float flashUntil;

        public WmcWingTable BuildBand(RectTransform root)
        {
            table = new WmcWingTable(root);
            table.ElementPicked = PickElement;
            table.RowPicked = PickRow;
            table.SummaryPicked = ToggleTable;
            table.SupplyPicked = OpenSupply;
            table.CallPicked = CallFromRoster;
            return table;
        }

        private void ToggleTable()
        {
            tableOpen[page] = !tableOpen[page];
            table.SetMode(true, !tableOpen[page]);
        }

        private void PickElement(int e)
        {
            if (last == null) return;
            pickMembers.Clear();
            for (int i = 0; i < last.Count; i++)
                if (last.Rows[i].Element == e) pickMembers.Add(last.Rows[i].Id);
            if (pickMembers.Count > 0) last.Selection.SelectElement(e, pickMembers);
            last.Rescope();
        }

        private void PickRow(int index, bool shift)
        {
            uint id = table.IdAt(index);
            if (last == null || id == 0u) return;
            if (shift) last.Selection.Toggle(id);
            else last.Selection.SelectOnly(id);

            last.Rescope();
        }

        private void FlashScope() => flashUntil = WmcMotion.Reduced ? 0f : Time.unscaledTime + FlashSeconds;

        private void OpenSupply() => WmcPanel.Instance?.Show(WmcTabs.Supply);
    }
}
