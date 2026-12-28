using System;
using System.Collections.Generic;
using System.Globalization;
using NuclearOption.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Presentation;

// One weapon station: what fits on it, sorted by what it is for. The card on top explains the store under the pointer
// and compares it with the one that is fitted.
internal sealed class HangarWeaponsPage : HangarPage
{
    // In the order of HangarStore. They also stand in for a store without a picture.
    internal static readonly AvIcon[] KindIcons =
        { AvIcon.Missile, AvIcon.Target, AvIcon.Bomb, AvIcon.Burst, AvIcon.Crosshair, AvIcon.Antenna, AvIcon.Truck };

    private readonly List<Row> rows = new();
    private readonly List<HangarCard>[] groups = new List<HangarCard>[HangarStoreRules.Labels.Length];
    private readonly HangarCards[] grids = new HangarCards[HangarStoreRules.Labels.Length];
    private readonly AvSection[] titles = new AvSection[HangarStoreRules.Labels.Length];
    private readonly List<HangarCard> bare = new(), missing = new();
    private readonly HangarSearch storeSearch = new();
    private readonly List<int> activeCategories = new(HangarStoreRules.Labels.Length + 1);
    private HangarCards bareGrid, missingGrid;
    private AvSection configuration, missingTitle;
    private AvSegmented rolesStrip, kitsStrip, podsStrip;
    private AvField storeQuery;
    private CategoryStrip categoryStrip;
    private StationPager stationPager;
    private AvButtons sides, cargo, fitAll;
    private readonly Vector3[] corners = new Vector3[4];
    private Inspector inspector;
    private WeaponSelector station, sized, lastFilteredStation;
    private Row pointed;
    private int used, categoryFilter = -1;

    private sealed class StationPager : AvPart
    {
        private readonly AvControl prev, next;
        private readonly TMP_Text label;

        public StationPager(RectTransform parent, Action<int> step)
        {
            Rect = AvLay.Child(parent, "StationPager");
            prev = AvControl.Make(Rect, new AvControl.Spec("", () => step(-1), AvButtonStyle.Quiet, AvIcon.ChevronLeft));
            prev.SetGlyphSize(13f);
            prev.Bracket = 0f;
            AvTip.Set(prev.Rect, MfdStrings.Hangar.PrevStationTip);
            label = AvText.Make(Rect, "PagerText", AvTextRole.DataStrong, "01/01", TextAlignmentOptions.Center);
            label.raycastTarget = false;
            AvText.Fit(label, false);
            AvTip.Set(Rect, MfdStrings.Hangar.StationPagerTip);
            next = AvControl.Make(Rect, new AvControl.Spec("", () => step(1), AvButtonStyle.Quiet, AvIcon.ChevronRight));
            next.SetGlyphSize(13f);
            next.Bracket = 0f;
            AvTip.Set(next.Rect, MfdStrings.Hangar.NextStationTip);
            Restyle();
        }

        public void Bind(int index, int total)
        {
            AvText.Set(label, MfdStrings.Hangar.StationPagerText(index, total));
            SetShown(total > 1);
        }

        public override float Measure(float width) => 28f;

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            float btnW = 24f;
            float btnH = Mathf.Min(26f, slot.H);
            float btnY = (slot.H - btnH) * 0.5f;
            AvLay.Place(prev.Rect, 0f, btnY, btnW, btnH);
            AvLay.Place(label, btnW + 2f, 0f, Mathf.Max(20f, slot.W - btnW * 2f - 4f), slot.H);
            AvLay.Place(next.Rect, slot.W - btnW, btnY, btnW, btnH);
        }

        public override void Restyle()
        {
            prev.Restyle();
            next.Restyle();
            label.color = AvInk.Dim;
        }
    }

    private sealed class CategoryStrip : AvPart
    {
        private const float Gap = 4f, RowH = 24f;
        private readonly AvControl[] buttons;
        private readonly int[] codes;
        private readonly Action<int> onPick;
        private int count, selected = -1;
        private float width;

        public CategoryStrip(RectTransform parent, Action<int> onPick)
        {
            this.onPick = onPick;
            Rect = AvLay.Child(parent, "CategoryFilter");
            int max = HangarStoreRules.Labels.Length + 1;
            buttons = new AvControl[max];
            codes = new int[max];
            for (int i = 0; i < max; i++)
            {
                int slot = i;
                var btn = AvControl.Make(Rect, new AvControl.Spec("", () => this.onPick(codes[slot]), AvButtonStyle.Default), "seg-option");
                btn.SingleLine();
                btn.SetLabelRole(AvTextRole.Micro);
                btn.SetLabelInsets(6f, 0f, 6f, 0f);
                AvLay.Show(btn.Rect, false);
                buttons[i] = btn;
            }
        }

        public void SetCategories(List<int> cats, int current)
        {
            selected = current;
            count = Mathf.Min(buttons.Length, cats.Count);
            for (int i = 0; i < buttons.Length; i++)
            {
                bool on = i < count;
                AvLay.Show(buttons[i].Rect, on);
                if (!on) continue;
                codes[i] = cats[i];
                string text = cats[i] < 0 ? MfdStrings.Hangar.StoreFilterAll
                    : cats[i] < MfdStrings.Hangar.StoreFilterShortLabels.Length ? MfdStrings.Hangar.StoreFilterShortLabels[cats[i]] : "";
                buttons[i].Label = text;
                buttons[i].Latched = cats[i] == selected;
            }
            if (width > 0f) LayoutRows(width);
            Changed();
        }

        public override float Measure(float w)
        {
            if (count <= 1) return 0f;
            int rows = ComputeRows(w);
            return rows * RowH + (rows - 1) * Gap;
        }

        private int ComputeRows(float w)
        {
            float x = 0f;
            int rows = 1;
            for (int i = 0; i < count; i++)
            {
                float bw = Mathf.Clamp(buttons[i].PreferredWidth + 10f, 42f, Mathf.Max(42f, w));
                if (x > 0f && x + bw > w + 0.1f) { rows++; x = 0f; }
                x += bw + Gap;
            }
            return rows;
        }

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            width = slot.W;
            LayoutRows(width);
        }

        private void LayoutRows(float w)
        {
            float x = 0f, y = 0f;
            for (int i = 0; i < count; i++)
            {
                float bw = Mathf.Clamp(buttons[i].PreferredWidth + 10f, 42f, Mathf.Max(42f, w));
                if (x > 0f && x + bw > w + 0.1f) { x = 0f; y += RowH + Gap; }
                AvLay.Place(buttons[i].Rect, x, y, bw, RowH);
                x += bw + Gap;
            }
        }

        public override void Restyle()
        {
            for (int i = 0; i < count; i++) buttons[i].Restyle();
        }
    }

    // ---- one store ----

    private sealed class Row : HangarCard
    {
        public WeaponMount Mount;
        public int Option;
        public string Problem;
        private readonly Image picture;
        private readonly AvFrame countBadge, tagBadge;
        private readonly TMP_Text glyph, name, detail, countText, tagText, price, tick;
        private string rawName = "", rawDetail = "", badgeTag = "", countStr = "";
        private float width, lastLayoutWidth = -1f;
        private WeaponMount lastMount;
        private WeaponSelector lastStation;
        private int lastOption = int.MinValue;
        private bool lastFitted, hasBound;
        private string lastProblem;

        public Row(RectTransform parent) : base(parent, "Store")
        {
            picture = AvLay.Solid(Rect, "Picture", Color.white);
            picture.preserveAspect = true;
            glyph = AvIcons.Make(Rect, AvIcon.Eraser, 18f, Color.white);
            name = AvText.Make(Rect, "Name", AvTextRole.Head);
            AvText.Fit(name, false);
            detail = AvText.Make(Rect, "Detail", AvTextRole.ProseSmall);
            AvText.Fit(detail, false);
            tagBadge = AvFrame.Add(Rect, "SeekerBadge", default);
            tagBadge.Radius = 2f;
            tagBadge.Stroke = 1f;
            tagBadge.Bracket = 0f;
            tagBadge.raycastTarget = false;
            tagText = AvText.Make(tagBadge.rectTransform, "SeekerTag", AvTextRole.Micro, "", TextAlignmentOptions.Center);
            tagText.raycastTarget = false;
            AvText.Fit(tagText, false);
            AvLay.Fill(tagText.rectTransform);
            countBadge = AvFrame.Add(Rect, "CountBadge", default);
            countBadge.Radius = 2f;
            countBadge.Stroke = 1f;
            countBadge.Bracket = 0f;
            countBadge.raycastTarget = false;
            countText = AvText.Make(countBadge.rectTransform, "CountTag", AvTextRole.DataSmall, "", TextAlignmentOptions.Center);
            countText.raycastTarget = false;
            AvText.Fit(countText, false);
            AvLay.Fill(countText.rectTransform);
            price = AvText.Make(Rect, "Price", AvTextRole.DataStrong, "", TextAlignmentOptions.MidlineRight);
            AvText.Fit(price, false);
            tick = AvIcons.Make(Rect, AvIcon.Check, 16f, Color.white);
            Restyle();
        }

        public void Bind(WeaponMount mount, int option, WeaponSelector station, bool fitted, string problem)
        {
            if (hasBound && mount == lastMount && option == lastOption && station == lastStation &&
                fitted == lastFitted && problem == lastProblem && Mathf.Abs(width - lastLayoutWidth) <= 0.5f)
                return;
            hasBound = true;
            lastMount = mount;
            lastOption = option;
            lastStation = station;
            lastFitted = fitted;
            lastProblem = problem;
            Mount = mount;
            Option = option;
            Problem = problem;
            HangarIcons.Show(picture, mount != null && mount.info != null ? mount.info.weaponIcon : null);
            AvIcons.Set(glyph, mount == null ? AvIcon.Eraser : KindIcons[(int)HangarConsole.KindOf(mount)], 18f);
            AvLay.Show(glyph, !picture.enabled);
            rawName = mount == null ? MfdStrings.Hangar.StationEmpty : HangarConsole.LongName(mount);
            countStr = mount == null ? "" : HangarConsole.CountText(mount, station);
            badgeTag = mount == null ? "" : BadgeOf(mount);
            string wt = mount == null ? "" : UnitConverter.WeightReading(mount.mass * station.hardpointSet.hardpoints.Count);
            rawDetail = problem ?? (mount == null ? MfdStrings.Hangar.NothingOnStation :
                HangarConsole.IsHold(mount) ? MfdStrings.Hangar.CargoRoomShort(UnitConverter.WeightReading(station.hardpointSet.massLimit)) :
                wt);
            AvText.Set(name, rawName);
            AvText.Set(detail, rawDetail);
            AvText.Set(countText, countStr);
            AvText.Set(tagText, badgeTag);
            float cost = mount == null || problem != null ? 0f : WeaponChecker.GetMountCost(mount, station.hardpointSet);
            AvText.Set(price, cost > 0f ? UnitConverter.ValueReading(cost) : "");
            AvTip.Set(Rect, problem != null ? problem : rawName);
            AvLay.Show(tick, fitted);
            Available = problem == null && station.dropdown.interactable;
            Selected = fitted;
            if (width > 0f) LayoutRow();
            Restyle();
        }

        private static string BadgeOf(WeaponMount mount)
        {
            WeaponInfo info = mount.info;
            HangarStore kind = HangarConsole.KindOf(mount);
            string seeker = "";
            if (info != null && info.weaponPrefab != null && info.weaponPrefab.TryGetComponent(out Missile missile))
            {
                MissileSeeker head = missile.GetComponent<MissileSeeker>();
                if (head != null) seeker = head.GetSeekerType();
            }
            switch (kind)
            {
                case HangarStore.Nuclear: return "NUKE";
                case HangarStore.Cargo: return "CGO";
                case HangarStore.Gun: return "GUN";
                case HangarStore.Pod:
                    if (info != null && info.jammer) return "ECM";
                    if (info != null && HangarConsole.IsDecoy(info)) return "DEC";
                    return "POD";
                case HangarStore.Bomb:
                    string bTag = HangarCardFormat.SeekerBadge(seeker, false, false, false, false, false);
                    return bTag is "LAS" or "GPS" or "SARH" or "ARH" or "IR" or "ARM" ? bTag : "BMB";
                default:
                    return HangarCardFormat.SeekerBadge(seeker, false, false, false, false, false);
            }
        }

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            width = slot.W;
            LayoutRow();
        }

        private void LayoutRow()
        {
            lastLayoutWidth = width;
            float h = Rect.rect.height > 0f ? Rect.rect.height : 46f;
            if (width >= 320f)
            {
                AvLay.Place(picture.rectTransform, 10f, 5f, 68f, h - 10f);
                AvLay.Place(glyph, 10f, 5f, 68f, h - 10f);
                AvLay.Place(tick, width - 26f, 0f, 18f, h);
                float priceW = price.text.Length > 0 ? Mathf.Clamp(AvText.Width(price) + 6f, 48f, 82f) : 0f;
                float rightX = width - 30f - (priceW > 0f ? priceW + 6f : 0f);
                if (priceW > 0f) AvLay.Place(price, width - 30f - priceW, 0f, priceW, h);
                bool showCount = countStr.Length > 0;
                float countW = showCount ? Mathf.Clamp(AvText.Width(countText) + 10f, 30f, 48f) : 0f;
                AvLay.Show(countBadge.rectTransform, showCount);
                if (showCount)
                {
                    rightX -= countW + 4f;
                    AvLay.Place(countBadge.rectTransform, rightX + 4f, (h - 20f) * 0.5f, countW, 20f);
                }
                bool showTag = width >= 360f && badgeTag.Length > 0;
                float tagW = showTag ? Mathf.Clamp(AvText.Width(tagText) + 10f, 34f, 48f) : 0f;
                AvLay.Show(tagBadge.rectTransform, showTag);
                if (showTag)
                {
                    rightX -= tagW + 4f;
                    AvLay.Place(tagBadge.rectTransform, rightX + 4f, (h - 20f) * 0.5f, tagW, 20f);
                }
                float textW = Mathf.Max(40f, rightX - 88f);
                AvLay.Place(name, 86f, 4f, textW, 22f);
                AvLay.Place(detail, 86f, 24f, textW, 18f);
                FitClip(name, rawName, textW);
                FitClip(detail, rawDetail, textW);
            }
            else
            {
                // 2-column tactical weapon card (80px tall).
                float nameW = Mathf.Max(40f, width - 32f);
                AvLay.Place(name, 10f, 6f, nameW, 20f);
                FitClip(name, rawName, nameW);
                AvLay.Place(tick, width - 24f, 7f, 16f, 16f);

                AvLay.Place(picture.rectTransform, 10f, 29f, 58f, 24f);
                AvLay.Place(glyph, 10f, 29f, 24f, 24f);
                float bx = 74f;
                bool showTag = badgeTag.Length > 0;
                AvLay.Show(tagBadge.rectTransform, showTag);
                if (showTag)
                {
                    float tagW = Mathf.Clamp(AvText.Width(tagText) + 10f, 34f, 48f);
                    AvLay.Place(tagBadge.rectTransform, bx, 32f, tagW, 18f);
                    bx += tagW + 5f;
                }
                bool showCount = countStr.Length > 0;
                AvLay.Show(countBadge.rectTransform, showCount);
                if (showCount)
                {
                    float countW = Mathf.Clamp(AvText.Width(countText) + 10f, 30f, 48f);
                    AvLay.Place(countBadge.rectTransform, bx, 32f, countW, 18f);
                }

                float priceW = price.text.Length > 0 ? Mathf.Clamp(AvText.Width(price) + 4f, 40f, 76f) : 0f;
                if (priceW > 0f) AvLay.Place(price, width - 10f - priceW, 57f, priceW, 18f);
                float detW = Mathf.Max(30f, width - 20f - (priceW > 0f ? priceW + 6f : 0f));
                AvLay.Place(detail, 10f, 57f, detW, 18f);
                FitClip(detail, rawDetail, detW);
            }
        }

        protected override void Ink(Color ink, Color dim)
        {
            name.color = ink;
            detail.color = Problem != null ? AvInk.State(AvState.Caution) : dim;
            price.color = dim;
            picture.color = Selected ? AvInk.Select : ink;
            glyph.color = Selected ? AvInk.Select : dim;
            tick.color = AvInk.Select;
            bool nuclear = badgeTag == "NUKE";
            Color tagInk = nuclear ? AvInk.State(AvState.Danger) : Selected ? AvInk.Select : AvInk.Dim;
            tagBadge.Paint(tagInk.WithAlpha(0.12f), tagInk.WithAlpha(0.45f));
            tagText.color = tagInk;
            countBadge.Paint(Selected ? AvInk.Select.WithAlpha(0.18f) : AvInk.Raised.WithAlpha(0.55f),
                Selected ? AvInk.Select.WithAlpha(0.65f) : AvInk.Hairline.WithAlpha(0.65f));
            countText.color = Selected ? AvInk.Select : AvInk.Ink;
        }
    }

    // ---- the store under the pointer ----

    private sealed class Inspector : AvPart
    {
        private const int Facts = 8;
        private const float Pad = 8f, CellGap = 5f, FactsTop = 68f, FactPitch = 48f, Lowest = 164f, Tallest = 248f;
        private static readonly string[] Keys = MfdStrings.Hangar.StoreFactLabels;
        // The radar return, the weight, the price and the drag are better when smaller.
        private static readonly bool[] Smaller = { false, false, false, false, true, true, true, true };
        private readonly AvFrame backdrop;
        private readonly Image picture, descRule;
        private readonly TMP_Text glyph, name, kind, text;
        private readonly AvFrame[] cells = new AvFrame[Facts];
        private readonly TMP_Text[] keys = new TMP_Text[Facts], values = new TMP_Text[Facts], deltas = new TMP_Text[Facts];
        private readonly int[] better = new int[Facts];
        private readonly float[] mine = new float[Facts], theirs = new float[Facts];
        private float width, height = Tallest;

        public Inspector(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "Inspector");
            backdrop = AvFrame.Add(Rect, "Backdrop", default);
            backdrop.Radius = 0f;
            backdrop.Stroke = 1f;
            backdrop.Shade = 0.05f;
            backdrop.raycastTarget = false;
            AvLay.Fill(backdrop.rectTransform);
            picture = AvLay.Solid(Rect, "Picture", Color.white);
            picture.preserveAspect = true;
            glyph = AvIcons.Make(Rect, AvIcon.Eraser, 30f, Color.white);
            name = AvText.Make(Rect, "Name", AvTextRole.Headline);
            AvText.Fit(name, false);
            name.overflowMode = TextOverflowModes.Ellipsis;
            kind = AvText.Make(Rect, "Kind", AvTextRole.Prose);
            AvText.Fit(kind, false);
            kind.overflowMode = TextOverflowModes.Ellipsis;
            text = AvText.Make(Rect, "Description", AvTextRole.ProseSmall, "", TextAlignmentOptions.TopLeft, true);
            text.overflowMode = TextOverflowModes.Ellipsis;
            descRule = AvLay.Solid(Rect, "DescRule", Color.clear);
            descRule.raycastTarget = false;
            for (int i = 0; i < Facts; i++)
            {
                cells[i] = AvFrame.Add(Rect, "FactCell" + i, default);
                cells[i].Radius = 0f;
                cells[i].Stroke = 1f;
                cells[i].Recessed = true;
                cells[i].raycastTarget = false;
                keys[i] = AvText.Make(Rect, Keys[i], AvTextRole.ProseSmall, Keys[i]);
                keys[i].raycastTarget = false;
                values[i] = AvText.Make(Rect, "Value", AvTextRole.DataStrong);
                values[i].raycastTarget = false;
                AvText.Fit(values[i], false);
                deltas[i] = AvText.Make(Rect, "Delta", AvTextRole.DataSmall);
                deltas[i].raycastTarget = false;
            }
            Restyle();
        }

        public override float Measure(float width) => height;

        // As tall as the longest text among these stores needs, so the list below stays put while the pointer moves over it.
        public void Fit(List<Row> rows, int used, WeaponSelector station)
        {
            height = Lowest;
            float inner = Mathf.Max(40f, width > 0f ? width - 2f * Pad : 468f);
            for (int i = 0; i < used; i++)
            {
                if (rows[i].Mount == null) continue;
                Read(rows[i].Mount, station, mine, out string seeker);
                int facts = seeker.Length > 0 ? 1 : 0;
                foreach (float value in mine) if (value > 0f) facts++;
                height = Mathf.Max(height, TextTop(facts) + text.GetPreferredValues(Describe(rows[i].Mount, station), inner, 0f).y + Pad + 4f);
            }
            height = Mathf.Min(height, Tallest);
        }

        private static int ColumnsFor(int facts) => facts >= 7 ? 4 : 3;
        private static float TextTop(int facts)
        {
            int cols = ColumnsFor(facts);
            return FactsTop + (facts + cols - 1) / cols * FactPitch + 12f;
        }

        // Some cargo only repeats its name.
        private static string Describe(WeaponMount mount, WeaponSelector station)
        {
            if (HangarConsole.IsHold(mount))
                return MfdStrings.Hangar.CargoRoomDescription(UnitConverter.WeightReading(station.hardpointSet.massLimit));
            string text = mount.info != null && !string.IsNullOrEmpty(mount.info.description) ? mount.info.description : mount.description ?? "";
            return text == HangarConsole.LongName(mount) ? "" : text;
        }

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            float inner = Mathf.Max(40f, slot.W - 2f * Pad);
            AvLay.Place(picture.rectTransform, Pad, Pad + 4f, 96f, 48f);
            AvLay.Place(glyph, Pad, Pad + 4f, 96f, 48f);
            AvLay.Place(name, Pad + 106f, Pad + 2f, Mathf.Max(40f, inner - 106f), 28f);
            AvLay.Place(kind, Pad + 106f, Pad + 30f, Mathf.Max(40f, inner - 106f), 20f);
            width = slot.W;
            PlaceFacts();
        }

        // Facts that do not apply to a store leave no hole behind. The description gets the rest.
        private void PlaceFacts()
        {
            float inner = Mathf.Max(40f, width - 2f * Pad);
            int visibleFacts = 0;
            for (int i = 0; i < Facts; i++) if (keys[i].gameObject.activeSelf) visibleFacts++;
            int cols = ColumnsFor(visibleFacts);
            float colW = AvFlowMath.ColumnWidth(inner, cols, CellGap);
            int cell = 0;
            for (int i = 0; i < Facts; i++)
            {
                if (!keys[i].gameObject.activeSelf) { AvLay.Show(cells[i].rectTransform, false); continue; }
                AvLay.Show(cells[i].rectTransform, true);
                float x = Pad + cell % cols * (colW + CellGap), y = FactsTop + cell++ / cols * FactPitch;
                AvLay.Place(cells[i].rectTransform, x, y, colW, FactPitch - 4f);
                AvLay.Place(keys[i], x + 7f, y + 2f, Mathf.Max(20f, colW - 14f), 15f);
                AvLay.Place(values[i], x + 7f, y + 16f, Mathf.Max(20f, colW - 14f), 18f);
                AvLay.Place(deltas[i], x + 7f, y + 31f, Mathf.Max(20f, colW - 14f), 13f);
            }
            float descY = TextTop(cell);
            bool hasDesc = !string.IsNullOrEmpty(text.text);
            AvLay.Show(descRule, hasDesc);
            if (hasDesc) AvLay.Place(descRule.rectTransform, Pad, descY - 6f, inner, 1f);
            AvLay.Place(text, Pad, descY, inner, Mathf.Max(0f, height - descY - Pad));
        }

        public void Bind(WeaponMount mount, WeaponMount fitted, WeaponSelector station, string problem)
        {
            WeaponInfo info = mount != null ? mount.info : null;
            HangarIcons.Show(picture, info != null ? info.weaponIcon : null);
            AvIcons.Set(glyph, mount == null ? AvIcon.Eraser : KindIcons[(int)HangarConsole.KindOf(mount)], 30f);
            AvLay.Show(glyph, !picture.enabled);
            AvText.Set(name, mount == null ? MfdStrings.Hangar.EmptyStation : HangarConsole.LongName(mount));
            AvText.Set(kind, problem ?? (mount == null ? station.hardpointSet.name : MfdStrings.Hangar.StoreCategoryLabel((int)HangarConsole.KindOf(mount))));
            AvText.Set(text, mount == null ? "" : Describe(mount, station));
            Read(mount, station, mine, out string seeker);
            Read(fitted, station, theirs, out _);
            bool compare = mount != null && fitted != null && mount != fitted;
            for (int i = 0; i < Facts; i++)
            {
                string value = i == 1 ? seeker : mine[i] > 0f ? Show(i, mine[i]) : "";
                AvLay.Show(keys[i], value.Length > 0);
                AvText.Set(values[i], value);
                better[i] = 0;
                AvText.Set(deltas[i], compare && i != 1 ? MfdStrings.Hangar.FormatDelta(mine[i], theirs[i], Smaller[i], out better[i]) : "");
            }
            PlaceFacts();
            Restyle();
        }

        // The same sources as the native info box. Another mod's store may lack any of them.
        private static void Read(WeaponMount mount, WeaponSelector station, float[] into, out string seeker)
        {
            Array.Clear(into, 0, into.Length);
            seeker = "";
            if (mount == null) return;
            int pylons = station.hardpointSet.hardpoints.Count;
            into[4] = HangarConsole.IsHold(mount) ? 0f : mount.mass * pylons;
            into[5] = WeaponChecker.GetMountCost(mount, station.hardpointSet);
            into[6] = mount.RCS * pylons;
            into[7] = mount.drag * pylons;
            WeaponInfo info = mount.info;
            if (info == null || mount.Cargo || info.cargo || info.troops) return;
            into[0] = info.targetRequirements.maxRange;
            Missile missile = info.weaponPrefab != null ? info.weaponPrefab.GetComponent<Missile>() : null;
            MissileSeeker head = missile != null ? missile.GetComponent<MissileSeeker>() : null;
            if (head != null) seeker = head.GetSeekerType();
            into[2] = missile != null ? missile.GetPierce() : info.pierceDamage;
            float blast = missile != null ? missile.GetYield() : info.blastDamage;
            // The game writes whole kilograms. The blast of a small shell would read as nothing.
            into[3] = blast >= .5f ? blast : 0f;
        }

        private static string Show(int fact, float value) => fact switch
        {
            0 => UnitConverter.DistanceReading(value),
            3 => UnitConverter.YieldReading(value),
            4 => UnitConverter.WeightReading(value),
            5 => UnitConverter.ValueReading(value),
            _ => value.ToString("0.####", CultureInfo.InvariantCulture),
        };

        public override void Restyle()
        {
            backdrop.Paint(AvStyleHost.FuiColor("surface", AvTheme.Surface).WithAlpha(Mathf.Clamp(AvConsoleLook.Opacity * 0.85f, 0.45f, 0.94f)), AvInk.Hairline.WithAlpha(0.65f));
            backdrop.SetBracket(6f, AvInk.Select.WithAlpha(0.50f));
            backdrop.SetTopSpecular(AvInk.Ink.WithAlpha(0.08f));
            picture.color = name.color = AvInk.Ink;
            glyph.color = AvInk.Dim;
            kind.color = AvInk.Select;
            text.color = AvInk.Dim;
            descRule.color = AvInk.Hairline.WithAlpha(0.55f);
            for (int i = 0; i < Facts; i++)
            {
                cells[i].Paint(AvInk.Ground.WithAlpha(0.42f), AvInk.Hairline.WithAlpha(0.50f));
                keys[i].color = AvInk.Muted;
                values[i].color = AvInk.Ink;
                deltas[i].color = better[i] > 0 ? AvInk.State(AvState.Ready) : better[i] < 0 ? AvInk.State(AvState.Danger) : AvInk.Muted;
            }
        }
    }

    // ---- the page ----

    protected override void Create()
    {
        inspector = new Inspector(Console.Root);
        Console.HeaderBand(inspector);
        stationPager = new StationPager(Console.Root, delta => Model.StepStation(delta));
        Console.HeaderRight(stationPager, 102f);

        // The aircraft that are more than a set of pylons. Their own pickers do the work.
        configuration = Flow.Section(AvIcon.Settings, MfdStrings.Hangar.Configuration);
        rolesStrip = Flow.Add(AvSegmented.Strip(Flow.Content, MfdStrings.Hangar.GrozaRoleLabels, () => Model.Groza != null ? (int)Model.Groza.Role : -1,
            next => Model.Act(() => { if (Model.Groza != null) Model.Groza.SelectRole((MegaplaneRole)next, true); })));
        kitsStrip = Flow.Add(AvSegmented.Strip(Flow.Content, MfdStrings.Hangar.GrozaKitLabels, () => (int)MegaplanePresets.CurrentFighterKit,
            next => Model.Act(() =>
            {
                MegaplanePresets.CurrentFighterKit = (MegaplaneFighterKit)next;
                if (Model.Groza != null) Model.Groza.SelectRole(MegaplaneRole.Carrier, true);
            })));
        AvTip.Set(kitsStrip.Rect, MfdStrings.Hangar.GrozaKitTip);
        podsStrip = Flow.Add(AvSegmented.Strip(Flow.Content, Array.ConvertAll(Ch56Domain.Pods, PodName),
            () => Pods != null ? Array.FindIndex(Ch56Domain.Pods, pod => pod.Kind == Pods.CurrentPod) : -1,
            next => Model.Act(() => { if (Pods != null) Pods.SelectPod(Ch56Domain.Pods[next].Kind, true); })));
        foreach (AvSegmented strip in new[] { rolesStrip, kitsStrip, podsStrip })
            foreach (AvControl option in strip.Options) option.SetLabelInsets(4f, 0f, 4f, 0f);

        storeQuery = Flow.Add(new AvField(Flow.Content, MfdStrings.Hangar.SearchStoresPlaceholder, 24, _ => { }, text => { storeSearch.Set(text); Refresh(); }, AvIcon.Search, true));
        HangarAircraftPage.SetupTextField(storeQuery);
        categoryStrip = Flow.Add(new CategoryStrip(Flow.Content, cat => { categoryFilter = cat; Refresh(); }));

        sides = Flow.Buttons(new AvControl.Spec(MfdStrings.Hangar.Sides, SwitchSides, AvButtonStyle.Default, AvIcon.Link));
        fitAll = Flow.Buttons(new AvControl.Spec(MfdStrings.Hangar.FitMatchingStations, () => Model.Act(() => Model.FitMatching(station)), AvButtonStyle.Default, AvIcon.Copy));
        AvTip.Set(fitAll.Controls[0].Rect, MfdStrings.Hangar.FitMatchingTip);
        cargo = Flow.Buttons(new AvControl.Spec(MfdStrings.Hangar.LoadCargo, LoadCargo, AvButtonStyle.Primary, AvIcon.Truck));
        bool twoCol = Flow.Inner >= 400f;
        int storeCols = twoCol ? 2 : 1;
        float storeCardH = twoCol ? 80f : 46f;
        bareGrid = Flow.Add(new HangarCards(Flow.Content, 1, 44f));
        for (int i = 0; i < grids.Length; i++)
        {
            groups[i] = new List<HangarCard>();
            titles[i] = Flow.Section(KindIcons[i], MfdStrings.Hangar.StoreCategoryLabel(i));
            grids[i] = Flow.Add(new HangarCards(Flow.Content, storeCols, storeCardH));
        }
        missingTitle = Flow.Section(AvIcon.Lock, MfdStrings.Hangar.NotAvailableHere);
        missingGrid = Flow.Add(new HangarCards(Flow.Content, storeCols, storeCardH));
        missingTitle.SetCollapsible(true, _ => missingGrid.SetShown(missing.Count > 0 && !missingTitle.Collapsed));
    }

    public override bool HandleEscape()
    {
        if (string.IsNullOrEmpty(storeQuery.Text) && categoryFilter < 0) return false;
        storeQuery.Text = "";
        storeSearch.Set("");
        categoryFilter = -1;
        Refresh();
        return true;
    }

    private static string PodName(Ch56PodSpec pod)
    {
        // "3 · FARP" reads as a list number here.
        int dot = pod.StripButtonLabel.IndexOf('·');
        string fallback = (dot < 0 ? pod.StripButtonLabel : pod.StripButtonLabel.Substring(dot + 1)).Trim();
        return MfdStrings.Hangar.Ch56PodShortLabel((int)pod.Kind, fallback);
    }

    private static Ch56HangarPodStrip.Ch56PodStripView Pods =>
        Ch56HangarPodStrip.HasLiveStrip && Ch56HangarPodStrip.ActiveView.MatchesPreview(Model.Preview) ? Ch56HangarPodStrip.ActiveView : null;

    public override void Refresh()
    {
        station = Model.Station;
        if (station != lastFilteredStation)
        {
            lastFilteredStation = station;
            storeQuery.Text = "";
            storeSearch.Set("");
            categoryFilter = -1;
        }
        pointed = null;
        if (Model.TryGetStationPosition(station, out int stIdx, out int stTotal)) stationPager.Bind(stIdx, stTotal);
        else stationPager.SetShown(false);
        bool groza = Model.Groza != null, condor = Pods != null;
        configuration.SetShown(groza || condor);
        rolesStrip.SetShown(groza);
        kitsStrip.SetShown(groza && Model.Groza.Role == MegaplaneRole.Carrier);
        podsStrip.SetShown(condor);
        rolesStrip.Refresh();
        kitsStrip.Refresh();
        podsStrip.Refresh();

        used = 0;
        bare.Clear();
        missing.Clear();
        foreach (List<HangarCard> group in groups) group.Clear();
        if (station != null) List();
        for (int i = used; i < rows.Count; i++) rows[i].SetShown(false);
        bareGrid.Set(bare);
        for (int i = 0; i < grids.Length; i++)
        {
            grids[i].Set(groups[i]);
            titles[i].SetShown(groups[i].Count > 0);
            grids[i].SetShown(groups[i].Count > 0);
        }
        missingGrid.Set(missing);
        missingTitle.SetShown(missing.Count > 0);
        missingTitle.SetCaption(missing.Count.ToString());
        missingGrid.SetShown(missing.Count > 0 && !missingTitle.Collapsed);
        if (station != null && station != sized)
        {
            sized = station;
            inspector.Fit(rows, used, station);
            Console.Relayout();
        }
        Inspect();
    }

    private void List()
    {
        bool blocked = !station.dropdown.interactable;
        WeaponMount fitted = station.GetValue();
        Console.SetTitle(blocked ? station.hardpointSet.name : station.hardpointName.text);
        bool paired = station.symmetryWeaponSelector != null;
        sides.SetShown(paired);
        // Only while it shows: a hidden button does not move its icon beside a new word.
        if (paired) sides.Controls[0].Label = station.forceSymmetry ? MfdStrings.Hangar.ArmSidesSeparately : MfdStrings.Hangar.SameOnBothSides;
        bool canFitAll = fitted != null && Model.CountMatchingStations(station, fitted) > 0;
        fitAll.SetShown(canFitAll);
        cargo.SetShown(station.cargoButton != null && station.cargoButton.gameObject.activeSelf);

        bool showFilters = station.dropdownOptions.Count >= 6;
        storeQuery.SetShown(showFilters);
        activeCategories.Clear();
        activeCategories.Add(-1);
        int presentMask = 0;
        for (int i = 0; i < station.dropdownOptions.Count; i++)
        {
            WeaponMount optMount = station.dropdownOptions[i].Item2;
            if (optMount != null) presentMask |= 1 << (int)HangarConsole.KindOf(optMount);
        }
        for (int c = 0; c < HangarStoreRules.Labels.Length; c++)
            if ((presentMask & (1 << c)) != 0) activeCategories.Add(c);
        bool showCats = showFilters && activeCategories.Count > 2;
        categoryStrip.SetShown(showCats);
        if (showCats) categoryStrip.SetCategories(activeCategories, categoryFilter);

        for (int i = 0; i < station.dropdownOptions.Count; i++)
        {
            WeaponMount mount = station.dropdownOptions[i].Item2;
            if (mount != null)
            {
                int kind = (int)HangarConsole.KindOf(mount);
                if (categoryFilter >= 0 && kind != categoryFilter) continue;
                if (!storeSearch.Matches(HangarConsole.ShortName(mount), HangarConsole.LongName(mount))) continue;
                groups[kind].Add(Take(mount, i, mount == fitted, null));
            }
            else if (categoryFilter < 0 && string.IsNullOrWhiteSpace(storeQuery.Text))
            {
                bare.Add(Take(null, i, fitted == null, null));
            }
        }
        Player player = Menu.localPlayer;
        foreach (WeaponMount mount in station.hardpointSet.weaponOptions)
        {
            if (mount == null || station.dropdownOptions.Exists(option => option.Item2 == mount)) continue;
            if (categoryFilter >= 0 && (int)HangarConsole.KindOf(mount) != categoryFilter) continue;
            if (!storeSearch.Matches(HangarConsole.ShortName(mount), HangarConsole.LongName(mount))) continue;
            string why = WhyNot(mount, player);
            if (why != null) missing.Add(Take(mount, -1, false, why));
        }
    }

    // In the order the game checks it. Null for a store the game leaves out for a reason of its own.
    private string WhyNot(WeaponMount mount, Player player)
    {
        FactionHQ hq = Menu.airbase.CurrentHQ;
        if (!WeaponChecker.MountAllowedHQ(mount, hq)) return MfdStrings.Hangar.StoreUnavailableMission;
        if (!WeaponChecker.MountAllowedAirbase(mount, Menu.airbase)) return MfdStrings.Hangar.StoreUnavailableLandOnly;
        if (WeaponChecker.MountAllowedNuclear(mount, station.hardpointSet, Menu.airbase, player, hq)) return null;
        if (!MissionManager.AllowTactical()) return MfdStrings.Hangar.StoreUnavailableNuclearUnreleased;
        MissionManager mission = NetworkSceneSingleton<MissionManager>.i;
        if (player.PlayerRank < mission.tacticalMinRank) return MfdStrings.Hangar.StoreUnavailableRank(Mathf.CeilToInt(mission.tacticalMinRank));
        if (mount.info.strategic && !MissionManager.AllowStrategic()) return MfdStrings.Hangar.StoreUnavailableStrategicUnreleased;
        if (mount.info.strategic && player.PlayerRank < mission.strategicMinRank) return MfdStrings.Hangar.StoreUnavailableRank(Mathf.CeilToInt(mission.strategicMinRank));
        return MfdStrings.Hangar.StoreUnavailableWarheads;
    }

    private Row Take(WeaponMount mount, int option, bool fitted, string problem)
    {
        if (used == rows.Count)
        {
            var made = new Row(bareGrid.Rect);
            made.Clicked = () => Model.Act(() => Model.Fit(station, made.Option));
            made.Pointed = on =>
            {
                if (on) pointed = made;
                else if (pointed == made) pointed = null;
                Inspect();
            };
            Console.Ticker.Register(made);
            rows.Add(made);
        }
        Row row = rows[used++];
        row.Bind(mount, option, station, fitted, problem);
        return row;
    }

    private void Inspect()
    {
        if (station == null) return;
        WeaponMount fitted = station.GetValue();
        bool blocked = !station.dropdown.interactable;
        inspector.Bind(pointed != null ? pointed.Mount : fitted, fitted, station,
            blocked ? MfdStrings.Hangar.StationBlockedByOther : pointed?.Problem);
    }

    // The game's own cargo dialog hangs on its hidden row. Here it stands at the foot of the list.
    private void LoadCargo()
    {
        if (station == null) return;
        HangarConsole.Press(station.cargoButton);
        if (station.cargoManagerUI == null || !station.cargoManagerUI.gameObject.activeSelf) return;
        var dialog = (RectTransform)station.cargoManagerUI.transform;
        dialog.GetWorldCorners(corners);
        Vector3 from = (corners[0] + corners[3]) * .5f;
        Console.Footer.Rect.GetWorldCorners(corners);
        dialog.position += (corners[1] + corners[2]) * .5f + (corners[1] - corners[0]) * .4f - from;
    }

    // Through the native pairing: apart, each side keeps its store; together, the other side takes this one's.
    private void SwitchSides() => Model.Act(() =>
    {
        if (station.forceSymmetry) station.SplitSymmetry();
        else Model.Match(station.symmetryWeaponSelector, station);
        Model.Refresh();
    });
}
