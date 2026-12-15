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

internal sealed partial class OpsSitesPanel
{
    /// <summary>
    /// Live top-down vector schematic of the player's radial FOB compound: concentric ring roads, adaptive 12-sided
    /// fortified perimeter, perimeter defense positions, module nodes colored by state, and selection bracket.
    /// </summary>
    private sealed class FobCompoundDiagram : AvPart
    {
        private readonly AvFrame frame;
        private readonly AvVector vector;
        private readonly TMP_Text headerTag, frontTag, footerTag;
        private readonly List<OpsPlot> plotScratch = new List<OpsPlot>(20);
        private readonly List<OpsDefenseSlot> defScratch = new List<OpsDefenseSlot>(16);
        private OpsBaseWire currentBase;
        private OpsModule selectedModule;
        private bool hover;
        private AvSlot lastSlot;

        public FobCompoundDiagram(RectTransform parent, Action onClick)
        {
            Rect = AvLay.Child(parent, "FobCompoundDiagram");
            frame = AvFrame.Add(Rect, "Frame", default);
            frame.Radius = 0f;
            frame.Stroke = 1f;
            frame.Bracket = 6f;
            AvLay.Fill(frame.rectTransform);

            vector = AvVector.Create(Rect, "Schematic", 512);

            headerTag = AvText.Make(Rect, "Header", AvTextRole.Label, "LAYOUT", TextAlignmentOptions.TopLeft);
            headerTag.raycastTarget = false;
            AvText.Fit(headerTag, false);

            frontTag = AvText.Make(Rect, "Front", AvTextRole.Label, "▲", TextAlignmentOptions.Top);
            frontTag.raycastTarget = false;
            AvText.Fit(frontTag, false);

            footerTag = AvText.Make(Rect, "Footer", AvTextRole.Label, "RADIAL", TextAlignmentOptions.BottomRight);
            footerTag.raycastTarget = false;
            AvText.Fit(footerTag, false);

            if (onClick != null)
            {
                AvHit hit = AvHit.On(frame);
                hit.Hover = h => { hover = h; Restyle(); };
                hit.Click = _ => onClick();
            }
            AvTip.Set(Rect, "Live center-out radial FOB blueprint (click to center map on FOB).");
            Restyle();
        }

        public void Bind(OpsBaseWire b, OpsModule selected)
        {
            currentBase = b;
            selectedModule = selected;
            if (b == null)
            {
                AvText.Set(headerTag, "PLAN");
                AvText.Set(footerTag, "RADIAL");
            }
            else
            {
                int rings = 0;
                for (int i = 0; i < b.Modules.Length; i++)
                    if (b.Modules[i].PlotRing > rings) rings = b.Modules[i].PlotRing;
                AvText.Set(headerTag, "R" + rings.ToString(CultureInfo.InvariantCulture));
                AvText.Set(footerTag, b.Modules.Length.ToString(CultureInfo.InvariantCulture) + " MOD");
            }
            Redraw();
        }

        public override float Measure(float width) => Mathf.Clamp(width, 96f, 118f);

        public override void Place(AvSlot s)
        {
            base.Place(s);
            lastSlot = s;
            AvLay.Place(headerTag.rectTransform, 5f, 3f, s.W * 0.45f, 14f);
            AvLay.Place(frontTag.rectTransform, s.W * 0.35f, 2f, s.W * 0.30f, 14f);
            AvLay.Place(footerTag.rectTransform, s.W * 0.35f, s.H - 16f, s.W * 0.60f - 5f, 14f);
            Redraw();
        }

        public override void Restyle()
        {
            Color bg = AvStyleHost.FuiColor("surface-sunken", AvInk.Ground);
            Color edge = hover ? AvInk.Select.WithAlpha(0.75f) : AvInk.Hairline;
            frame.Paint(bg, edge);
            headerTag.color = AvInk.Dim;
            frontTag.color = currentBase != null ? AvInk.Select : AvInk.Dim;
            footerTag.color = AvInk.Dim;
            Redraw();
        }

        private void Redraw()
        {
            if (vector == null || vector.Buffer == null || lastSlot.W < 24f || lastSlot.H < 24f) return;
            AvQuadBuffer buf = vector.Buffer;
            buf.Clear();

            float w = lastSlot.W, h = lastSlot.H;
            float cx = w * 0.5f, cy = h * 0.5f;
            float availR = Mathf.Min(w, h) * 0.37f;

            Rgba gridCol = AvInk.Hairline.WithAlpha(0.55f).ToRgba();
            Rgba dimCol = AvInk.Dim.WithAlpha(0.65f).ToRgba();
            Rgba readyCol = AvInk.State(AvState.Ready).ToRgba();
            Rgba infoCol = AvInk.State(AvState.Info).ToRgba();
            Rgba cautionCol = AvInk.State(AvState.Caution).ToRgba();
            Rgba dangerCol = AvInk.State(AvState.Danger).ToRgba();
            Rgba selCol = AvInk.Select.ToRgba();

            plotScratch.Clear();
            byte fort = 0, sec = 0;
            if (currentBase != null && currentBase.Modules != null)
            {
                for (int i = 0; i < currentBase.Modules.Length; i++) plotScratch.Add(currentBase.Modules[i].Plot);
                fort = currentBase.Doctrine.Fortify;
                sec = currentBase.Doctrine.Security;
            }
            else
            {
                // Preview schematic when no FOB is deployed yet: central hub.
                plotScratch.Add(new OpsPlot(OpsModule.CommandPost, 0, 1, OpsBaseLayout.HubTruckX, OpsBaseLayout.HubTruckZ, 0f));
            }

            Span<(float X, float Z)> poly = stackalloc (float X, float Z)[OpsBaseLayout.PerimeterSides];
            OpsBaseLayout.PerimeterPolygon(plotScratch, poly);

            float maxExtent = 54f;
            for (int i = 0; i < OpsBaseLayout.PerimeterSides; i++)
            {
                float r = Mathf.Sqrt(poly[i].X * poly[i].X + poly[i].Z * poly[i].Z);
                if (r > maxExtent) maxExtent = r;
            }
            float scale = availR / (maxExtent + 12f);

            // Subtle concentric ring-road guides and N/S entry spine ticks.
            float r1 = OpsBaseLayout.Ring1RoadR * scale;
            float r2 = OpsBaseLayout.Ring2RoadR * scale;
            AvStrokes.Ring(buf, cx, cy, r1, 24, 0.9f, gridCol);
            if (r2 < availR * 0.95f)
                AvStrokes.DashedRing(buf, cx, cy, r2, 24, 0.45f, 0.8f, gridCol.WithAlpha(0.45f));

            float northY = cy + poly[0].Z * scale;
            float southY = cy + poly[6].Z * scale;
            AvStrokes.Line(buf, cx, southY - 4f, cx, southY + 3f, 1.0f, dimCol);
            AvStrokes.Line(buf, cx, northY - 3f, cx, northY + 5f, 1.2f, currentBase != null ? selCol : dimCol);

            // Outer Security air-defense umbrella hint.
            if (sec > 0)
            {
                Rgba secRing = (sec >= 3 ? readyCol : infoCol).WithAlpha(0.32f + 0.14f * sec);
                AvStrokes.DashedRing(buf, cx, cy, availR * 0.98f, 28, 0.55f, 1.0f, secRing);
            }

            // Adaptive 12-sided perimeter polygon styled by Fortification level.
            Rgba perimCol = currentBase == null ? dimCol
                : fort >= 3 ? readyCol
                : fort == 2 ? infoCol
                : fort == 1 ? infoCol.WithAlpha(0.82f)
                : dimCol;
            float perimW = fort >= 3 ? 1.8f : fort == 2 ? 1.5f : 1.1f;
            for (int i = 0; i < OpsBaseLayout.PerimeterSides; i++)
            {
                int next = (i + 1) % OpsBaseLayout.PerimeterSides;
                float x0 = cx + poly[i].X * scale, y0 = cy + poly[i].Z * scale;
                float x1 = cx + poly[next].X * scale, y1 = cy + poly[next].Z * scale;
                // Keep gate openings legible at edges 11->0 (North) and 5->6 (South); highlight enemy wall breaches in danger red.
                bool gateEdge = i == 11 || i == 5;
                bool breached = currentBase != null && ((currentBase.BreachedMask >> i) & 1) != 0;
                if (breached)
                    AvStrokes.DashedLine(buf, x0, y0, x1, y1, 2.5f, 3.0f, perimW + 0.4f, dangerCol);
                else if (fort == 0 || currentBase == null)
                    AvStrokes.DashedLine(buf, x0, y0, x1, y1, 3.5f, 2.5f, 1.0f, perimCol);
                else if (gateEdge)
                    AvStrokes.DashedLine(buf, x0, y0, x1, y1, 4.5f, 2.5f, perimW, selCol.WithAlpha(0.85f));
                else
                    AvStrokes.Line(buf, x0, y0, x1, y1, perimW, perimCol);

                if (fort >= 2 && (i == 1 || i == 4 || i == 7 || i == 10))
                    AvStrokes.Diamond(buf, x0, y0, fort >= 3 ? 3.2f : 2.3f, 1.2f, perimCol);
            }

            // Live perimeter defender pips around polygon.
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
                    AvStrokes.Diamond(buf, dx, dy, ds.IsBuilding ? 2.1f : 2.8f, 1.1f, dCol);
                }
            }

            // Central Command Hub emblem at (0, 0).
            Rgba hubCol = currentBase == null ? dimCol : currentBase.Moving ? cautionCol : readyCol;
            AvStrokes.Diamond(buf, cx, cy, 4.2f, 1.4f, hubCol);

            // Plot every module at its real radial position.
            bool selectedDrawn = false;
            if (currentBase != null && currentBase.Modules != null)
            {
                for (int i = 0; i < currentBase.Modules.Length; i++)
                {
                    OpsModuleWire m = currentBase.Modules[i];
                    float mx = m.PlotRing == 0 ? cx : cx + m.PlotX * scale;
                    float my = m.PlotRing == 0 ? cy : cy + m.PlotZ * scale;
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
                            buf.Add(mx - 2.6f, my - 2.6f, mx + 2.6f, my - 2.6f, mx + 2.6f, my + 2.6f, mx - 2.6f, my + 2.6f, mc, mc, mc, mc);
                        }
                    }

                    if ((OpsModule)m.Module == selectedModule)
                    {
                        selectedDrawn = true;
                        AvStrokes.Bracket(buf, mx - 6.5f, my - 6.5f, 13f, 13f, 3.5f, 1.4f, selCol);
                    }
                }
            }

            // If an unbuilt module is selected, pulse a subtle ring preview marker on the expansion ring.
            if (!selectedDrawn && currentBase != null)
            {
                float previewR = plotScratch.Count <= 6 ? OpsBaseLayout.Ring1PadR * scale : OpsBaseLayout.Ring2PadR * scale;
                AvStrokes.DashedRing(buf, cx, cy, Mathf.Min(previewR, availR * 0.85f), 20, 0.4f, 1.0f, selCol.WithAlpha(0.55f));
            }

            vector.Commit();
        }
    }

    /// <summary>
    /// Top FOB hero card combining the live radial blueprint diagram, base status, 3-pill defense posture
    /// telemetry (Fortification, Security, Garrison), and Focus / Relocate / Reinforce commands.
    /// </summary>
    private sealed class FobHeroOverview : AvPart
    {
        private const float DiagramSize = 114f, ColGap = 10f, TelemetryH = 24f, BtnH = 26f;

        private readonly FobCompoundDiagram diagram;
        private readonly TMP_Text icon, title, sub, pillText;
        private readonly AvFrame pill;
        private readonly AvFrame[] statFrames = new AvFrame[3];
        private readonly TMP_Text[] statIcons = new TMP_Text[3];
        private readonly TMP_Text[] statTexts = new TMP_Text[3];
        private readonly AvState[] statStates = new AvState[3];
        private readonly AvControl focusBtn, siteBtn, reinforceBtn;
        private AvState headerState = AvState.Inert;
        private bool showDeployedLayout, showReinforce, armed;
        private AvSlot lastSlot;

        public FobHeroOverview(RectTransform parent, OpsSitesPanel panel)
        {
            Rect = AvLay.Child(parent, "FobHeroOverview");
            diagram = new FobCompoundDiagram(Rect, panel.FocusBase);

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
            reinforceBtn = AvControl.Make(Rect, new AvControl.Spec("REINFORCE", panel.OnReinforce, AvButtonStyle.Quiet, AvIcon.Refresh));
            reinforceBtn.SingleLine();
            reinforceBtn.gameObject.SetActive(false);

            AvTip.Set(focusBtn.Rect, "Center the map on your deployed FOB.");
            Restyle();
        }

        public void BindBlueprint(OpsBaseWire b, OpsModule selected) => diagram.Bind(b, selected);

        public void Bind(OpsSitesPanel panel, in Ctx c, ref bool btnChanged)
        {
            float found = EffectiveCost(c.Side, OpsDoctrine.FoundCost);
            float move = EffectiveCost(c.Side, OpsDoctrine.RelocateCost);
            float reinforceCost = EffectiveCost(c.Side, OpsDoctrine.ReinforceCost);
            bool canFound = c.Side != 0 && c.HasPool && c.Balance >= found;
            armed = panel.pick == Pick.Found || panel.pick == Pick.Move;

            AvTip.Set(siteBtn.Rect, armed ? "Cancel placement."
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
                btnChanged |= SetButton(focusBtn, MfdStrings.Operations.Focus, AvButtonStyle.Quiet, false);
                bool placing = panel.pick == Pick.Found;
                btnChanged |= placing
                    ? SetButton(siteBtn, MfdStrings.Operations.Cancel, AvButtonStyle.Default, true, AvIcon.X)
                    : SetButton(siteBtn, MfdStrings.Operations.PlaceFobFormat(Cost(found)), canFound ? AvButtonStyle.Primary : AvButtonStyle.Default, canFound, AvIcon.MapPin);
                string hint = placing ? MfdStrings.Operations.RightClickOpenLevelGroundInYourTerritory
                    : c.NoFob ? "Optional (NO-FOB active) · radial compound on open friendly ground at least 2.5 km from airfields"
                    : canFound ? "Radial center-out compound · open friendly ground at least 2.5 km from airfields"
                    : MfdStrings.Operations.NeedPoolToFound(Cost(found), Mathf.FloorToInt(c.Balance).ToString(CultureInfo.InvariantCulture) + "P");
                SetHeader(MfdStrings.Operations.NoFobDeployed, hint, placing ? Cost(found) : "", canFound ? AvState.Info : AvState.Caution);
                panel.baseCard.SetHighlight(Color.clear, AvInk.State(canFound ? AvState.Info : AvState.Caution));
                panel.fobSection.SetCaption(placing ? MfdStrings.Operations.Placing : c.NoFob ? "OPTIONAL" : "");
                return;
            }

            OpsBaseWire b = panel.ownBase;
            string subText = panel.BaseStatus(b, c.GameTime, out string value, out AvState st, out string caption);
            bool canMove = !b.Moving && c.HasPool && c.Balance >= move;
            btnChanged |= SetButton(focusBtn, MfdStrings.Operations.Focus, AvButtonStyle.Quiet, true);
            btnChanged |= panel.pick == Pick.Move
                ? SetButton(siteBtn, MfdStrings.Operations.Cancel, AvButtonStyle.Default, true, AvIcon.X)
                : SetButton(siteBtn, MfdStrings.Operations.Move(Cost(move)), AvButtonStyle.Default, canMove, AvIcon.MapPin);

            // Reinforce button appears whenever Fortification or Security is built (restores dead defenders & seals breached walls).
            OpsDoctrineState d = b.Doctrine;
            int breachCount = 0;
            for (int e = 0; e < OpsBaseLayout.PerimeterSides; e++) if (((b.BreachedMask >> e) & 1) != 0) breachCount++;
            bool hasDefenses = d.Fortify > 0 || d.Security > 0;
            bool needReinforce = (b.DefendersTotal > 0 && b.DefendersAlive < b.DefendersTotal) || breachCount > 0;
            bool canReinforce = hasDefenses && !b.Moving && c.HasPool && c.Balance >= reinforceCost;
            if (showReinforce != hasDefenses)
            {
                showReinforce = hasDefenses;
                reinforceBtn.gameObject.SetActive(hasDefenses);
                btnChanged = true;
            }
            if (hasDefenses)
            {
                string rLabel = "REINF " + Cost(reinforceCost);
                AvButtonStyle rStyle = needReinforce && canReinforce ? AvButtonStyle.Primary : AvButtonStyle.Quiet;
                btnChanged |= SetButton(reinforceBtn, rLabel, rStyle, canReinforce, AvIcon.Refresh);
                AvTip.Set(reinforceBtn.Rect, breachCount > 0
                    ? $"Seal {breachCount} perimeter wall breach(es), restore destroyed defenses, and repair surviving trucks ({Cost(reinforceCost)})."
                    : needReinforce
                        ? $"Restore {b.DefendersTotal - b.DefendersAlive} destroyed perimeter defense(s) and field-repair surviving trucks ({Cost(reinforceCost)})."
                        : $"Repair damaged FOB trucks & perimeter defenders to full strength ({Cost(reinforceCost)}).");
            }

            // 3 defense telemetry pills: Fortify (+ wall breach alert), Security, Live Garrison.
            string fortVal = breachCount > 0
                ? $"F{d.Fortify} · {breachCount} BR"
                : "FORT L" + d.Fortify.ToString(CultureInfo.InvariantCulture);
            AvState fortSt = breachCount > 0 ? AvState.Danger
                : d.Fortify >= 3 ? AvState.Ready
                : d.Fortify > 0 ? AvState.Info
                : AvState.Inert;
            SetStat(0, fortVal, fortSt,
                breachCount > 0
                    ? $"Fortification L{d.Fortify}: {breachCount} perimeter wall facet(s) breached by enemy fire! Press REINF to seal."
                    : d.Fortify switch
                    {
                        0 => "Fortification L0: Unfortified camp. Build Perimeter Wire for walls, gates, and 2× MG nests.",
                        1 => "Fortification L1 (Perimeter Wire): Wire/berms, 4 watchtowers, 2× live MG nests (15% blast mitigation).",
                        2 => "Fortification L2 (HESCO Bastions): HESCO walls, pillboxes, 2× 23mm AAA + ATGM (35% blast mitigation).",
                        _ => "Fortification L3 (Hardened Bastion): T-walls, heavy gates, 2× MANPADS + ATGM (55% blast mitigation + auto repair).",
                    });
            SetStat(1, "SEC L" + d.Security.ToString(CultureInfo.InvariantCulture),
                d.Security >= 3 ? AvState.Ready : d.Security > 0 ? AvState.Info : AvState.Inert,
                d.Security switch
                {
                    0 => "Security L0: No air defense. Build SHORAD Battery to deploy live AA units.",
                    1 => "Security L1 (SHORAD Battery): Live SPAAG + AA truck picket guarding the compound.",
                    2 => "Security L2 (SAM & Radar Net): Live mobile SAM launcher + early-warning radar.",
                    _ => "Security L3 (C-RAM / IADS Shield): Live C-RAM point defense + SPAAG2 interceptor.",
                });
            string garrVal = b.DefendersTotal > 0
                ? b.DefendersAlive.ToString(CultureInfo.InvariantCulture) + "/" + b.DefendersTotal.ToString(CultureInfo.InvariantCulture) + " DEF"
                : "0 DEF";
            AvState garrSt = b.DefendersTotal == 0 ? AvState.Inert
                : b.DefendersAlive == 0 ? AvState.Danger
                : b.DefendersAlive < b.DefendersTotal ? AvState.Caution
                : AvState.Ready;
            SetStat(2, garrVal, garrSt,
                b.DefendersTotal == 0
                    ? "Perimeter Garrison: 0 live emplacements/escorts deployed."
                    : $"Perimeter Garrison: {b.DefendersAlive} of {b.DefendersTotal} live emplacements & security escorts operational.");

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
            AvText.Set(title, t ?? string.Empty);
            AvText.Set(sub, s ?? string.Empty);
            string b = badge ?? string.Empty;
            bool hasBadge = b.Length > 0;
            AvText.Set(pillText, b);
            pill.gameObject.SetActive(hasBadge);
            pillText.gameObject.SetActive(hasBadge);
            if (headerState != st)
            {
                headerState = st;
                PaintHeader();
            }
            if (lastSlot.W > 0f) Place(lastSlot);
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
            float diagW = Mathf.Min(DiagramSize, s.W * 0.30f);
            diagram.Place(new AvSlot(0f, 0f, diagW, s.H));

            float rx = diagW + ColGap;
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
            int btnCount = showReinforce ? 3 : 2;
            const float bGap = 5f;
            float bw = AvFlowMath.ColumnWidth(rw, btnCount, bGap);
            AvLay.Place(focusBtn.Rect, rx, btnY, bw, BtnH);
            AvLay.Place(siteBtn.Rect, rx + bw + bGap, btnY, bw, BtnH);
            if (showReinforce)
                AvLay.Place(reinforceBtn.Rect, rx + 2f * (bw + bGap), btnY, bw, BtnH);
        }

        public override void Restyle()
        {
            diagram.Restyle();
            PaintHeader();
            for (int i = 0; i < 3; i++) PaintStat(i);
            focusBtn.Restyle();
            siteBtn.Restyle();
            reinforceBtn.Restyle();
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
            Color bg = st == AvState.Inert ? AvStyleHost.FuiColor("surface-sunken", AvInk.Ground) : col.WithAlpha(0.11f);
            statFrames[idx].Paint(bg, Color.clear);
            statFrames[idx].SetLeftBar(2f, st == AvState.Inert ? AvInk.Hairline : col);
            statIcons[idx].color = col;
            statTexts[idx].color = st == AvState.Inert ? AvInk.Dim : AvInk.Ink;
        }
    }

    // Two-zone development board: Compound & Defense (Core, Fortify, Security — no branch slots) followed by
    // OPS & Wing Branches (Space, Cyber, SOF, Fires, Skill — share branch slots). Only the detail row dispatches trucks.
    private sealed class GrowthBoard : AvPart
    {
        private const float RowHeight = 28f, Gap = 3f, BandHeaderH = 18f, BandGap = 7f;
        // Visual display order maps indices of the 8 row groups cleanly into the two zones.
        private static readonly int[] VisualOrder = { TabFob, TabFortify, TabSecurity, TabSpace, TabCyber, TabSof, TabFires, TabSkill };
        private const int DefenseRowCount = 3;

        private static readonly string[] Lines = { "Core", "Space", "Cyber", "SOF", "Fires", "Fortify", "Security", "Skill" };
        private readonly TMP_Text bandDefenseLabel, bandBranchLabel, bandBranchSlots;
        private readonly UnityEngine.UI.Image bandDefenseRule, bandBranchRule;
        private readonly TMP_Text[] icons = new TMP_Text[RowGroups], labels = new TMP_Text[RowGroups];
        private readonly UnityEngine.UI.Image[] tracks = new UnityEngine.UI.Image[RowGroups];
        private readonly AvControl[,] cells = new AvControl[RowGroups, Levels];
        private readonly AvState[,] states = new AvState[RowGroups, Levels];
        private readonly AvIcon[,] symbols = new AvIcon[RowGroups, Levels];
        private int selectedTab = TabFob, selectedLevel = 1;
        public readonly OpsBadgeRow Detail;
        public readonly AvControl Build, Pack;

        public OpsModule SelectedModule => ModuleAt(selectedTab, selectedLevel);

        public GrowthBoard(RectTransform parent, OpsSitesPanel panel)
        {
            Rect = AvLay.Child(parent, "FOB development");

            bandDefenseLabel = AvText.Make(Rect, "BandDef", AvTextRole.Label, "COMPOUND & DEFENSE · CORE-GATED", TextAlignmentOptions.MidlineLeft);
            bandDefenseRule = AvLay.Solid(Rect, "BandDefRule", Color.clear);
            bandBranchLabel = AvText.Make(Rect, "BandOps", AvTextRole.Label, "OPS & WING BRANCHES", TextAlignmentOptions.MidlineLeft);
            bandBranchSlots = AvText.Make(Rect, "BandSlots", AvTextRole.Label, "--", TextAlignmentOptions.MidlineRight);
            bandBranchRule = AvLay.Solid(Rect, "BandOpsRule", Color.clear);
            AvText.Fit(bandDefenseLabel, false);
            AvText.Fit(bandBranchLabel, false);
            AvText.Fit(bandBranchSlots, false);

            for (int t = 0; t < RowGroups; t++)
            {
                tracks[t] = AvLay.Solid(Rect, "BranchTrack", Color.clear);
                icons[t] = AvIcons.Make(Rect, TabIcon(t), 14f, AvInk.Dim);
                labels[t] = AvText.Make(Rect, "Line", AvTextRole.Head, Lines[t]);
                AvText.Fit(labels[t], false);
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
            OpsModule.CommandPost => "Command",
            OpsModule.LogisticsHub => "Logistics",
            OpsModule.FortifiedFob => "HQ Bunker",
            OpsModule.PerimeterWire => "Wire",
            OpsModule.HescoWalls => "HESCO",
            OpsModule.HardenedBastion => "Bastion",
            OpsModule.ShoradPost => "SHORAD",
            OpsModule.SamRadarScreen => "SAM Net",
            OpsModule.CramAirShield => "C-RAM",
            OpsModule.GroundStation => "Uplink",
            OpsModule.TrackingArray => "Tracking",
            OpsModule.LaunchComplex => "Launch",
            OpsModule.EwDetachment => "EW Team",
            OpsModule.NetworkCell => "Network",
            OpsModule.DataCenter => "Data Ctr",
            OpsModule.TeamHide => "Hide",
            OpsModule.AirCell => "Air Cell",
            OpsModule.StrikeCell => "Strike",
            OpsModule.FireDirection => "Direction",
            OpsModule.PrecisionCell => "Precision",
            OpsModule.AidStation => "Aid Stn",
            OpsModule.FlightSchool => "School",
            OpsModule.TacticsCell => "Tactics",
            _ => MixedTitle(OpsDoctrine.Def(module).Name),
        };

        public void Bind(OpsSitesPanel panel, in Ctx c, ref bool changed)
        {
            OpsBaseWire b = panel.ownBase;
            byte core = b != null ? b.BuiltLevels(panel.levelScratch) : (byte)0;
            OpsAuthority auth = c.NoFob ? OpsAuthority.Maximum : b != null ? b.Authority : OpsAuthority.Cleared;
            int totalSlots = b != null ? OpsDoctrine.Slots(core, auth) : 0;
            int free = b != null ? totalSlots - b.Doctrine.Built : 0;
            string slotCap = b == null ? "" : free == 1 ? "1 FREE SLOT"
                : free > 0 ? free.ToString(CultureInfo.InvariantCulture) + " FREE SLOTS" : "SLOTS FULL";
            panel.pathSection.SetCaption(slotCap);
            AvText.Set(bandBranchSlots, b == null ? "REQUIRES FOB"
                : b.Doctrine.Built.ToString(CultureInfo.InvariantCulture) + "/" + totalSlots.ToString(CultureInfo.InvariantCulture) + " SLOTS");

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
                    cell.Flat = state == AvState.Inert;
                    states[tab, i] = state;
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
            float left = Mathf.Clamp(s.W * 0.20f, 78f, 92f);
            float w = AvFlowMath.ColumnWidth(s.W - left, Levels, Gap);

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
                AvBind.Place(tracks[t].rectTransform, left, y, s.W - left, RowHeight);
                AvLay.Place(icons[t].rectTransform, 4f, y + (RowHeight - 14f) * 0.5f, 14f, 14f);
                AvLay.Place(labels[t].rectTransform, 23f, y, left - 27f, RowHeight);
                for (int i = 0; i < Levels; i++)
                    AvLay.Place(cells[t, i].Rect, left + i * (w + Gap), y, w, RowHeight);
                y += RowHeight + Gap;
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
            bandDefenseLabel.color = AvInk.Dim;
            bandBranchLabel.color = AvInk.Dim;
            bandBranchSlots.color = AvInk.Select;
            bandDefenseRule.color = AvInk.Hairline.WithAlpha(0.65f);
            bandBranchRule.color = AvInk.Hairline.WithAlpha(0.65f);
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
            trackBtn = AvControl.Make(Rect, new AvControl.Spec("TRACK", () =>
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
                    sb.Append(MixedTitle(d.Name)).Append(" (").Append(rem > 0f ? Clock(rem) : "arriving").Append(')');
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
            if (b.Moving)
            {
                float eta = b.Until > gameTime ? b.Until - gameTime : 0f;
                string txt = "Convoy relocating" + (eta > 0f ? " · ETA " + Clock(eta) : "") + (inbound > 0 ? " (" + inbound + " trucks)" : "");
                AvText.Set(summary, txt);
                nextState = AvState.Caution;
            }
            else if (inbound > 0)
            {
                AvText.Set(summary, "Inbound: " + sb);
                nextState = AvState.Caution;
            }
            else if (outbound > 0)
            {
                AvText.Set(summary, outbound + (outbound == 1 ? " detachment" : " detachments") + " deployed in field" + (lost > 0 ? " · " + lost + " lost" : ""));
                nextState = AvState.Info;
            }
            else if (lost > 0)
            {
                AvText.Set(summary, lost + (lost == 1 ? " module" : " modules") + " lost · select above to rebuild for 50%");
                nextState = AvState.Danger;
            }
            else if (deadDefs > 0)
            {
                AvText.Set(summary, deadDefs + (deadDefs == 1 ? " defense position" : " defense positions") + " destroyed · click REINF above to restore");
                nextState = AvState.Caution;
            }
            else
            {
                string defNote = b.DefendersTotal > 0 ? $" · {b.DefendersAlive}/{b.DefendersTotal} perimeter defenses up" : "";
                AvText.Set(summary, "All " + b.Modules.Length + " FOB modules parked" + defNote);
                nextState = AvState.Ready;
            }

            trackBtn.gameObject.SetActive(hasTrack);
            trackBtn.Interactable = hasTrack;
            AvTip.Set(Rect, summary.text);
            if (nextState != state) { state = nextState; Restyle(); }
            Changed();
        }

        public override float Measure(float width) =>
            Mathf.Max(30f, AvText.Height(summary, Mathf.Max(40f, width - (hasTrack ? 112f : 40f))) + 12f);

        public override void Place(AvSlot s)
        {
            base.Place(s);
            AvLay.Place(icon.rectTransform, 10f, (s.H - 14f) * 0.5f, 14f, 14f);
            float btnW = hasTrack ? 74f : 0f;
            float textW = Mathf.Max(20f, s.W - 38f - (hasTrack ? btnW + 8f : 0f));
            AvLay.Place(summary.rectTransform, 30f, 4f, textW, s.H - 8f);
            if (hasTrack) AvLay.Place(trackBtn.Rect, s.W - btnW - 8f, (s.H - 24f) * 0.5f, btnW, 24f);
        }

        public override void Restyle()
        {
            Color st = state == AvState.Inert ? AvInk.Dim : AvInk.State(state);
            frame.Paint(AvStyleHost.FuiColor("surface-sunken", AvInk.Ground), Color.clear);
            frame.SetLeftBar(2f, st);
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
        string groupTag = d.IsCore ? "Core"
            : d.IsFortify ? "Fortify"
            : d.IsSecurity ? "Security"
            : d.IsSkill ? "Skill"
            : MixedTitle(FamilyName(d.Family));
        string title = groupTag + " · " + (d.IsCore ? MixedTitle(d.Name) : MixedTitle(d.Name) + " · L" + d.Level.ToString(CultureInfo.InvariantCulture));
        string role = ModuleRole(in d);
        AvTip.Set(row.Rect, role);
        AvTip.Set(pack.Rect, d.UsesBranchSlot ? "Pack the highest tier to free a branch slot." : "Pack the highest defense tier.");
        AvTip.Set(build.Rect, !hasOwnBase ? MfdStrings.Operations.PlaceFobHint : role);

        if (c.Side == 0 || !hasOwnBase)
        {
            row.ShowControls(0);
            btnChanged |= SetButton(pack, MfdStrings.Operations.Pack, AvButtonStyle.Quiet, false);
            row.Set(title, role, Cost(EffectiveCost(c.Side, d.Cost)), AvState.Inert);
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
                    if (BlockedBy(b, in d, out string missing)) { row.Set(title, missing, "WAIT", AvState.Caution); return; }
                    row.Set(title, role, MfdStrings.Operations.Up, AvState.Ready);
                    return;
                case OpsService.ModuleOut:
                    btnChanged |= SetButton(build, "TRACK", AvButtonStyle.Default, true, AvIcon.Focus2);
                    row.Set(title, MfdStrings.Operations.TruckOutOnAMission, MfdStrings.Operations.Out, AvState.Caution);
                    return;
                case OpsService.ModuleEnRoute:
                    btnChanged |= SetButton(build, "TRACK", AvButtonStyle.Default, true, AvIcon.Focus2);
                    row.Set(title, b.Moving ? MfdStrings.Operations.MovingWithTheFob : MfdStrings.Operations.TruckDrivingInFromTheRear,
                        m.Eta > c.GameTime ? Clock(m.Eta - c.GameTime) : MfdStrings.Operations.Road, AvState.Caution);
                    return;
            }
            float rebuild = EffectiveCost(c.Side, d.Cost * OpsDoctrine.RebuildFactor);
            bool canRebuild = !b.Moving && c.HasPool && c.Balance >= rebuild;
            btnChanged |= SetButton(build, MfdStrings.Operations.Rebuild(Cost(rebuild)), canRebuild ? AvButtonStyle.Primary : AvButtonStyle.Quiet, canRebuild, AvIcon.Refresh);
            row.Set(title, MfdStrings.Operations.TruckLostRebuildForHalf, MfdStrings.Operations.Lost, AvState.Danger);
            return;
        }
        byte core = b.BuiltLevels(levelScratch);
        OpsAuthority auth = c.NoFob ? OpsAuthority.Maximum : b.Authority;
        bool can = OpsDoctrine.CanBuild(core, levelScratch, module, auth, out string why);
        if (can && b.Moving) { can = false; why = "FOB on the move"; }
        float cost = EffectiveCost(c.Side, d.Cost);
        bool afford = c.HasPool && c.Balance >= cost;
        row.ShowControls(1);
        btnChanged |= SetButton(pack, MfdStrings.Operations.Pack, AvButtonStyle.Quiet, false);
        string buildLabel = can ? MfdStrings.Operations.Build + " " + Cost(cost) : MfdStrings.Operations.Build;
        btnChanged |= SetButton(build, buildLabel, can && afford ? AvButtonStyle.Primary : AvButtonStyle.Quiet, can && afford, can ? AvIcon.Truck : AvIcon.Lock);
        string blocked = !can ? why : !afford ? "Need " + Cost(Mathf.Ceil(cost - c.Balance)) + " more" : "";
        AvTip.Set(build.Rect, string.IsNullOrEmpty(blocked) ? role : blocked);
        if (!string.IsNullOrEmpty(blocked)) role = role + " · " + blocked;
        row.Set(title, role, Cost(cost), can ? (afford ? AvState.Info : AvState.Caution) : AvState.Inert);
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
        string sub = title + " · " + fobStatus.Standing + " up";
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
            if (c.NoFob)
            {
                Console.Footer.Set("NO-FOB CHEAT ACTIVE · OPS ready without FOB, or place a FOB anytime", AvState.Caution);
                return;
            }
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
            default:
                if (ownBase.DefendersTotal > 0 && ownBase.DefendersAlive < ownBase.DefendersTotal)
                    Console.Footer.Set($"Perimeter damaged ({ownBase.DefendersAlive}/{ownBase.DefendersTotal} defenders) · click REINF to restore", AvState.Caution);
                else
                    Console.Footer.Set("FOB operational · Fortify and Security do not consume OPS branch slots", AvState.Ready);
                break;
        }
    }

    private string ModuleRole(in OpsModuleDef d)
    {
        if (d.IsSkill) return OpsSkillPerks.Describe(OpsSkillPerks.Grants(d.Module));
        if (d.IsCore)
        {
            string slots = OpsDoctrine.Slots(d.Level, Authority) + " branch slots";
            return d.Module switch
            {
                OpsModule.CommandPost => slots + " · central command hub & L1 defenses",
                OpsModule.LogisticsHub => slots + " · opens L3 branches & L2 Fortify/Security",
                _ => slots + " · HQ bunker, AA guard & opens L3 Fortify/Security",
            };
        }
        if (d.IsDefense) return d.Role + " · no branch slot";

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
