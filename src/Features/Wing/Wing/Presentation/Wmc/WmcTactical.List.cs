using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Chatter;
using BoscaliSummer.Features.Wing.Domain.Combat;
using BoscaliSummer.Features.Wing.Domain.Diagnostics;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Flight;
using BoscaliSummer.Features.Wing.Domain.Formation;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Domain.Personnel;
using BoscaliSummer.Features.Wing.Domain.Plans;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;
using BoscaliSummer.Features.Wing.Networking;
using BoscaliSummer.Features.Wing.Runtime;
using BoscaliSummer.Features.Wing.Runtime.Chatter;
using BoscaliSummer.Features.Wing.Runtime.Personnel;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    internal sealed partial class WmcTactical
    {
        private const float FlashSeconds = 0.35f;

        private readonly List<uint> pickMembers = new List<uint>(WcSnapshot.MaxMembers);
        private float flashUntil;

        private void BuildTable(AvFlow f)
        {
            table = f.Add(new WmcWingTable(f.Content));
            table.AllPicked = PickAll;
            table.ElementPicked = PickElement;
            table.RowPicked = PickRow;
            table.SummaryPicked = ToggleTable;
            table.SupplyPicked = OpenSupply;
            table.CallPicked = CallFromRoster;
        }

        private void ToggleTable()
        {
            tableOpen[sub] = !tableOpen[sub];
            table.SetMode(true, !tableOpen[sub]);
            if (last != null) Refresh(last);
            flow.RequestRelayout();
        }

        private void PickAll()
        {
            if (last == null) return;
            last.Selection.Clear();
            last.Rescope();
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
