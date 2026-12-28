using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;

namespace BoscaliSummer.Features.Cockpit.Presentation;
    /// <summary>
    /// The part of the interaction menu painter that draws the side dock: header, action rows with state, toggles, pills,
    /// hold-to-confirm bar and blocked look, and the footer hint.
    /// </summary>
    internal sealed partial class MenuPainter
    {
        private float dockA = 1f, listA = 1f, dockX, listX;
        private string backFor, backTo;
        private MenuCategory ctxCat;
        private MenuRow ctxSub;
        private bool ctxValid, ctxAvail;
        private string ctxCatStr, ctxSubStr, ctxCached = "";
        private bool footerValid, footerWarn, footerDanger, footerBlocked, footerNeedsHold, footerPadSteps, footerArmed;
        private MenuRow footerHoldRow, footerFocusedRow;
        private string footerRefusal, footerBlockedText, footerRowLabel, footerRowDesc, footerCatLabel, footerArmedId, footerCached = "";
        private int footerItemsCount, footerCap;
        private MenuDevice footerDevice;
        private MenuRow confirmRow;
        private string confirmLabel, confirmText;

        private static MenuRect Shift(MenuRect r, float dx) => new MenuRect(r.L + dx, r.T, r.R + dx, r.B);

        private Rgba A(Rgba col, float a) => col.WithAlpha(col.A * a);

        private Color TC(Rgba col, float a) => Col(A(col, a));

        private void PaintDock(float now)
        {
            DockLayout d = c.Dock;
            MenuCategory cat = c.Category;
            int side = d.Side;
            float slide = Ease(Mathf.Clamp01((now - dockShownAt) / DockSec)), swap = Ease(Mathf.Clamp01((now - swapAt) / SwapSec));
            dockA = slide; dockX = -side * 20f * (1f - slide);
            listA = slide * swap; listX = dockX + side * 12f * (1f - swap);
            MenuRect R = Shift(d.Rect, dockX);
            Fill(R, P.Panel.WithAlpha(dockA));
            Frame(R, 1f, A(P.Line, dockA));
            CornerTicks(R, A(P.InkHi, dockA));
            PaintHeader(d, R, cat);
            if (d.Empty) PaintEmpty(d, cat);
            else
            {
                foreach (DockGroup g in d.Groups) PaintGroup(g);
                if (d.RuleY > 0f) Fill(d.Rect.L + 1f + 10f * T + listX, d.RuleY, d.Rect.W - 2f - 20f * T, 1f, A(P.Red.WithAlpha(0.45f), listA));
                List<MenuRow> items = c.Items;
                for (int i = 0; i < d.Rows.Count; i++)
                {
                    DockRow dr = d.Rows[i];
                    MenuRow row = dr.Index == -2 ? MenuRow.BackRow : items[dr.Index];
                    bool divider = i + 1 < d.Rows.Count && d.Rows[i + 1].Index >= 0 && items[d.Rows[i + 1].Index].Group == row.Group && items[d.Rows[i + 1].Index].Kind != MenuKind.Danger;
                    PaintRow(dr, row, cat, now, divider);
                }
                if (d.Overflow)
                {
                    Fill(Shift(d.RailTrack, dockX), A(P.Hair, dockA));
                    Fill(Shift(d.RailThumb, dockX), A(P.InkHi, dockA));
                }
            }
            if (d.HasFooter && MenuLayout.FooterH > 0f) PaintFooter(d);
        }

        private void PaintHeader(DockLayout d, MenuRect R, MenuCategory cat)
        {
            float lg = l.Lg, pad = 14f * T, iconSize = 18f * T;
            Fill(R.L + 1f, R.T + 1f + MenuLayout.HeaderH * lg - 1f, R.W - 2f, 1f, A(P.Line, dockA));
            string title = MenuHint.Title(c), crumb = MenuHint.Crumb(c), ctx = CachedContext();
            float ty = R.T + 1f, th = MenuLayout.HeaderH * lg - 1f;
            float left = R.L + 1f + pad, avail = R.W - 2f - 2f * pad;
            if (cat != null)
            {
                Glyph(cat.Icon, left + iconSize * 0.5f, ty + th * 0.5f, iconSize, A(P.InkHi, dockA));
                left += iconSize + 9f * T;
                avail -= iconSize + 9f * T;
            }
            float ctxW = d.Overflow ? (d.ChipDown.R - d.ChipUp.L) : (ctx.Length > 0 ? text.Width(ctx, MenuFont.Badge) * T : 0f);
            float titleW = text.Width(title, MenuFont.Header) * T, crumbW = crumb.Length > 0 ? text.Width(crumb, MenuFont.Header) * T : 0f;
            bool showCrumb = crumb.Length > 0, showCtx = d.Overflow || ctx.Length > 0;
            if (crumbW + titleW + ctxW + 10f * T > avail)
            {
                if (d.Overflow) showCrumb = false; else showCtx = false;
                if (showCrumb && crumbW + titleW > avail) showCrumb = false;
            }
            float x = left;
            if (showCrumb) { text.Draw(crumb, MenuFont.Header, 18f * T, new MenuRect(x, ty, x + crumbW + 2f, ty + th), MenuTextPool.Align.Left, TC(P.Ink2, dockA)); x += crumbW; }
            text.Draw(title, MenuFont.Header, 18f * T, new MenuRect(x, ty, x + titleW + 2f, ty + th), MenuTextPool.Align.Left, TC(P.InkHi, dockA));
            if (d.Overflow)
            {
                bool canUp = d.Offset > 0, canDn = d.Offset + d.Cap < d.Count;
                MenuRect up = Shift(d.ChipUp, dockX), dn = Shift(d.ChipDown, dockX);
                text.Draw(Chip(Ups, '↑', d.Offset), MenuFont.Badge, 12.5f * T, up, MenuTextPool.Align.Center, TC(canUp ? P.InkHi : P.Hair, dockA));
                text.Draw(Chip(Downs, '↓', d.Count - d.Offset - d.Cap), MenuFont.Badge, 12.5f * T, dn, MenuTextPool.Align.Center, TC(canDn ? P.InkHi : P.Hair, dockA));
            }
            else if (showCtx)
                text.Draw(ctx, MenuFont.Badge, 12.5f * T, new MenuRect(R.R - 1f - pad - ctxW - 2f, ty, R.R - 1f - pad, ty + th), MenuTextPool.Align.Right, TC(P.Ink2, dockA));
        }

        private void PaintGroup(DockGroup g)
        {
            MenuRect r = Shift(g.Rect, listX);
            text.Draw(g.Text, MenuFont.Group, 12f * T, new MenuRect(r.L + 10f * T, r.T, r.R, r.B - 2f * l.Lg), MenuTextPool.Align.Left, TC(P.Ink2, listA), top: false);
            Fill(r.L + 6f * T, r.B - 1f, r.W - 12f * T, 1f, A(P.Hair, listA));
        }

        private void PaintEmpty(DockLayout d, MenuCategory cat)
        {
            float x = d.Rect.L + dockX + 1f + 14f * T, w = d.Rect.W - 2f - 28f * T;
            float y = d.Rect.T + 1f + MenuLayout.HeaderH * l.Lg + 6f * l.Lg + 16f * T;
            text.Draw(cat.EmptyTitle, MenuFont.Row, 16f * T, MenuRect.Of(x, y, w, 16f * T * MenuFonts.LinePitch), MenuTextPool.Align.Left, TC(P.InkDim, dockA));
            emptyWrap.Set(cat.EmptyBody, w, text, MenuFont.State, T);
            text.Draw(emptyWrap.Joined, MenuFont.State, 12.5f * T, MenuRect.Of(x, y + 16f * T * MenuFonts.LinePitch + 6f * T, w, 12.5f * T * MenuFonts.LinePitch * Math.Max(1, emptyWrap.Lines)),
                MenuTextPool.Align.Left, TC(P.Ink2, dockA), top: true);
        }

        private string CachedContext()
        {
            MenuCategory cat = c.Category;
            MenuRow sub = c.Sub;
            bool avail = cat != null && cat.Available;
            string catStr = cat?.Context;
            string subStr = sub?.Context;
            if (!ctxValid || ctxCat != cat || ctxSub != sub || ctxAvail != avail ||
                !ReferenceEquals(ctxCatStr, catStr) || !ReferenceEquals(ctxSubStr, subStr))
            {
                ctxCat = cat; ctxSub = sub; ctxAvail = avail; ctxCatStr = catStr; ctxSubStr = subStr;
                ctxCached = MenuHint.Context(c);
                ctxValid = true;
            }
            return ctxCached;
        }

        private string CachedDockFooter(out bool warn, out bool danger)
        {
            MenuRow holdRow = c.Hold?.Row;
            MenuRow row = c.FocusedRow;
            bool blocked = row != null && row != MenuRow.BackRow && row.IsBlocked;
            bool needsHold = row != null && row.NeedsHold;
            bool armed = c.IsDangerArmed(row);
            int itemsCount = c.Items.Count, cap = c.Cap;
            string catLabel = c.Category?.Label;
            if (!footerValid || footerHoldRow != holdRow || !ReferenceEquals(footerRefusal, c.Refusal) ||
                footerFocusedRow != row || footerBlocked != blocked || !ReferenceEquals(footerBlockedText, row?.BlockedText) ||
                footerArmed != armed || !ReferenceEquals(footerArmedId, c.ArmedDangerId) || footerNeedsHold != needsHold ||
                !ReferenceEquals(footerRowLabel, row?.Label) || !ReferenceEquals(footerRowDesc, row?.Desc) ||
                !ReferenceEquals(footerCatLabel, catLabel) || footerItemsCount != itemsCount || footerCap != cap ||
                footerDevice != c.Device || footerPadSteps != c.PadSteps)
            {
                footerHoldRow = holdRow; footerRefusal = c.Refusal; footerFocusedRow = row;
                footerBlocked = blocked; footerBlockedText = row?.BlockedText;
                footerArmed = armed; footerArmedId = c.ArmedDangerId; footerNeedsHold = needsHold;
                footerRowLabel = row?.Label; footerRowDesc = row?.Desc; footerCatLabel = catLabel;
                footerItemsCount = itemsCount; footerCap = cap; footerDevice = c.Device; footerPadSteps = c.PadSteps;
                footerCached = MenuHint.DockFooter(c, out footerWarn, out footerDanger);
                footerValid = true;
            }
            warn = footerWarn;
            danger = footerDanger;
            return footerCached;
        }

        private void PaintFooter(DockLayout d)
        {
            MenuRect f = Shift(d.Footer, dockX);
            Fill(f.L, f.T, f.W, 1f, A(P.Line, dockA));
            float pad = 14f * T;
            string line = CachedDockFooter(out bool warn, out bool danger);
            Rgba col = danger ? P.Red : warn ? P.Amber : P.Ink2;
            if (line.Length > 0)
                text.Draw(line, MenuFont.Badge, 12.5f * T, new MenuRect(f.L + pad, f.T, f.R - pad, f.B), MenuTextPool.Align.Left, TC(col, dockA));
        }

        private void PaintRow(DockRow dr, MenuRow row, MenuCategory cat, float now, bool divider)
        {
            MenuRect r = Shift(dr.Rect, listX);
            bool back = dr.Index == -2;
            bool focus = c.Open && dr.Index == c.Focus && c.Focus != -1;
            bool blocked = !back && row.IsBlocked;
            bool danger = !back && (row.Kind == MenuKind.Danger || row.NeedsHold);
            bool armedDanger = !back && c.IsDangerArmed(row);
            bool flash = c.FlashId == row.Id && !back;
            bool iconless = !back && (cat.Iconless || (c.Sub != null && c.Sub.Iconless));
            if (back) iconless = cat.Iconless || (c.Sub != null && c.Sub.Iconless);
            float t = T, a = listA;

            Rgba label = P.Txt, state = P.Ink2, icon = P.Ink, num = P.Ink2, right = P.Ink;
            if (!back)
            {
                switch (row.ToneNow)
                {
                    case MenuTone.Active: state = P.InkHi; break;
                    case MenuTone.Caution: state = P.Amber; break;
                    case MenuTone.Danger: state = P.Red; break;
                    case MenuTone.Dim: state = P.InkDim; label = P.InkDim; icon = P.InkDim; right = P.InkDim; break;
                }
                if (danger) { label = P.Red; state = P.Amber; icon = P.Red; right = P.Red; }
                if (blocked) { label = P.InkDim; state = P.InkDim; icon = P.InkDim; right = P.InkDim; }
            }

            if (flash)
            {
                Fill(r, A(P.Flash.WithAlpha(0.28f), a));
                Frame(r, 1f, A(P.InkHi, a));
                Fill(r.L, r.T, 3f, r.H, A(P.InkHi, a));
                label = P.InkHi; icon = P.InkHi;
            }
            else if (armedDanger)
            {
                float pulse = 0.55f + 0.45f * Mathf.Sin(now * 14f);
                Fill(r, A(P.DangerArmedFill, a));
                Frame(r, 1f, A(P.Red.WithAlpha(pulse), a));
                Fill(r.L, r.T, 3f, r.H, A(P.Red, a));
                label = P.Txt; state = P.Red; icon = P.Red; num = P.Red;
            }
            else if (focus)
            {
                if (blocked)
                {
                    Fill(r, A(P.Ink.WithAlpha(0.08f), a));
                    Frame(r, 1f, A(P.InkDim.WithAlpha(0.6f), a));
                    Fill(r.L, r.T, 3f, r.H, A(P.InkDim, a));
                }
                else if (danger)
                {
                    Fill(r, A(P.DangerFill, a));
                    Frame(r, 1f, A(P.Red, a));
                    Fill(r.L, r.T, 3f, r.H, A(P.Red, a));
                    label = P.Txt; num = P.Red;
                }
                else
                {
                    Fill(r, A(P.FocusFill, a));
                    Frame(r, 1f, A(P.InkHi, a));
                    Fill(r.L, r.T, 3f, r.H, A(P.InkHi, a));
                    label = P.InkHi; icon = P.InkHi; num = P.InkHi; right = P.InkHi;
                }
            }
            else if (!back && dr.Index == c.Predicted)
            {
                Fill(r.L, r.T + 8f * t, 2f, r.H - 16f * t, A(P.InkHi.WithAlpha(0.6f), a));
            }
            else if (!back && danger && !blocked)
            {
                Fill(r.L, r.T + 8f * t, 2f, r.H - 16f * t, A(P.Red.WithAlpha(0.55f), a));
            }

            if (!back && row.Kind == MenuKind.Picker && row.Selected && !focus)
                Fill(r.L, r.T + 4f * t, 3f, r.H - 8f * t, A(P.Ready, a));

            if (divider && !focus && !armedDanger && !flash)
                Fill(r.L + 8f * t, r.B - 1f, r.W - 16f * t, 1f, A(P.Hair.WithAlpha(0.28f), a));

            float kcX = r.L + 7f * t, kcH = 22f * t, kcY = r.T + (r.H - kcH) / 2f;
            int digit = dr.Index - c.Dock.Offset + 1;
            string number = back ? "0" : dr.Index >= 0 ? (digit < Digits.Length ? Digits[digit] : digit.ToString()) : "";
            float deny = DenyK();
            Fill(kcX + 20f * t - 1f, kcY, 1f, kcH, A(deny > 0f ? Mix(P.Hair, P.Amber, deny) : P.Hair, a));
            text.Draw(number, MenuFont.Badge, 12.5f * t, MenuRect.Of(kcX, kcY, 20f * t - 1f, kcH), MenuTextPool.Align.Center, TC(deny > 0f ? Mix(num, P.Amber, deny) : num, a));

            float x = kcX + 20f * t + 9f * t;
            if (!iconless)
            {
                float iconBox = 24f * t;
                float iy = r.T + r.H / 2f;
                if (!back && row.NativeIcon is Sprite sp && sp != null && sprites != null)
                {
                    sprites.Draw(sp, MenuRect.Of(x + 2f * t, iy - iconBox * 0.5f, iconBox, iconBox), TC(icon, a));
                }
                else
                {
                    string id = back ? "back" : row.Kind == MenuKind.Danger ? (row.WarnIcon ?? row.Icon) : row.IconNow;
                    Glyph(id, x + 14f * t, iy, iconBox, A(icon, a));
                }
                x += 28f * t + 9f * t;
            }

            float rightW = back ? BackBadgeW() : l.RowRightWidth(row);
            float rx = r.R - 10f * t - rightW;
            float textW = Math.Max(0f, rx - (rightW > 0f ? 9f * t : 0f) - x);
            if (back) PaintBackBadge(rx, r, a, right);
            else PaintRight(row, rx, r, a, right, focus, blocked, armedDanger);

            float lh = 16f * t * MenuFonts.LinePitch, sh = 12.5f * t * MenuFonts.LinePitch, top = r.T + (r.H - (lh + sh + t)) / 2f;
            string labelText;
            if (back) labelText = MfdStrings.Hud.Back;
            else if (armedDanger)
            {
                if (!ReferenceEquals(confirmRow, row) || !string.Equals(confirmLabel, row.Label))
                {
                    confirmRow = row;
                    confirmLabel = row.Label;
                    confirmText = MfdStrings.Hud.ConfirmLabel(row.Label);
                }
                labelText = confirmText;
            }
            else labelText = row.Label;
            text.Draw(labelText, back ? MenuFont.Plate : MenuFont.Row, (back ? 15f : 16f) * t, MenuRect.Of(x, top, textW, lh), MenuTextPool.Align.Left, TC(label, a));

            if (!back && focus && row.NeedsHold && !blocked && c.Hold != null && c.Hold.Row == row)
            {
                float hw = text.Width(row.HoldLabel, MenuFont.State) * t + 2f;
                text.Draw(row.HoldLabel, MenuFont.State, 12.5f * t, MenuRect.Of(x, top + lh + t, Math.Min(hw, textW), sh), MenuTextPool.Align.Left, TC(P.Red, a));
                Fill(r.L + 3f, r.B - 3f, (r.W - 4f) * c.Hold.Progress, 2.5f, A(P.Red, a));
            }
            else
            {
                if (back && !ReferenceEquals(backFor, cat.Label)) { backFor = cat.Label; backTo = MfdStrings.Hud.BackTo(cat.Label); }
                string stateText = back ? backTo : armedDanger ? MfdStrings.Hud.ClickOrPressAgain : row.State;
                text.Draw(stateText, MenuFont.State, 12.5f * t, MenuRect.Of(x, top + lh + t, textW, sh), MenuTextPool.Align.Left, TC(state, a));
            }
        }

        private float BackBadgeW() => Math.Max(30f * T, text.Width(MenuHint.BackGlyph(c.Device), MenuFont.Badge) * T + 10f * T);

        private void PaintBackBadge(float rx, MenuRect r, float a, Rgba col)
        {
            MenuRect box = MenuRect.Of(rx, r.T + (r.H - 22f * T) / 2f, BackBadgeW(), 22f * T);
            Frame(box, 1f, A(col, a));
            text.Draw(MenuHint.BackGlyph(c.Device), MenuFont.Badge, 12.5f * T, box, MenuTextPool.Align.Center, TC(col, a));
        }

        private void PaintRight(MenuRow row, float rx, MenuRect r, float a, Rgba col, bool focus, bool blocked, bool armedDanger)
        {
            float t = T, cy = r.T + r.H / 2f, x = rx;
            if (!string.IsNullOrEmpty(row.Pill))
            {
                float pw = l.PillWidth(row), ph = 20f * t;
                MenuRect pill = MenuRect.Of(x, cy - ph / 2f, pw, ph);
                Rgba pillInk = blocked ? P.InkDim
                    : armedDanger || row.Kind == MenuKind.Danger ? P.Red
                    : row.Pill == "ON" || row.Pill == "ACTIVE" || row.Pill == "READY" || row.Pill == "LINKED" || row.Pill == "AUTO" || row.Pill == "OPEN" || row.Pill == "PLAY" ? P.Ready
                    : row.Pill == "ARMED" || row.Pill == "STRIKE" || row.Pill == "RAM" ? P.Amber
                    : P.Ink2;
                Rgba pillFill = blocked ? P.PillBg.WithAlpha(0.5f) : pillInk.WithAlpha(0.14f);
                Fill(pill, A(pillFill, a));
                Frame(pill, 1f, A(pillInk.WithAlpha(0.55f), a));
                text.Draw(row.Pill, MenuFont.Badge, 11.5f * t, pill, MenuTextPool.Align.Center, TC(pillInk, a));
                x += pw + 6f * t;
            }
            if (row.Ping != null) { Glyph(row.Ping, x + 9f * t, cy, 18f * t, A(col, a)); x += 18f * t + 8f * t; }
            switch (row.Kind)
            {
                case MenuKind.Toggle when row.ArmedPip:
                    Pip(x, cy, 14f * t, row.IsOn, blocked, A(row.IsOn ? P.Amber : col, a));
                    break;
                case MenuKind.Toggle when row.Checkbox:
                {
                    MenuRect box = MenuRect.Of(x, cy - 8f * t, 16f * t, 16f * t);
                    Rgba cbCol = blocked ? P.InkDim : row.IsOn ? P.Ready : col;
                    Frame(box, 1.5f, A(cbCol, a));
                    if (row.IsOn) Fill(box.L + 3.5f * t, box.T + 3.5f * t, box.W - 7f * t, box.H - 7f * t, A(cbCol, a));
                    break;
                }
                case MenuKind.Picker:
                    Pip(x, cy, 14f * t, row.Selected, row.Hatched, A(row.Selected ? P.Ready : col, a));
                    break;
                case MenuKind.Submenu:
                    text.Draw("›", MenuFont.Header, 22f * t, MenuRect.Of(x, cy - 14f * t, 14f * t, 28f * t), MenuTextPool.Align.Center, TC(focus ? col : P.InkHi, a));
                    break;
            }
        }

        private void Pip(float x, float cy, float size, bool solid, bool hatched, Rgba col)
        {
            float y = cy - size / 2f;
            if (solid) Fill(x + 2f, y + 2f, size - 4f, size - 4f, col);
            Line(x, y, x + size, y, 1.5f, col); Line(x + size, y, x + size, y + size, 1.5f, col);
            Line(x + size, y + size, x, y + size, 1.5f, col); Line(x, y + size, x, y, 1.5f, col);
            if (hatched && !solid)
                for (int i = 1; i <= 3; i++)
                {
                    float o = size * i / 4f;
                    Line(x + 1f, y + o, x + o, y + 1f, 1.2f, col);
                }
        }
    }
