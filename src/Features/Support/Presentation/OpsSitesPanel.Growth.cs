using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Support.Domain;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Presentation;

internal sealed partial class OpsSitesPanel
{
    // The board previews an order. Only the detail row can dispatch a truck, through the same
    // order and validation path used by the four family tabs.
    private sealed class GrowthBoard : AvPart
    {
        private const float RowHeight = 29f, Gap = 4f;
        private static readonly string[] Lines = { "Core", "Space", "Cyber", "SOF", "Fires", "Skill" };
        private readonly TMP_Text[] icons = new TMP_Text[RowGroups], labels = new TMP_Text[RowGroups];
        private readonly Image[] tracks = new Image[RowGroups];
        private readonly AvControl[,] cells = new AvControl[RowGroups, Levels];
        private readonly AvState[,] states = new AvState[RowGroups, Levels];
        private readonly AvIcon[,] symbols = new AvIcon[RowGroups, Levels];
        private int selectedTab = TabFob, selectedLevel = 1;
        public readonly OpsBadgeRow Detail;
        public readonly AvControl Build, Pack;

        public GrowthBoard(RectTransform parent, OpsSitesPanel panel)
        {
            Rect = AvLay.Child(parent, "FOB development");
            for (int t = 0; t < RowGroups; t++)
            {
                tracks[t] = AvLay.Solid(Rect, "BranchTrack", Color.clear);
                AvIcon icon = t == TabSkill ? AvIcon.Pilot : TabIcon(t);
                icons[t] = AvIcons.Make(Rect, icon, 14f, AvInk.Dim);
                labels[t] = AvText.Make(Rect, "Line", AvTextRole.Head, Lines[t]);
                for (int i = 0; i < Levels; i++)
                {
                    int tab = t, level = i + 1;
                    var cell = cells[t, i] = AvControl.Make(Rect, new AvControl.Spec(ShortName(ModuleAt(tab, level)), () =>
                    {
                        selectedTab = tab;
                        selectedLevel = level;
                        panel.Refresh();
                    }, AvButtonStyle.Quiet, AvIcon.Lock));
                    cell.SingleLine();
                    if (tab != TabFob) AvTip.Set(cell.Rect, panel.ModuleRole(OpsDoctrine.Def(ModuleAt(tab, level))));
                    cell.SetLabelInsets(25f, 0f, 4f, 0f);
                }
            }
            Detail = new OpsBadgeRow(parent, leadingIcon: AvIcon.Building);
            Build = Detail.AddTrailing(new AvControl.Spec(MfdStrings.Operations.Build, () => panel.OnBuild(selectedTab, selectedLevel), AvButtonStyle.Primary, AvIcon.Truck));
            Pack = Detail.AddTrailing(new AvControl.Spec(MfdStrings.Operations.Pack, () => panel.OnPack(selectedTab, selectedLevel), AvButtonStyle.Quiet));
            Build.SingleLine();
            Pack.SingleLine();
        }

        private static string ShortName(OpsModule module) => module switch
        {
            OpsModule.CommandPost => "Command",
            OpsModule.LogisticsHub => "Logistics",
            OpsModule.FortifiedFob => "Fortify",
            OpsModule.GroundStation => "Uplink",
            OpsModule.TrackingArray => "Tracking",
            OpsModule.LaunchComplex => "Launch",
            OpsModule.EwDetachment => "EW team",
            OpsModule.FireDirection => "Direction",
            OpsModule.PrecisionCell => "Precision",
            _ => MixedTitle(OpsDoctrine.Def(module).Name),
        };

        public void Bind(OpsSitesPanel panel, in Ctx c, ref bool changed)
        {
            OpsBaseWire b = panel.ownBase;
            byte core = b != null ? b.BuiltLevels(panel.levelScratch) : (byte)0;
            int free = b != null ? OpsDoctrine.Slots(core, b.Authority) - b.Doctrine.Built : 0;
            panel.pathSection.SetCaption(b == null ? "" : free == 1 ? "1 FREE SLOT" :
                free > 0 ? free.ToString(CultureInfo.InvariantCulture) + " FREE SLOTS" : "FULL");
            for (int tab = 0; tab < RowGroups; tab++)
            {
                StyleBranch(tab);
                for (int i = 0; i < Levels; i++)
                {
                    OpsModule module = ModuleAt(tab, i + 1);
                    AvIcon symbol;
                    AvState state;
                    if (b != null && b.TryGetModule(module, out OpsModuleWire m))
                    {
                        (symbol, state) = m.State switch
                        {
                            OpsService.ModuleLost => (AvIcon.AlertTriangle, AvState.Danger),
                            OpsService.ModuleOut => (AvIcon.ArrowUpRight, AvState.Caution),
                            OpsService.ModuleEnRoute => (AvIcon.Truck, AvState.Caution),
                            _ when BlockedBy(b, OpsDoctrine.Def(module), out _) => (AvIcon.Clock, AvState.Caution),
                            _ => (AvIcon.Check, AvState.Ready),
                        };
                    }
                    else
                    {
                        bool allowed = b == null ? module == OpsModule.CommandPost && c.Side != 0
                            : !b.Moving && OpsDoctrine.CanBuild(core, panel.levelScratch, module, b.Authority, out _);
                        symbol = allowed ? AvIcon.Plus : AvIcon.Lock;
                        state = !allowed ? AvState.Inert : c.HasPool && c.Balance >= EffectiveCost(c.Side, OpsDoctrine.Def(module).Cost)
                            ? AvState.Info : AvState.Caution;
                    }
                    AvControl cell = cells[tab, i];
                    if (tab == TabFob) AvTip.Set(cell.Rect, panel.ModuleRole(OpsDoctrine.Def(module)));
                    if (symbols[tab, i] != symbol)
                    {
                        symbols[tab, i] = symbol;
                        cell.SetIcon(symbol);
                    }
                    // Locked modules remain available to preview, but recede into their branch.
                    cell.Flat = state == AvState.Inert;
                    states[tab, i] = state;
                    cell.Latched = selectedTab == tab && selectedLevel == i + 1;
                    cell.Accent = Accent(tab, i);
                }
            }
            panel.BindModule(selectedTab, selectedLevel, in c, ref changed, this);
        }

        public override float Measure(float width) => RowGroups * (RowHeight + Gap) - Gap;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float left = Mathf.Clamp(s.W * 0.19f, 76f, 88f);
            float w = AvFlowMath.ColumnWidth(s.W - left, Levels, Gap);
            for (int t = 0; t < RowGroups; t++)
            {
                float y = t * (RowHeight + Gap);
                AvBind.Place(tracks[t].rectTransform, left, y, s.W - left, RowHeight);
                AvLay.Place(icons[t].rectTransform, 4f, y + (RowHeight - 14f) * 0.5f, 14f, 14f);
                AvLay.Place(labels[t].rectTransform, 24f, y, left - 28f, RowHeight);
                for (int i = 0; i < Levels; i++)
                    AvLay.Place(cells[t, i].Rect, left + i * (w + Gap), y, w, RowHeight);
            }
        }

        private Color Accent(int tab, int i) => cells[tab, i].Latched ? AvInk.Select :
            states[tab, i] == AvState.Inert ? AvInk.Muted : AvInk.State(states[tab, i]);

        private void StyleBranch(int tab)
        {
            AvBind.Color(tracks[tab], AvStyleHost.FuiColor("surface-sunken", AvInk.Ground));
            AvBind.Color(labels[tab], tab == selectedTab ? AvInk.Select : AvInk.Ink);
            AvBind.Color(icons[tab], tab == selectedTab ? AvInk.Select : AvInk.Dim);
        }

        public override void Restyle()
        {
            for (int t = 0; t < RowGroups; t++)
            {
                StyleBranch(t);
                for (int i = 0; i < Levels; i++)
                {
                    cells[t, i].Accent = Accent(t, i);
                    cells[t, i].Restyle();
                }
            }
        }
    }

    private string BaseStatus(OpsBaseWire b, float now, out string value, out AvState state, out string caption)
    {
        float eta = OpsFobStatus.Remaining(fobStatus.LastEta, now);
        value = eta > 0f ? MfdStrings.Operations.EtaFormat(Clock(eta)) : MfdStrings.Operations.Arriving;
        state = AvState.Caution;
        switch (fobStatus.Phase)
        {
            case WarOpsBasePhase.Moving:
                caption = MfdStrings.Operations.Moving;
                return MfdStrings.Operations.PackedUpDrivingToNewGround;
            case WarOpsBasePhase.SettingUp:
                caption = MfdStrings.Operations.SettingUp;
                float next = OpsFobStatus.Remaining(fobStatus.FirstEta, now);
                return MfdStrings.Operations.SettingUpTrucks(MfdStrings.Operations.TrucksInbound(fobStatus.Inbound), next > 0f ? Clock(next) : null);
            case WarOpsBasePhase.Wrecked:
                value = caption = MfdStrings.Operations.Lost;
                state = AvState.Danger;
                return MfdStrings.Operations.EveryModuleLost;
        }

        int lost = b.Modules.Length - fobStatus.Standing - fobStatus.Inbound;
        string title = fobStatus.StandingCore > 0 ? MixedTitle(OpsDoctrine.Def(OpsDoctrine.Core(fobStatus.StandingCore)).Name) : MfdStrings.Operations.NoCore;
        string sub = title + " · " + fobStatus.Standing + " deployed";
        if (fobStatus.Inbound > 0) sub += " · " + MfdStrings.Operations.TrucksInbound(fobStatus.Inbound);
        if (lost > 0) sub += " · " + lost + " lost";
        caption = lost > 0 ? "REBUILD AVAILABLE" : fobStatus.Inbound > 0 ? MfdStrings.Operations.Inbound : MfdStrings.Operations.Online;
        state = lost > 0 ? AvState.Danger : fobStatus.Inbound > 0 ? AvState.Caution : AvState.Ready;
        if (fobStatus.Inbound == 0) value = lost > 0 ? MfdStrings.Operations.Lost : "L" + fobStatus.StandingCore;
        return sub;
    }

    private void BindFobFooter(in Ctx c)
    {
        if (!hasOwnBase)
        {
            float found = EffectiveCost(c.Side, OpsDoctrine.FoundCost);
            bool canFound = c.HasPool && c.Balance >= found;
            Console.Footer.Set(canFound ? MfdStrings.Operations.FooterNoFob
                : MfdStrings.Operations.NeedPoolToFound(Cost(found), Mathf.FloorToInt(c.Balance).ToString(CultureInfo.InvariantCulture) + "P"),
                canFound ? AvState.Info : AvState.Caution);
            return;
        }
        switch (fobStatus.Phase)
        {
            case WarOpsBasePhase.Moving: Console.Footer.Set(MfdStrings.Operations.FooterMoving, AvState.Caution); break;
            case WarOpsBasePhase.SettingUp: Console.Footer.Set(MfdStrings.Operations.FooterSettingUp, AvState.Caution); break;
            case WarOpsBasePhase.Wrecked: Console.Footer.Set(MfdStrings.Operations.EveryModuleLost, AvState.Danger); break;
            default: Console.Footer.Set("FOB operational", AvState.Ready); break;
        }
    }

    private string ModuleRole(in OpsModuleDef d)
    {
        if (d.IsSkill) return OpsSkillPerks.Describe(OpsSkillPerks.Grants(d.Module));
        if (d.IsCore)
        {
            string slots = OpsDoctrine.Slots(d.Level, Authority) + " slots";
            return d.Module switch
            {
                OpsModule.CommandPost => slots + " · establishes the base",
                OpsModule.LogisticsHub => slots + " · opens level 3 upgrades",
                _ => slots + " · perimeter gates and towers",
            };
        }
        string role = d.Role;
        var actions = OpsDefinitions.AllActions;
        for (int i = 0; i < actions.Count; i++)
        {
            OpsActionDef action = actions[i];
            if (!action.Enabled || action.Family != d.Family || action.MinTier != d.Level) continue;
            role += " · " + MixedTitle(action.Label);
        }
        if (d.Level == OpsDoctrine.MaxLevel) role += " · -25% mission cost";
        return role;
    }

    // A parked truck can be present without its ability if a lower tier has been lost or is still inbound.
    private static bool BlockedBy(OpsBaseWire b, in OpsModuleDef d, out string why)
    {
        int standing = d.IsCore ? b.Doctrine.Core : b.Doctrine.LevelOf(d.Branch);
        why = string.Empty;
        if (standing + 1 >= d.Level) return false;
        OpsModule missing = d.IsCore ? OpsDoctrine.Core(standing + 1) : OpsDoctrine.BranchModule(d.Branch, standing + 1);
        if (!b.TryGetModule(missing, out OpsModuleWire wire)) return false;
        why = (wire.State == OpsService.ModuleLost ? "Rebuild " : "Waiting for ") + MixedTitle(OpsDoctrine.Def(missing).Name);
        return true;
    }

    private void FocusModule(in OpsModuleWire m)
    {
        if (m.TruckId == 0u || !UnitRegistry.TryGetUnit(new PersistentID { Id = m.TruckId }, out Unit truck) || truck == null || truck.disabled)
        {
            FocusBase();
            return;
        }
        GlobalPosition pos = truck.GlobalPosition();
        AvUiSound.Play(CommandOverlayState.MapProjection.Focus(pos.x, pos.z) ? AvUiCue.Press : AvUiCue.Caution);
    }
}
