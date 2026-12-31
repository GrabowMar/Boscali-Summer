using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Support.Domain;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Presentation;

/// <summary>
/// The part of the OPS page that draws the FOB tab: base plan and status, the board for building, rebuilding and packing
/// modules, and the strip of inbound trucks with arrival times.
/// </summary>
internal sealed partial class OpsSitesPanel
{
    /// <summary>
    /// Live top-down vector schematic of the player's open truck-laager FOB: dispersed cluster pads,
    /// branching dirt lanes from rear staging, localized field-work seats (red when damaged),
    /// live defense hides, module nodes colored by state, and selection bracket.
    /// </summary>
    private sealed class FobCompoundDiagram : AvPart
    {
        private readonly AvFrame frame;
        private readonly AvVector vector;
        private readonly TMP_Text headerTag, frontTag, footerTag;
        private readonly List<OpsPlot> plotScratch = new List<OpsPlot>(20);
        private readonly List<OpsWorkSlot> workScratch = new List<OpsWorkSlot>(OpsBaseLayout.WorkSlotCount);
        private readonly List<OpsDefenseSlot> defScratch = new List<OpsDefenseSlot>(16);
        private readonly List<(float X, float Z)> laneScratch = new List<(float X, float Z)>(8);
        private OpsBaseWire currentBase;
        private OpsModule selectedModule;
        private bool hover;
        private AvSlot lastSlot;
        private int lastSig;
        private bool hasSig;

        public FobCompoundDiagram(RectTransform parent, Action onClick)
        {
            Rect = AvLay.Child(parent, "FobCompoundDiagram");
            frame = AvFrame.Add(Rect, "Frame", default);
            frame.Radius = 0f;
            frame.Stroke = 0f;
            frame.Bracket = 0f;
            AvLay.Fill(frame.rectTransform);

            vector = AvVector.Create(Rect, "Schematic", 512);

            headerTag = AvText.Make(Rect, "Header", AvTextRole.Label, MfdStrings.OpsPanel.DiagramLayout, TextAlignmentOptions.TopLeft);
            headerTag.raycastTarget = false;
            AvText.Fit(headerTag, false);

            frontTag = AvText.Make(Rect, "Front", AvTextRole.Label, "▲", TextAlignmentOptions.Top);
            frontTag.raycastTarget = false;
            AvText.Fit(frontTag, false);

            footerTag = AvText.Make(Rect, "Footer", AvTextRole.Label, MfdStrings.OpsPanel.DiagramCamp, TextAlignmentOptions.BottomRight);
            footerTag.raycastTarget = false;
            AvText.Fit(footerTag, false);

            if (onClick != null)
            {
                AvHit hit = AvHit.On(frame);
                hit.Hover = h => { hover = h; Restyle(); };
                hit.Click = _ => onClick();
            }
            AvTip.Set(Rect, MfdStrings.OpsPanel.DiagramTip);
            Restyle();
        }

        public void Bind(OpsBaseWire b, OpsModule selected)
        {
            currentBase = b;
            selectedModule = selected;
            if (b == null)
            {
                AvText.Set(headerTag, MfdStrings.OpsPanel.DiagramPlan);
                AvText.Set(footerTag, MfdStrings.OpsPanel.DiagramCamp);
            }
            else
            {
                AvText.Set(headerTag, MfdStrings.OpsPanel.TierTag(b.Doctrine.Core));
                AvText.Set(footerTag, MfdStrings.OpsPanel.ModCount(b.Modules.Length.ToString(CultureInfo.InvariantCulture)));
            }
            Redraw(force: false);
        }

        public override float Measure(float width) => Mathf.Clamp(width, 96f, 118f);

        public override void Place(AvSlot s)
        {
            base.Place(s);
            lastSlot = s;
            AvLay.Place(headerTag.rectTransform, 5f, 3f, s.W * 0.45f, 14f);
            AvLay.Place(frontTag.rectTransform, s.W * 0.35f, 2f, s.W * 0.30f, 14f);
            AvLay.Place(footerTag.rectTransform, s.W * 0.35f, s.H - 16f, s.W * 0.60f - 5f, 14f);
            Redraw(force: false);
        }

        public override void Restyle()
        {
            frame.Paint(hover ? AvInk.Raised.WithAlpha(.45f) : Color.clear, Color.clear);
            headerTag.color = AvInk.Dim;
            frontTag.color = currentBase != null ? AvInk.Select : AvInk.Dim;
            footerTag.color = AvInk.Dim;
            Redraw(force: true);
        }

        private int ComputeSignature()
        {
            unchecked
            {
                int h = 17;
                h = h * 31 + (int)selectedModule;
                h = h * 31 + Mathf.RoundToInt(lastSlot.W * 10f);
                h = h * 31 + Mathf.RoundToInt(lastSlot.H * 10f);
                if (currentBase == null) return h;
                h = h * 31 + currentBase.Id;
                h = h * 31 + currentBase.Seed;
                h = h * 31 + (currentBase.Moving ? 1 : 0);
                h = h * 31 + currentBase.Doctrine.Core;
                h = h * 31 + currentBase.Doctrine.Fortify * 7;
                h = h * 31 + currentBase.Doctrine.Security * 19;
                h = h * 31 + currentBase.BreachedMask;
                h = h * 31 + currentBase.DefendersAlive;
                h = h * 31 + currentBase.DefendersTotal * 37;
                if (currentBase.Modules != null)
                {
                    h = h * 31 + currentBase.Modules.Length;
                    for (int i = 0; i < currentBase.Modules.Length; i++)
                    {
                        OpsModuleWire m = currentBase.Modules[i];
                        h = h * 31 + m.Module * 3 + m.State;
                        h = h * 31 + Mathf.RoundToInt(m.PlotX * 4f);
                        h = h * 31 + Mathf.RoundToInt(m.PlotZ * 4f);
                    }
                }
                return h;
            }
        }

        private void Redraw(bool force)
        {
            if (vector == null || vector.Buffer == null || lastSlot.W < 24f || lastSlot.H < 24f) return;
            int sig = ComputeSignature();
            if (!force && hasSig && sig == lastSig) return;
            hasSig = true;
            lastSig = sig;
            AvQuadBuffer buf = vector.Buffer;
            buf.Clear();

            float w = lastSlot.W, h = lastSlot.H;
            float cx = w * 0.5f, cy = h * 0.5f;
            float availR = Mathf.Min(w, h) * 0.40f;

            Rgba laneCol = AvInk.Hairline.WithAlpha(0.65f).ToRgba();
            Rgba dimCol = AvInk.Dim.WithAlpha(0.65f).ToRgba();
            Rgba readyCol = AvInk.State(AvState.Ready).ToRgba();
            Rgba infoCol = AvInk.State(AvState.Info).ToRgba();
            Rgba cautionCol = AvInk.State(AvState.Caution).ToRgba();
            Rgba dangerCol = AvInk.State(AvState.Danger).ToRgba();
            Rgba selCol = AvInk.Select.ToRgba();

            plotScratch.Clear();
            byte fort = 0, sec = 0;
            int seed = 0;
            if (currentBase != null && currentBase.Modules != null)
            {
                for (int i = 0; i < currentBase.Modules.Length; i++) plotScratch.Add(currentBase.Modules[i].Plot);
                fort = currentBase.Doctrine.Fortify;
                sec = currentBase.Doctrine.Security;
                seed = currentBase.Seed;
            }
            else
            {
                plotScratch.Add(new OpsPlot(OpsModule.CommandPost, 0, 1, OpsBaseLayout.HubTruckX, OpsBaseLayout.HubTruckZ, 0f));
            }

            OpsBaseLayout.Bounds(plotScratch, out float xl, out float xr, out float zr, out float zf);
            float maxExtent = Mathf.Max(50f, Mathf.Max(Mathf.Abs(xl), Mathf.Abs(xr)), Mathf.Max(Mathf.Abs(zr), Mathf.Abs(zf)));
            float scale = availR / (maxExtent + 8f);

            // Outer Security air-defense umbrella hint (subtle dashed ring, never a physical wall).
            if (sec > 0)
            {
                Rgba secRing = (sec >= 3 ? readyCol : infoCol).WithAlpha(0.28f + 0.12f * sec);
                AvStrokes.DashedRing(buf, cx, cy, availR * 0.96f, 28, 0.50f, 0.9f, secRing);
            }

            // Rear staging / front exit central dirt-track spine and each pad's own lane in from the rear.
            float rearY = cy + Mathf.Max(OpsBaseLayout.RearStageZ * 0.65f, -maxExtent - 4f) * scale;
            float frontY = cy + Mathf.Min(OpsBaseLayout.FrontExitZ * 0.65f, maxExtent + 4f) * scale;
            AvStrokes.DashedLine(buf, cx, rearY, cx, frontY, 3.0f, 2.5f, 1.0f, laneCol);
            for (int i = 0; i < plotScratch.Count; i++)
            {
                OpsPlot p = plotScratch[i];
                if (p.Ring == 0) continue;
                OpsBaseLayout.InboundWaypoints(plotScratch, in p, laneScratch);
                if (laneScratch.Count >= 3)
                {
                    float ax = cx + laneScratch[1].X * scale, ay = cy + laneScratch[1].Z * scale;
                    float tx = cx + laneScratch[0].X * scale, ty = Mathf.Min(ay, Mathf.Max(rearY, cy + laneScratch[0].Z * scale));
                    float px = cx + laneScratch[2].X * scale, py = cy + laneScratch[2].Z * scale;
                    AvStrokes.Line(buf, tx, ty, ax, ay, 0.9f, laneCol);
                    AvStrokes.Line(buf, ax, ay, px, py, 0.9f, laneCol);
                }
            }

            // Localized field-work seats (0..11, never a closed wall); damaged bits render in danger red.
            if (currentBase != null && fort > 0)
            {
                workScratch.Clear();
                OpsBaseLayout.WorkSlots(plotScratch, fort, sec, seed, workScratch);
                for (int i = 0; i < workScratch.Count; i++)
                {
                    OpsWorkSlot ws = workScratch[i];
                    float wx = cx + ws.X * scale, wy = cy + ws.Z * scale;
                    bool damaged = ws.SlotId >= 0 && ws.SlotId < OpsBaseLayout.WorkSlotCount && ((currentBase.BreachedMask >> ws.SlotId) & 1) != 0;
                    Rgba wCol = damaged ? dangerCol : ws.SlotId >= 8 ? readyCol : infoCol.WithAlpha(0.90f);
                    float r = damaged ? 2.5f : 1.9f;
                    if (damaged)
                    {
                        AvStrokes.Line(buf, wx - r, wy - r, wx + r, wy + r, 1.2f, wCol);
                        AvStrokes.Line(buf, wx - r, wy + r, wx + r, wy - r, 1.2f, wCol);
                    }
                    else
                    {
                        AvStrokes.Line(buf, wx - r, wy, wx + r, wy, 1.5f, wCol);
                    }
                }
            }

            // Live dispersed defense hide pips (emplacements + mobile escorts).
            if (currentBase != null && (fort > 0 || sec > 0))
            {
                defScratch.Clear();
                OpsBaseLayout.DefenseSlots(plotScratch, fort, sec, defScratch);
                int aliveCount = currentBase.DefendersAlive;
                for (int i = 0; i < defScratch.Count; i++)
                {
                    OpsDefenseSlot ds = defScratch[i];
                    float dx = cx + ds.X * scale, dy = cy + ds.Z * scale;
                    bool alive = currentBase.DefendersTotal == 0 || i < aliveCount;
                    Rgba dCol = !alive ? dangerCol : ds.IsBuilding ? readyCol : infoCol;
                    AvStrokes.Diamond(buf, dx, dy, ds.IsBuilding ? 2.0f : 2.6f, 1.1f, dCol);
                }
            }

            // Central Command Post hub marker.
            Rgba hubCol = currentBase == null ? dimCol : currentBase.Moving ? cautionCol : readyCol;
            AvStrokes.Diamond(buf, cx + OpsBaseLayout.HubTruckX * scale, cy + OpsBaseLayout.HubTruckZ * scale, 3.8f, 1.3f, hubCol);

            // Plot every module truck at its dispersed laager pad.
            bool selectedDrawn = false;
            if (currentBase != null && currentBase.Modules != null)
            {
                for (int i = 0; i < currentBase.Modules.Length; i++)
                {
                    OpsModuleWire m = currentBase.Modules[i];
                    float mx = cx + m.PlotX * scale;
                    float my = cy + m.PlotZ * scale;
                    Rgba mc = m.State == OpsService.ModuleLost ? dangerCol
                        : m.State == OpsService.ModuleEnRoute || m.State == OpsService.ModuleOut ? cautionCol
                        : readyCol;

                    if (m.PlotRing > 0)
                    {
                        if (m.State == OpsService.ModuleLost)
                        {
                            AvStrokes.Line(buf, mx - 2.6f, my - 2.6f, mx + 2.6f, my + 2.6f, 1.3f, dangerCol);
                            AvStrokes.Line(buf, mx - 2.6f, my + 2.6f, mx + 2.6f, my - 2.6f, 1.3f, dangerCol);
                        }
                        else
                        {
                            buf.Add(mx - 2.5f, my - 2.5f, mx + 2.5f, my - 2.5f, mx + 2.5f, my + 2.5f, mx - 2.5f, my + 2.5f, mc, mc, mc, mc);
                        }
                    }

                    if ((OpsModule)m.Module == selectedModule)
                    {
                        selectedDrawn = true;
                        AvStrokes.Bracket(buf, mx - 6.0f, my - 6.0f, 12f, 12f, 3.2f, 1.3f, selCol);
                    }
                }
            }

            if (!selectedDrawn && currentBase != null)
                AvStrokes.Cross(buf, cx, cy, 4.0f, 0.9f, selCol.WithAlpha(0.55f));

            vector.Commit();
        }
    }

    /// <summary>
    /// Top FOB hero card combining the live open-laager schematic, base status, 3-pill defense posture
    /// telemetry (Field Works, Security, Garrison), and Focus / Relocate / Reinforce commands.
    /// </summary>
    private sealed class FobHeroOverview : AvPart
    {
        private const float DiagramSize = 132f, ColGap = 12f, TelemetryH = 24f, BtnH = 34f;

        private readonly FobCompoundDiagram diagram;
        private readonly MfdPlateArt camp;
        private readonly TMP_Text icon, title, sub, pillText;
        private readonly AvFrame pill;
        private readonly AvFrame[] statFrames = new AvFrame[3];
        private readonly TMP_Text[] statIcons = new TMP_Text[3];
        private readonly TMP_Text[] statTexts = new TMP_Text[3];
        private readonly AvState[] statStates = new AvState[3];
        private readonly AvControl focusBtn, siteBtn, reinforceBtn, truckBtn;
        private AvState headerState = AvState.Inert;
        private bool showDeployedLayout, showReinforce, showTruck, armed;
        private AvSlot lastSlot;

        public FobHeroOverview(RectTransform parent, OpsSitesPanel panel)
        {
            Rect = AvLay.Child(parent, "FobHeroOverview");
            diagram = new FobCompoundDiagram(Rect, panel.FocusBase);
            camp = AvLay.Child(Rect, "Camp").gameObject.AddComponent<MfdPlateArt>();
            MfdPlates.Apply(camp, MfdPlate.Camp);

            icon = AvIcons.Make(Rect, AvIcon.Flag, 15f, Color.white);
            title = AvText.Make(Rect, "Title", AvTextRole.Head, string.Empty, TextAlignmentOptions.TopLeft, false);
            AvText.Fit(title, false);
            sub = AvText.Make(Rect, "Sub", AvTextRole.ProseSmall, string.Empty, TextAlignmentOptions.TopLeft, true);

            pill = AvFrame.Add(Rect, "StatusPill", default);
            pill.Radius = 0f;
            pill.Stroke = 0f;
            pill.raycastTarget = false;
            pillText = AvText.Make(Rect, "StatusText", AvTextRole.DataStrong, string.Empty, TextAlignmentOptions.Center);
            pillText.raycastTarget = false;
            AvText.Fit(pillText, false);

            AvIcon[] sIcons = { AvIcon.Shield, AvIcon.Sam, AvIcon.ShieldLock };
            for (int i = 0; i < 3; i++)
            {
                statFrames[i] = AvFrame.Add(Rect, "Stat" + i, default);
                statFrames[i].Radius = 0f;
                statFrames[i].Stroke = 0f;
                statIcons[i] = AvIcons.Make(statFrames[i].rectTransform, sIcons[i], 13f, Color.white);
                statTexts[i] = AvText.Make(statFrames[i].rectTransform, "Val", AvTextRole.Label, "--", TextAlignmentOptions.MidlineLeft);
                AvText.Fit(statTexts[i], false);
                statFrames[i].gameObject.SetActive(false);
            }

            focusBtn = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Operations.Focus, panel.FocusBase, AvButtonStyle.Quiet, AvIcon.Focus2));
            focusBtn.SingleLine();
            siteBtn = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Operations.PlaceFob, panel.OnSiteButton, AvButtonStyle.Default, AvIcon.MapPin));
            siteBtn.SingleLine();
            reinforceBtn = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.OpsPanel.Reinforce, panel.OnReinforce, AvButtonStyle.Quiet, AvIcon.Refresh));
            reinforceBtn.SingleLine();
            reinforceBtn.gameObject.SetActive(false);
            truckBtn = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.OpsPanel.DroneTruck, panel.OnDroneTruck, AvButtonStyle.Quiet, AvIcon.Drone));
            truckBtn.SingleLine();
            truckBtn.gameObject.SetActive(false);
            AvTip.Set(truckBtn.Rect, MfdStrings.OpsPanel.DroneTruckTip);

            AvTip.Set(focusBtn.Rect, MfdStrings.OpsPanel.FocusFobTip);
            Restyle();
        }

        public void BindBlueprint(OpsBaseWire b, OpsModule selected) => diagram.Bind(b, selected);

        public void Bind(OpsSitesPanel panel, in Ctx c, ref bool btnChanged)
        {
            float found = OpsEconomy.FoundCost;
            float move = OpsEconomy.RelocateCost;
            float reinforceCost = OpsEconomy.ReinforceCost;
            string foundText = OpsEconomy.FormatMoney(found);
            string moveText = OpsEconomy.FormatMoney(move);
            string reinforceText = OpsEconomy.FormatMoney(reinforceCost);
            bool canFound = c.Side != 0 && c.CanAffordFunds(found);
            armed = panel.pick == Pick.Found || panel.pick == Pick.Move;

            AvTip.Set(siteBtn.Rect, armed ? MfdStrings.OpsPanel.CancelPlacementTip
                : c.Side == 0 ? MfdStrings.Operations.JoinAFactionToFoundYourForward
                : panel.hasOwnBase ? MfdStrings.Operations.RightClickNewGroundForTheWholeBase : MfdStrings.Operations.PlaceFobHint);

            bool nextDeployed = c.Side != 0 && panel.hasOwnBase;
            if (showDeployedLayout != nextDeployed)
            {
                showDeployedLayout = nextDeployed;
                for (int i = 0; i < 3; i++) statFrames[i].gameObject.SetActive(nextDeployed);
                btnChanged = true;
            }

            if (c.Side == 0)
            {
                showReinforce = false;
                reinforceBtn.gameObject.SetActive(false);
                showTruck = false;
                truckBtn.gameObject.SetActive(false);
                btnChanged |= SetButton(focusBtn, MfdStrings.Operations.Focus, AvButtonStyle.Quiet, false);
                btnChanged |= SetButton(siteBtn, MfdStrings.Operations.PlaceFob, AvButtonStyle.Quiet, false, AvIcon.MapPin);
                SetHeader(MfdStrings.Operations.FobStandby, MfdStrings.Operations.JoinAFactionToFoundYourForward, "--", AvState.Inert);
                panel.baseCard.SetHighlight(null, null);
                panel.fobSection.SetCaption(MfdStrings.Operations.Standby);
                return;
            }

            if (!panel.hasOwnBase)
            {
                showReinforce = false;
                reinforceBtn.gameObject.SetActive(false);
                showTruck = false;
                truckBtn.gameObject.SetActive(false);
                btnChanged |= SetButton(focusBtn, MfdStrings.Operations.Focus, AvButtonStyle.Quiet, false);
                bool placing = panel.pick == Pick.Found;
                btnChanged |= placing
                    ? SetButton(siteBtn, MfdStrings.Operations.Cancel, AvButtonStyle.Default, true, AvIcon.X)
                    : SetButton(siteBtn, MfdStrings.Operations.PlaceFobFormat(foundText), canFound ? AvButtonStyle.Primary : AvButtonStyle.Default, canFound, AvIcon.MapPin);
                string hint = placing ? MfdStrings.Operations.RightClickOpenLevelGroundInYourTerritory
                    : c.NoFob || canFound ? OpsPanelText.PlacementHint(c.NoFob)
                    : MfdStrings.Operations.NeedFundsToFound(foundText, OpsEconomy.FormatMoney(c.FundsM));
                SetHeader(MfdStrings.Operations.NoFobDeployed, hint, placing ? foundText : "", canFound ? AvState.Info : AvState.Caution);
                panel.baseCard.SetHighlight(null, null);
                panel.fobSection.SetCaption(placing ? MfdStrings.Operations.Placing : c.NoFob ? MfdStrings.OpsPanel.Optional : "");
                return;
            }

            OpsBaseWire b = panel.ownBase;
            string subText = panel.BaseStatus(b, c.GameTime, out string value, out AvState st, out string caption);
            bool canMove = !b.Moving && c.CanAffordFunds(move);
            btnChanged |= SetButton(focusBtn, MfdStrings.Operations.Focus, AvButtonStyle.Quiet, true);
            btnChanged |= panel.pick == Pick.Move
                ? SetButton(siteBtn, MfdStrings.Operations.Cancel, AvButtonStyle.Default, true, AvIcon.X)
                : SetButton(siteBtn, MfdStrings.Operations.Move(moveText), AvButtonStyle.Default, canMove, AvIcon.MapPin);

            // Reinforce button appears whenever Fortification or Security is built (restores dead defenders & repairs damaged field works).
            OpsDoctrineState d = b.Doctrine;
            int damagedCount = 0;
            for (int e = 0; e < OpsBaseLayout.WorkSlotCount; e++) if (((b.BreachedMask >> e) & 1) != 0) damagedCount++;
            bool hasDefenses = d.Fortify > 0 || d.Security > 0;
            bool needReinforce = (b.DefendersTotal > 0 && b.DefendersAlive < b.DefendersTotal) || damagedCount > 0;
            bool canReinforce = hasDefenses && !b.Moving && c.CanAffordFunds(reinforceCost);
            if (showReinforce != hasDefenses)
            {
                showReinforce = hasDefenses;
                reinforceBtn.gameObject.SetActive(hasDefenses);
                btnChanged = true;
            }
            if (hasDefenses)
            {
                string rLabel = MfdStrings.Operations.Reinforce(reinforceText);
                AvButtonStyle rStyle = needReinforce && canReinforce ? AvButtonStyle.Primary : AvButtonStyle.Quiet;
                btnChanged |= SetButton(reinforceBtn, rLabel, rStyle, canReinforce, AvIcon.Refresh);
                AvTip.Set(reinforceBtn.Rect, damagedCount > 0
                    ? MfdStrings.OpsPanel.ReinforceDamagedTip(AvNum.CountLabel(damagedCount, MfdStrings.OpsPanel.DamagedSeatSingular, MfdStrings.OpsPanel.DamagedSeatPlural), reinforceText)
                    : needReinforce
                        ? MfdStrings.OpsPanel.ReinforceLostTip(AvNum.CountLabel(b.DefendersTotal - b.DefendersAlive, MfdStrings.OpsPanel.DestroyedPosSingular, MfdStrings.OpsPanel.DestroyedPosPlural), reinforceText)
                        : MfdStrings.OpsPanel.ReinforceRepairTip(reinforceText));
            }

            bool hasTruck = OpsService.DroneTruckAvailable;
            if (showTruck != hasTruck)
            {
                showTruck = hasTruck;
                truckBtn.gameObject.SetActive(hasTruck);
                btnChanged = true;
            }
            if (hasTruck)
                btnChanged |= SetButton(truckBtn, MfdStrings.Operations.DroneTruck(OpsEconomy.FormatMoney(OpsEconomy.DroneTruckCost)), AvButtonStyle.Default,
                    !b.Moving && c.CanAffordFunds(OpsEconomy.DroneTruckCost), AvIcon.Drone);

            // 3 defense telemetry pills: Fortify (+ damaged work-slot alert), Security, Live Garrison.
            string fortVal = damagedCount > 0
                ? MfdStrings.OpsPanel.FortDamagedPill(d.Fortify, damagedCount)
                : MfdStrings.OpsPanel.FortLevelPill(d.Fortify.ToString(CultureInfo.InvariantCulture));
            AvState fortSt = damagedCount > 0 ? AvState.Danger
                : d.Fortify >= 3 ? AvState.Ready
                : d.Fortify > 0 ? AvState.Info
                : AvState.Inert;
            SetStat(0, fortVal, fortSt,
                damagedCount > 0
                    ? MfdStrings.OpsPanel.FortDamagedTip(d.Fortify, AvNum.CountLabel(damagedCount, MfdStrings.OpsPanel.FieldWorkSeatSingular, MfdStrings.OpsPanel.FieldWorkSeatPlural))
                    : d.Fortify switch
                    {
                        0 => MfdStrings.OpsPanel.FortL0Tip,
                        1 => MfdStrings.OpsPanel.FortL1Tip,
                        2 => MfdStrings.OpsPanel.FortL2Tip,
                        _ => MfdStrings.OpsPanel.FortL3Tip,
                    });
            SetStat(1, MfdStrings.OpsPanel.SecLevelPill(d.Security.ToString(CultureInfo.InvariantCulture)),
                d.Security >= 3 ? AvState.Ready : d.Security > 0 ? AvState.Info : AvState.Inert,
                d.Security switch
                {
                    0 => MfdStrings.OpsPanel.SecL0Tip,
                    1 => MfdStrings.OpsPanel.SecL1Tip,
                    2 => MfdStrings.OpsPanel.SecL2Tip,
                    _ => MfdStrings.OpsPanel.SecL3Tip,
                });
            string garrVal = MfdStrings.OpsPanel.GarrisonPill(
                b.DefendersAlive.ToString(CultureInfo.InvariantCulture),
                b.DefendersTotal.ToString(CultureInfo.InvariantCulture));
            AvState garrSt = b.DefendersTotal == 0 ? AvState.Inert
                : b.DefendersAlive == 0 ? AvState.Danger
                : b.DefendersAlive < b.DefendersTotal ? AvState.Caution
                : AvState.Ready;
            SetStat(2, garrVal, garrSt,
                b.DefendersTotal == 0
                    ? MfdStrings.OpsPanel.NoDefendersTip
                    : MfdStrings.OpsPanel.GarrisonTip(b.DefendersAlive, b.DefendersTotal));

            SetHeader(MfdStrings.Operations.Fob(MixedTitle(ZoneShort(b.ZoneId))),
                panel.pick == Pick.Move ? MfdStrings.Operations.RightClickNewGroundForTheWholeBase : subText, value, st);

            if (b.Moving || panel.pick == Pick.Move)
                panel.baseCard.SetHighlight(Color.clear, AvInk.State(AvState.Caution));
            else if (needReinforce)
                panel.baseCard.SetHighlight(Color.clear, AvInk.State(AvState.Caution));
            else
                panel.baseCard.SetHighlight(null, null);

            panel.fobSection.SetCaption(caption);
        }

        private void SetHeader(string t, string s, string badge, AvState st)
        {
            bool changed = AvText.Set(title, t ?? string.Empty);
            changed |= AvText.Set(sub, s ?? string.Empty);
            string b = badge ?? string.Empty;
            bool hasBadge = b.Length > 0;
            changed |= AvText.Set(pillText, b);
            if (pill.gameObject.activeSelf != hasBadge)
            {
                pill.gameObject.SetActive(hasBadge);
                pillText.gameObject.SetActive(hasBadge);
                changed = true;
            }
            if (headerState != st)
            {
                headerState = st;
                PaintHeader();
            }
            if (changed && lastSlot.W > 0f) Place(lastSlot);
        }

        private void SetStat(int idx, string text, AvState st, string tip)
        {
            AvText.Set(statTexts[idx], text);
            AvTip.Set(statFrames[idx].rectTransform, tip);
            if (statStates[idx] != st)
            {
                statStates[idx] = st;
                PaintStat(idx);
            }
        }

        public override float Measure(float width) => DiagramSize;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            lastSlot = s;
            // Before a base stands there is no plan to draw, so a drawing of a camp keeps its place.
            bool showCamp = !showDeployedLayout && AvConsoleLook.Art && camp.texture != null;
            float diagW = Mathf.Min(DiagramSize, s.W * 0.30f);
            camp.enabled = showCamp;
            AvLay.Place(camp.rectTransform, 0f, 0f, diagW, s.H);
            AvBind.Active(diagram.Rect, showDeployedLayout);
            if (showDeployedLayout) diagram.Place(new AvSlot(0f, 0f, diagW, s.H));

            float rx = showDeployedLayout || showCamp ? diagW + ColGap : 0f;
            float rw = Mathf.Max(80f, s.W - rx);

            float pillW = pillText.text.Length > 0 ? Mathf.Clamp(AvText.Width(pillText) + 14f, 38f, 84f) : 0f;
            AvLay.Place(icon.rectTransform, rx, 3f, 15f, 15f);
            AvLay.Place(title.rectTransform, rx + 20f, 0f, Mathf.Max(20f, rw - 20f - (pillW > 0f ? pillW + 6f : 0f)), 20f);
            if (pillW > 0f)
            {
                AvLay.Place(pill.rectTransform, s.W - pillW, 1f, pillW, 19f);
                AvLay.Place(pillText.rectTransform, s.W - pillW + 2f, 1f, pillW - 4f, 19f);
            }

            float subH = showDeployedLayout ? 34f : Mathf.Max(34f, s.H - 22f - BtnH - 8f);
            AvLay.Place(sub.rectTransform, rx, 22f, rw, subH);

            if (showDeployedLayout)
            {
                float statY = s.H - BtnH - TelemetryH - 6f;
                const float gap = 4f;
                float sw = AvFlowMath.ColumnWidth(rw, 3, gap);
                for (int i = 0; i < 3; i++)
                {
                    float sx = rx + i * (sw + gap);
                    AvLay.Place(statFrames[i].rectTransform, sx, statY, sw, TelemetryH);
                    AvLay.Place(statIcons[i].rectTransform, 6f, (TelemetryH - 13f) * 0.5f, 13f, 13f);
                    AvLay.Place(statTexts[i].rectTransform, 22f, 0f, Mathf.Max(0f, sw - 24f), TelemetryH);
                }
            }

            float btnY = s.H - BtnH;
            int btnCount = 2 + (showReinforce ? 1 : 0) + (showTruck ? 1 : 0);
            const float bGap = 5f;
            float bw = AvFlowMath.ColumnWidth(rw, btnCount, bGap);
            AvLay.Place(focusBtn.Rect, rx, btnY, bw, BtnH);
            AvLay.Place(siteBtn.Rect, rx + bw + bGap, btnY, bw, BtnH);
            if (showReinforce)
                AvLay.Place(reinforceBtn.Rect, rx + 2f * (bw + bGap), btnY, bw, BtnH);
            if (showTruck)
                AvLay.Place(truckBtn.Rect, rx + (btnCount - 1) * (bw + bGap), btnY, bw, BtnH);
        }

        public override void Restyle()
        {
            diagram.Restyle();
            camp.color = MfdPlates.Tint();
            PaintHeader();
            for (int i = 0; i < 3; i++) PaintStat(i);
            focusBtn.Restyle();
            siteBtn.Restyle();
            reinforceBtn.Restyle();
            truckBtn.Restyle();
        }

        private void PaintHeader()
        {
            Color stCol = armed ? AvInk.Select : headerState == AvState.Inert ? AvInk.Dim : AvInk.State(headerState);
            icon.color = stCol;
            title.color = AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary);
            sub.color = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
            pill.Paint(headerState == AvState.Inert ? AvStyleHost.FuiColor("surface-sunken", AvInk.Ground) : stCol.WithAlpha(0.14f), Color.clear);
            pillText.color = stCol;
        }

        private void PaintStat(int idx)
        {
            AvState st = statStates[idx];
            Color col = st == AvState.Inert ? AvInk.Dim : AvInk.State(st);
            statFrames[idx].Paint(Color.clear, Color.clear);
            statIcons[idx].color = col;
            statTexts[idx].color = st == AvState.Inert ? AvInk.Dim : AvInk.Ink;
        }
    }

    // Two-zone development board: Compound & Defense (Core, Fortify, Security; no branch slots) followed by
    // OPS & Wing Branches (Space, Cyber, SOF, Fires, Skill; share branch slots). Only the detail row dispatches trucks.
    private sealed class GrowthBoard : AvPart
    {
        private const float RowHeight = 38f, Gap = 3f, StepGap = 16f, SignSize = 20f, BandHeaderH = 24f, BandGap = 14f;
        // Visual display order maps indices of the 8 row groups cleanly into the two zones.
        private static readonly int[] VisualOrder = { TabFob, TabFortify, TabSecurity, TabSpace, TabCyber, TabSof, TabFires, TabSkill };
        private const int DefenseRowCount = 3;

        private static readonly string[] Lines =
        {
            MfdStrings.OpsPanel.LineCommand, MfdStrings.OpsPanel.LineSpace, MfdStrings.OpsPanel.LineCyber, MfdStrings.OpsPanel.LineSof,
            MfdStrings.OpsPanel.LineFires, MfdStrings.OpsPanel.LineFortify, MfdStrings.OpsPanel.LineSecurity, MfdStrings.OpsPanel.LineSkill
        };
        private readonly TMP_Text bandDefenseLabel, bandBranchLabel, bandBranchSlots;
        private readonly UnityEngine.UI.Image bandDefenseRule, bandBranchRule;
        private readonly TMP_Text[] icons = new TMP_Text[RowGroups], labels = new TMP_Text[RowGroups];
        private readonly AvControl[,] cells = new AvControl[RowGroups, Levels];
        // A line from each level to the next: the levels of a branch are built one after the other.
        private readonly UnityEngine.UI.Image[,] links = new UnityEngine.UI.Image[RowGroups, Levels - 1];
        private readonly AvState[,] states = new AvState[RowGroups, Levels];
        private readonly AvIcon[,] symbols = new AvIcon[RowGroups, Levels];
        private int selectedTab = TabFob, selectedLevel = 1;
        private AvState slotState = AvState.Inert;
        public readonly OpsBadgeRow Detail;
        public readonly AvControl Build, Pack;

        public OpsModule SelectedModule => ModuleAt(selectedTab, selectedLevel);

        public GrowthBoard(RectTransform parent, OpsSitesPanel panel)
        {
            Rect = AvLay.Child(parent, "FOB development");

            bandDefenseLabel = AvText.Make(Rect, "BandDef", AvTextRole.Label, MfdStrings.OpsPanel.BandDefenseHeader, TextAlignmentOptions.MidlineLeft);
            bandDefenseRule = AvLay.Solid(Rect, "BandDefRule", Color.clear);
            bandBranchLabel = AvText.Make(Rect, "BandOps", AvTextRole.Label, MfdStrings.OpsPanel.BandBranchHeader, TextAlignmentOptions.MidlineLeft);
            bandBranchSlots = AvText.Make(Rect, "BandSlots", AvTextRole.Label, "", TextAlignmentOptions.MidlineRight);
            bandBranchRule = AvLay.Solid(Rect, "BandOpsRule", Color.clear);
            AvTip.Set(bandBranchSlots.rectTransform, MfdStrings.OpsPanel.BandBranchSlotsTip);
            AvText.Fit(bandDefenseLabel, false);
            AvText.Fit(bandBranchLabel, false);
            AvText.Fit(bandBranchSlots, false);

            for (int t = 0; t < RowGroups; t++)
            {
                icons[t] = AvIcons.Make(Rect, TabIcon(t), SignSize, AvInk.Dim);
                labels[t] = AvText.Make(Rect, "Line", AvTextRole.Head, Lines[t]);
                AvText.Fit(labels[t], false);
                for (int i = 0; i < Levels - 1; i++) links[t, i] = AvLay.Solid(Rect, "Step", Color.clear);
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
                    if (tab != TabFob) AvTip.Set(cell.Rect, panel.ModuleCellTip(OpsDoctrine.Def(ModuleAt(tab, level))));
                    cell.SetLabelInsets(24f, 0f, 4f, 0f);
                }
            }
            Detail = new OpsBadgeRow(parent, leadingIcon: AvIcon.Building);
            Build = Detail.AddTrailing(new AvControl.Spec(MfdStrings.Operations.Build, () => panel.OnBuild(selectedTab, selectedLevel), AvButtonStyle.Primary, AvIcon.Truck));
            Pack = Detail.AddTrailing(new AvControl.Spec(MfdStrings.Operations.Pack, () => panel.OnPack(selectedTab, selectedLevel), AvButtonStyle.Quiet));
            Build.SingleLine();
            Pack.SingleLine();
            Restyle();
        }

        public void Select(int tab, int level)
        {
            selectedTab = Mathf.Clamp(tab, 0, RowGroups - 1);
            selectedLevel = Mathf.Clamp(level, 1, Levels);
        }

        private static string ShortName(OpsModule module) => module switch
        {
            OpsModule.CommandPost => MfdStrings.OpsPanel.ModCommand,
            OpsModule.LogisticsHub => MfdStrings.OpsPanel.ModLogistics,
            OpsModule.FortifiedFob => MfdStrings.OpsPanel.ModHqBunker,
            OpsModule.PerimeterWire => MfdStrings.OpsPanel.ModWire,
            OpsModule.HescoWalls => MfdStrings.OpsPanel.ModHesco,
            OpsModule.HardenedBastion => MfdStrings.OpsPanel.ModBastion,
            OpsModule.ShoradPost => MfdStrings.OpsPanel.ModShorad,
            OpsModule.SamRadarScreen => MfdStrings.OpsPanel.ModSamNet,
            OpsModule.CramAirShield => MfdStrings.OpsPanel.ModCram,
            OpsModule.GroundStation => MfdStrings.OpsPanel.ModUplink,
            OpsModule.TrackingArray => MfdStrings.OpsPanel.ModTracking,
            OpsModule.LaunchComplex => MfdStrings.OpsPanel.ModLaunch,
            OpsModule.EwDetachment => MfdStrings.OpsPanel.ModEwTeam,
            OpsModule.NetworkCell => MfdStrings.OpsPanel.ModNetwork,
            OpsModule.DataCenter => MfdStrings.OpsPanel.ModDataCtr,
            OpsModule.TeamHide => MfdStrings.OpsPanel.ModHide,
            OpsModule.AirCell => MfdStrings.OpsPanel.ModAirCell,
            OpsModule.StrikeCell => MfdStrings.OpsPanel.ModStrike,
            OpsModule.FireDirection => MfdStrings.OpsPanel.ModDirection,
            OpsModule.PrecisionCell => MfdStrings.OpsPanel.ModPrecision,
            OpsModule.AidStation => MfdStrings.OpsPanel.ModAidStn,
            OpsModule.FlightSchool => MfdStrings.OpsPanel.ModSchool,
            OpsModule.TacticsCell => MfdStrings.OpsPanel.ModTactics,
            _ => MixedTitle(OpsDoctrine.Def(module).Name),
        };

        public void Bind(OpsSitesPanel panel, in Ctx c, ref bool changed)
        {
            OpsBaseWire b = panel.ownBase;
            byte core = b != null ? b.BuiltLevels(panel.levelScratch) : (byte)0;
            OpsAuthority auth = c.NoFob ? OpsAuthority.Maximum : b != null ? b.Authority : OpsAuthority.Cleared;
            int totalSlots = b != null ? OpsDoctrine.Slots(core, auth) : 0;
            panel.pathSection.SetCaption(b == null ? "" : OpsPanelText.DevelopmentCaption(b.Doctrine.Built, totalSlots));
            bool slotsFull = b != null && totalSlots > 0 && b.Doctrine.Built >= totalSlots;
            AvState nextSlotState = b == null ? AvState.Inert : slotsFull ? AvState.Caution : AvState.Ready;
            AvText.Set(bandBranchSlots, b == null ? MfdStrings.OpsPanel.NeedsAFob
                : MfdStrings.OpsPanel.BranchSlotsValue(b.Doctrine.Built.ToString(CultureInfo.InvariantCulture), totalSlots.ToString(CultureInfo.InvariantCulture), slotsFull));
            if (slotState != nextSlotState)
            {
                slotState = nextSlotState;
                StyleBranchSlots();
            }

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
                            : !b.Moving && OpsDoctrine.CanBuild(core, panel.levelScratch, module, auth, out _);
                        symbol = allowed ? AvIcon.Plus : AvIcon.Lock;
                        state = !allowed ? AvState.Inert : c.CanAffordFunds(OpsEconomy.ModuleCostM(module))
                            ? AvState.Info : AvState.Caution;
                    }
                    AvControl cell = cells[tab, i];
                    if (tab == TabFob) AvTip.Set(cell.Rect, panel.ModuleCellTip(OpsDoctrine.Def(module)));
                    if (symbols[tab, i] != symbol)
                    {
                        symbols[tab, i] = symbol;
                        cell.SetIcon(symbol);
                    }
                    cell.Glyph.enabled = symbol != AvIcon.Lock;
                    cell.Shut = cell.Flat = state == AvState.Inert;
                    states[tab, i] = state;
                    if (i > 0) links[tab, i - 1].color = StepInk(tab, i);
                    cell.Latched = selectedTab == tab && selectedLevel == i + 1;
                    cell.Accent = Accent(tab, i);
                }
            }
            panel.BindSelectedModule(selectedTab, selectedLevel, in c, ref changed, this);
        }

        public override float Measure(float width) =>
            BandHeaderH + 2f + DefenseRowCount * (RowHeight + Gap)
            + BandGap + BandHeaderH + 2f + (RowGroups - DefenseRowCount) * (RowHeight + Gap) - Gap;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float left = Mathf.Clamp(s.W * 0.24f, 90f, 118f);
            float w = AvFlowMath.ColumnWidth(s.W - left, Levels, StepGap);

            float y = 0f;
            AvLay.Place(bandDefenseLabel.rectTransform, 2f, y, s.W - 4f, BandHeaderH - 2f);
            AvLay.Place(bandDefenseRule.rectTransform, 0f, y + BandHeaderH - 1f, s.W, 1f);
            y += BandHeaderH + 2f;

            for (int vi = 0; vi < VisualOrder.Length; vi++)
            {
                if (vi == DefenseRowCount)
                {
                    y += BandGap - Gap;
                    AvLay.Place(bandBranchLabel.rectTransform, 2f, y, s.W * 0.62f, BandHeaderH - 2f);
                    AvLay.Place(bandBranchSlots.rectTransform, s.W * 0.62f, y, s.W * 0.38f - 2f, BandHeaderH - 2f);
                    AvLay.Place(bandBranchRule.rectTransform, 0f, y + BandHeaderH - 1f, s.W, 1f);
                    y += BandHeaderH + 2f;
                }
                int t = VisualOrder[vi];
                AvLay.Place(icons[t].rectTransform, 4f, y + (RowHeight - SignSize) * 0.5f, SignSize, SignSize);
                AvLay.Place(labels[t].rectTransform, 31f, y, left - 33f, RowHeight);
                for (int i = 0; i < Levels; i++)
                    AvLay.Place(cells[t, i].Rect, left + i * (w + StepGap), y, w, RowHeight);
                for (int i = 0; i < Levels - 1; i++)
                    AvLay.Place(links[t, i].rectTransform, left + (i + 1) * (w + StepGap) - StepGap + 2f, y + RowHeight * .5f - 1f, StepGap - 4f, 2f);
                y += RowHeight + Gap;
            }
        }

        private Color Accent(int tab, int i) => cells[tab, i].Latched ? AvInk.Select :
            states[tab, i] == AvState.Inert ? AvInk.Muted : AvInk.State(states[tab, i]);

        private Color StepInk(int tab, int i) =>
            states[tab, i] == AvState.Inert ? AvInk.Hairline.WithAlpha(.7f) : AvInk.State(states[tab, i]);

        private void StyleBranch(int tab)
        {
            AvBind.Color(labels[tab], tab == selectedTab ? AvInk.Ink : AvInk.Dim);
            AvBind.Color(icons[tab], tab == selectedTab ? AvInk.Select : AvInk.Dim);
        }

        private void StyleBranchSlots() =>
            bandBranchSlots.color = slotState == AvState.Caution ? AvInk.State(AvState.Caution) : slotState == AvState.Ready ? AvInk.Select : AvInk.Dim;

        public override void Restyle()
        {
            bandDefenseLabel.color = AvInk.Dim;
            bandBranchLabel.color = AvInk.Dim;
            StyleBranchSlots();
            bandDefenseRule.color = AvInk.Hairline.WithAlpha(0.65f);
            bandBranchRule.color = AvInk.Hairline.WithAlpha(0.65f);
            for (int t = 0; t < RowGroups; t++)
            {
                StyleBranch(t);
                for (int i = 0; i < Levels; i++)
                {
                    cells[t, i].Accent = Accent(t, i);
                    cells[t, i].Restyle();
                    if (i > 0) links[t, i - 1].color = StepInk(t, i);
                }
            }
        }
    }

    /// <summary>Compact bottom strip on the FOB tab showing active inbound/outbound trucks, ETAs, and garrison alerts.</summary>
    private sealed class OpsTruckStrip : AvPart
    {
        private readonly AvFrame frame;
        private readonly TMP_Text icon, summary;
        private readonly AvControl trackBtn;
        private readonly StringBuilder sb = new StringBuilder(96);
        private AvState state = AvState.Inert;
        private OpsModuleWire trackTarget;
        private bool hasTrack;

        public OpsTruckStrip(RectTransform parent, OpsSitesPanel panel)
        {
            Rect = AvLay.Child(parent, "FobTruckStrip");
            frame = AvFrame.Add(Rect, "Frame", default);
            frame.Radius = 0f;
            frame.Stroke = 0f;
            AvLay.Fill(frame.rectTransform);
            icon = AvIcons.Make(Rect, AvIcon.Truck, 14f, Color.white);
            summary = AvText.Make(Rect, "Summary", AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineLeft, true);
            trackBtn = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.OpsPanel.Track, () =>
            {
                if (hasTrack) panel.FocusModule(in trackTarget);
            }, AvButtonStyle.Quiet, AvIcon.Focus2));
            trackBtn.SingleLine();
            Restyle();
        }

        public void Bind(OpsBaseWire b, float gameTime)
        {
            if (b == null)
            {
                SetShown(false);
                hasTrack = false;
                return;
            }
            SetShown(true);
            sb.Clear();
            int inbound = 0, outbound = 0, lost = 0;
            hasTrack = false;
            float soonest = float.MaxValue;
            for (int i = 0; i < b.Modules.Length; i++)
            {
                OpsModuleWire m = b.Modules[i];
                ref readonly OpsModuleDef d = ref OpsDoctrine.Def((OpsModule)m.Module);
                if (m.State == OpsService.ModuleEnRoute)
                {
                    inbound++;
                    if (sb.Length > 0) sb.Append(" · ");
                    float rem = m.Eta > gameTime ? m.Eta - gameTime : 0f;
                    sb.Append(MixedTitle(d.Name)).Append(" (").Append(rem > 0f ? Clock(rem) : MfdStrings.OpsPanel.ArrivingWord).Append(')');
                    if (rem < soonest) { soonest = rem; trackTarget = m; hasTrack = true; }
                }
                else if (m.State == OpsService.ModuleOut)
                {
                    outbound++;
                    if (!hasTrack) { trackTarget = m; hasTrack = true; }
                }
                else if (m.State == OpsService.ModuleLost) lost++;
            }

            int deadDefs = b.DefendersTotal > b.DefendersAlive ? b.DefendersTotal - b.DefendersAlive : 0;
            AvState nextState;
            bool textChanged;
            if (b.Moving)
            {
                float eta = b.Until > gameTime ? b.Until - gameTime : 0f;
                string txt = MfdStrings.OpsPanel.ConvoyRelocating + (eta > 0f ? " · " + MfdStrings.Operations.EtaFormat(Clock(eta)) : "") +
                    (inbound > 0 ? " (" + AvNum.CountLabel(inbound, MfdStrings.OpsPanel.TruckSingular, MfdStrings.OpsPanel.TruckPlural) + ")" : "");
                textChanged = AvText.Set(summary, txt);
                nextState = AvState.Caution;
            }
            else if (inbound > 0)
            {
                textChanged = AvText.Set(summary, MfdStrings.OpsPanel.InboundList(sb.ToString()));
                nextState = AvState.Caution;
            }
            else if (outbound > 0)
            {
                textChanged = AvText.Set(summary, MfdStrings.OpsPanel.ModulesOut(outbound, lost));
                nextState = AvState.Info;
            }
            else if (lost > 0)
            {
                textChanged = AvText.Set(summary, MfdStrings.OpsPanel.ModulesLost(lost));
                nextState = AvState.Danger;
            }
            else if (deadDefs > 0)
            {
                textChanged = AvText.Set(summary, MfdStrings.OpsPanel.DefensesDestroyed(deadDefs));
                nextState = AvState.Caution;
            }
            else
            {
                textChanged = AvText.Set(summary, MfdStrings.OpsPanel.ModulesParked(
                    AvNum.CountLabel(b.Modules.Length, MfdStrings.OpsPanel.FobModuleSingular, MfdStrings.OpsPanel.FobModulePlural),
                    b.DefendersAlive, b.DefendersTotal));
                nextState = AvState.Ready;
            }

            bool trackChanged = trackBtn.gameObject.activeSelf != hasTrack;
            if (trackChanged) trackBtn.gameObject.SetActive(hasTrack);
            trackBtn.Interactable = hasTrack;
            if (textChanged) AvTip.Set(Rect, summary.text);
            if (nextState != state) { state = nextState; Restyle(); }
            if (textChanged || trackChanged) Changed();
        }

        public override float Measure(float width)
        {
            float btnW = hasTrack ? Mathf.Clamp(trackBtn.PreferredWidth + 12f, 74f, 104f) : 0f;
            return Mathf.Max(30f, AvText.Height(summary, Mathf.Max(40f, width - 38f - (hasTrack ? btnW + 8f : 0f))) + 12f);
        }

        public override void Place(AvSlot s)
        {
            base.Place(s);
            AvLay.Place(icon.rectTransform, 10f, (s.H - 14f) * 0.5f, 14f, 14f);
            float btnW = hasTrack ? Mathf.Clamp(trackBtn.PreferredWidth + 12f, 74f, 104f) : 0f;
            float textW = Mathf.Max(20f, s.W - 38f - (hasTrack ? btnW + 8f : 0f));
            AvLay.Place(summary.rectTransform, 30f, 4f, textW, s.H - 8f);
            if (hasTrack) AvLay.Place(trackBtn.Rect, s.W - btnW - 8f, (s.H - 24f) * 0.5f, btnW, 24f);
        }

        public override void Restyle()
        {
            Color st = state == AvState.Inert ? AvInk.Dim : AvInk.State(state);
            AvRowChrome.Flat(frame);
            icon.color = st;
            summary.color = state == AvState.Inert ? AvInk.Dim : AvInk.Ink;
            trackBtn.Restyle();
        }
    }

    private void BindSelectedModule(int tab, int level, in Ctx c, ref bool btnChanged, GrowthBoard board)
    {
        OpsModule module = ModuleAt(tab, level);
        ref readonly OpsModuleDef d = ref OpsDoctrine.Def(module);
        OpsBadgeRow row = board.Detail;
        AvControl build = board.Build;
        AvControl pack = board.Pack;
        string groupTag = d.IsCore ? MfdStrings.OpsPanel.LineCommand
            : d.IsFortify ? MfdStrings.OpsPanel.LineFortify
            : d.IsSecurity ? MfdStrings.OpsPanel.LineSecurity
            : d.IsSkill ? MfdStrings.OpsPanel.LineSkill
            : MixedTitle(FamilyName(d.Family));
        string title = groupTag + " · " + (d.IsCore ? MixedTitle(d.Name) : MixedTitle(d.Name) + " · " + MfdStrings.OpsPanel.TierTag(d.Level));
        string role = ModuleRole(in d);
        string tip = ModuleCellTip(in d);
        AvTip.Set(row.Rect, tip);
        AvTip.Set(pack.Rect, d.UsesBranchSlot ? MfdStrings.OpsPanel.PackBranchTip : MfdStrings.OpsPanel.PackDefenseTip);
        AvTip.Set(build.Rect, !hasOwnBase ? MfdStrings.Operations.PlaceFobHint : tip);

        if (c.Side == 0 || !hasOwnBase)
        {
            row.ShowControls(0);
            btnChanged |= SetButton(pack, MfdStrings.Operations.Pack, AvButtonStyle.Quiet, false);
            row.Set(title, role, OpsEconomy.FormatMoney(OpsEconomy.ModuleCostM(module)), AvState.Inert);
            return;
        }
        OpsBaseWire b = ownBase;
        if (b.TryGetModule(module, out OpsModuleWire m))
        {
            bool top = !d.IsCore && (d.Level == OpsDoctrine.MaxLevel || !b.TryGetModule(OpsDoctrine.BranchModule(d.Branch, d.Level + 1), out _));
            row.ShowControls(top ? 2 : 1);
            btnChanged |= SetButton(pack, MfdStrings.Operations.Pack, AvButtonStyle.Quiet, top && m.State != OpsService.ModuleOut && !b.Moving);
            switch (m.State)
            {
                case OpsService.ModuleStanding:
                    btnChanged |= SetButton(build, MfdStrings.Operations.Focus, AvButtonStyle.Quiet, true, AvIcon.Focus2);
                    if (BlockedBy(b, in d, out string missing)) { row.Set(title, missing, MfdStrings.OpsPanel.Wait, AvState.Caution); return; }
                    row.Set(title, role, MfdStrings.Operations.Up, AvState.Ready);
                    return;
                case OpsService.ModuleOut:
                    btnChanged |= SetButton(build, MfdStrings.OpsPanel.Track, AvButtonStyle.Default, true, AvIcon.Focus2);
                    row.Set(title, MfdStrings.Operations.TruckOutOnAMission, MfdStrings.Operations.Out, AvState.Caution);
                    return;
                case OpsService.ModuleEnRoute:
                    btnChanged |= SetButton(build, MfdStrings.OpsPanel.Track, AvButtonStyle.Default, true, AvIcon.Focus2);
                    row.Set(title, b.Moving ? MfdStrings.Operations.MovingWithTheFob : MfdStrings.Operations.TruckDrivingInFromTheRear,
                        m.Eta > c.GameTime ? Clock(m.Eta - c.GameTime) : MfdStrings.Operations.Road, AvState.Caution);
                    return;
            }
            float rebuild = OpsEconomy.RebuildCostM(module);
            bool canRebuild = !b.Moving && c.CanAffordFunds(rebuild);
            string rebuildText = OpsEconomy.FormatMoney(rebuild);
            btnChanged |= SetButton(build, MfdStrings.Operations.Rebuild(rebuildText), canRebuild ? AvButtonStyle.Primary : AvButtonStyle.Quiet, canRebuild, AvIcon.Refresh);
            string lostSub = !b.Moving && !canRebuild
                ? MfdStrings.Operations.NeedFunds(rebuildText, OpsEconomy.FormatMoney(c.FundsM))
                : MfdStrings.Operations.TruckLostRebuildForHalf + " (" + rebuildText + ")";
            row.Set(title, lostSub, MfdStrings.Operations.Lost, AvState.Danger);
            return;
        }
        byte core = b.BuiltLevels(levelScratch);
        OpsAuthority auth = c.NoFob ? OpsAuthority.Maximum : b.Authority;
        bool can = OpsDoctrine.CanBuild(core, levelScratch, module, auth, out string why);
        if (can && b.Moving) { can = false; why = MfdStrings.OpsPanel.FobOnTheMove; }
        float cost = OpsEconomy.ModuleCostM(module);
        bool afford = c.CanAffordFunds(cost);
        string costText = OpsEconomy.FormatMoney(cost);
        row.ShowControls(1);
        btnChanged |= SetButton(pack, MfdStrings.Operations.Pack, AvButtonStyle.Quiet, false);
        string buildLabel = can ? MfdStrings.Operations.Build + " " + costText : MfdStrings.Operations.Build;
        btnChanged |= SetButton(build, buildLabel, can && afford ? AvButtonStyle.Primary : AvButtonStyle.Quiet, can && afford, can ? AvIcon.Truck : AvIcon.Lock);
        string blocked = !can
            ? (d.UsesBranchSlot && !b.Moving && b.Doctrine.Built >= OpsDoctrine.Slots(core, auth)
                ? (core < OpsDoctrine.MaxLevel ? MfdStrings.OpsPanel.SlotsFullUpgrade : MfdStrings.OpsPanel.SlotsFullPack)
                : why)
            : !afford ? MfdStrings.Operations.NeedFunds(costText, OpsEconomy.FormatMoney(c.FundsM)) : "";
        AvTip.Set(build.Rect, string.IsNullOrEmpty(blocked) ? tip : blocked);
        if (!string.IsNullOrEmpty(blocked)) role = role + " · " + blocked;
        row.Set(title, role, costText, can ? (afford ? AvState.Info : AvState.Caution) : AvState.Inert);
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
        string sub = MfdStrings.OpsPanel.FobUpLine(title, fobStatus.Standing);
        if (fobStatus.Inbound > 0) sub += " · " + MfdStrings.Operations.TrucksInbound(fobStatus.Inbound);
        if (lost > 0) sub += MfdStrings.OpsPanel.LostCountSuffix(lost);
        caption = lost > 0 ? MfdStrings.OpsPanel.RebuildAvailable : fobStatus.Inbound > 0 ? MfdStrings.Operations.Inbound : MfdStrings.Operations.Online;
        state = lost > 0 ? AvState.Danger : fobStatus.Inbound > 0 ? AvState.Caution : AvState.Ready;
        if (fobStatus.Inbound == 0) value = lost > 0 ? MfdStrings.Operations.Lost : MfdStrings.OpsPanel.TierTag(fobStatus.StandingCore);
        return sub;
    }

    private void BindFobFooter(in Ctx c)
    {
        if (!hasOwnBase)
        {
            if (c.NoFob)
            {
                Console.Footer.Set(MfdStrings.OpsPanel.NoFobCheatActive, AvState.Caution);
                return;
            }
            float found = OpsEconomy.FoundCost;
            bool canFound = c.CanAffordFunds(found);
            Console.Footer.Set(canFound ? ""
                : MfdStrings.Operations.NeedFundsToFound(OpsEconomy.FormatMoney(found), OpsEconomy.FormatMoney(c.FundsM)),
                canFound ? AvState.Info : AvState.Caution);
            return;
        }
        switch (fobStatus.Phase)
        {
            case WarOpsBasePhase.Moving: Console.Footer.Set(MfdStrings.Operations.FooterMoving, AvState.Caution); break;
            case WarOpsBasePhase.SettingUp: Console.Footer.Set(MfdStrings.Operations.FooterSettingUp, AvState.Caution); break;
            case WarOpsBasePhase.Wrecked: Console.Footer.Set(MfdStrings.Operations.EveryModuleLost, AvState.Danger); break;
            default:
                if (ownBase.DefendersTotal > 0 && ownBase.DefendersAlive < ownBase.DefendersTotal)
                    Console.Footer.Set(MfdStrings.OpsPanel.DefensesDamagedFooter(ownBase.DefendersAlive, ownBase.DefendersTotal), AvState.Caution);
                else
                    Console.Footer.Set("", AvState.Ready);
                break;
        }
    }

    private string ModuleRole(in OpsModuleDef d)
    {
        string opRate = OpsEconomy.FormatOpRate(OpsEconomy.ModuleOpPerMin(d.Module)) + " OP";
        if (d.IsSkill)
        {
            string tierNote = d.Level == OpsDoctrine.MaxLevel ? MfdStrings.OpsPanel.Tier3Bonus : string.Empty;
            return OpsSkillPerks.Describe(OpsSkillPerks.Grants(d.Module)) + " · " + opRate + tierNote;
        }
        if (d.IsCore)
        {
            string slots = MfdStrings.OpsPanel.BranchSlotsLabel(OpsDoctrine.Slots(d.Level, Authority));
            string cap = MfdStrings.OpsPanel.OpCapLabel(Mathf.RoundToInt(OpsEconomy.OpCap(d.Level)).ToString(CultureInfo.InvariantCulture));
            return d.Module switch
            {
                OpsModule.CommandPost => MfdStrings.OpsPanel.CoreRoleSummary(slots, opRate, cap, MfdStrings.OpsPanel.CoreL1Detail),
                OpsModule.LogisticsHub => MfdStrings.OpsPanel.CoreRoleSummary(slots, opRate, cap, MfdStrings.OpsPanel.CoreL2Detail),
                _ => MfdStrings.OpsPanel.CoreRoleSummary(slots, opRate, cap, MfdStrings.OpsPanel.CoreL3Detail),
            };
        }
        if (d.IsDefense)
        {
            string tierNote = d.Level == OpsDoctrine.MaxLevel ? MfdStrings.OpsPanel.Tier3Bonus : string.Empty;
            return d.Role + tierNote + MfdStrings.OpsPanel.NoBranchSlotSuffix;
        }

        string role = d.Role;
        if (d.Level == OpsDoctrine.MaxLevel) role += MfdStrings.OpsPanel.Tier3Bonus;
        var actions = OpsDefinitions.AllActions;
        for (int i = 0; i < actions.Count; i++)
        {
            OpsActionDef action = actions[i];
            if (!action.Enabled || action.Family != d.Family || action.MinTier != d.Level) continue;
            role += " · " + MixedTitle(action.Label);
        }
        return role;
    }

    private string ModuleCellTip(in OpsModuleDef d)
    {
        string build = OpsEconomy.FormatMoney(OpsEconomy.ModuleCostM(d.Module));
        string rebuild = OpsEconomy.FormatMoney(OpsEconomy.RebuildCostM(d.Module));
        string opRate = OpsEconomy.FormatOpRate(OpsEconomy.ModuleOpPerMin(d.Module)) + " OP";
        string tierTag = d.IsCore
            ? MfdStrings.OpsPanel.CoreTierTag(Mathf.RoundToInt(OpsEconomy.OpCap(d.Level)).ToString(CultureInfo.InvariantCulture))
            : d.Level == OpsDoctrine.MaxLevel ? MfdStrings.OpsPanel.Tier3Capstone : string.Empty;
        return MfdStrings.OpsPanel.ModuleTip(MixedTitle(d.Name), d.Level.ToString(CultureInfo.InvariantCulture), build, rebuild, opRate, tierTag, ModuleRole(in d));
    }

    // A parked truck can be present without its ability if a lower tier has been lost or is still inbound.
    private static bool BlockedBy(OpsBaseWire b, in OpsModuleDef d, out string why)
    {
        int standing = d.IsCore ? b.Doctrine.Core : b.Doctrine.LevelOf(d.Branch);
        why = string.Empty;
        if (standing + 1 >= d.Level) return false;
        OpsModule missing = d.IsCore ? OpsDoctrine.Core(standing + 1) : OpsDoctrine.BranchModule(d.Branch, standing + 1);
        if (!b.TryGetModule(missing, out OpsModuleWire wire)) return false;
        why = MfdStrings.OpsPanel.BlockedByPrefix(wire.State == OpsService.ModuleLost, MixedTitle(OpsDoctrine.Def(missing).Name));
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
