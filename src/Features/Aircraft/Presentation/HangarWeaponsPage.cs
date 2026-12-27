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
        { AvIcon.Rocket, AvIcon.Target, AvIcon.Bomb, AvIcon.Burst, AvIcon.Crosshair, AvIcon.Antenna, AvIcon.Truck };

    private readonly List<Row> rows = new();
    private readonly List<HangarCard>[] groups = new List<HangarCard>[HangarStoreRules.Labels.Length];
    private readonly HangarCards[] grids = new HangarCards[HangarStoreRules.Labels.Length];
    private readonly AvSection[] titles = new AvSection[HangarStoreRules.Labels.Length];
    private readonly List<HangarCard> bare = new(), missing = new();
    private HangarCards bareGrid, missingGrid;
    private AvSection configuration, missingTitle;
    private AvSegmented rolesStrip, kitsStrip, podsStrip;
    private AvButtons sides, cargo;
    private readonly Vector3[] corners = new Vector3[4];
    private Inspector inspector;
    private WeaponSelector station, sized;
    private Row pointed;
    private int used;

    // ---- one store ----

    private sealed class Row : HangarCard
    {
        public WeaponMount Mount;
        public int Option;
        public string Problem;
        private readonly Image picture;
        private readonly TMP_Text glyph, name, detail, price, tick;

        public Row(RectTransform parent) : base(parent, "Store")
        {
            picture = AvLay.Solid(Rect, "Picture", Color.white);
            picture.preserveAspect = true;
            glyph = AvIcons.Make(Rect, AvIcon.Eraser, 18f, Color.white);
            name = AvText.Make(Rect, "Name", AvTextRole.Head);
            AvText.Fit(name, false);
            name.overflowMode = TextOverflowModes.Ellipsis;
            detail = AvText.Make(Rect, "Detail", AvTextRole.ProseSmall);
            AvText.Fit(detail, false);
            detail.overflowMode = TextOverflowModes.Ellipsis;
            price = AvText.Make(Rect, "Price", AvTextRole.DataStrong, "", TextAlignmentOptions.MidlineRight);
            AvText.Fit(price, false);
            tick = AvIcons.Make(Rect, AvIcon.Check, 16f, Color.white);
            Restyle();
        }

        public void Bind(WeaponMount mount, int option, WeaponSelector station, bool fitted, string problem)
        {
            Mount = mount;
            Option = option;
            Problem = problem;
            HangarIcons.Show(picture, mount != null && mount.info != null ? mount.info.weaponIcon : null);
            AvIcons.Set(glyph, mount == null ? AvIcon.Eraser : KindIcons[(int)HangarConsole.KindOf(mount)], 18f);
            AvLay.Show(glyph, !picture.enabled);
            string displayName = mount == null ? MfdStrings.Hangar.StationEmpty : HangarConsole.LongName(mount);
            AvText.Set(name, displayName);
            string count = HangarConsole.CountText(mount, station);
            if (count.Length > 0 && mount.info.gun) count = MfdStrings.Hangar.RoundsCount(count);
            string detailText = problem ?? (mount == null ? MfdStrings.Hangar.NothingOnStation :
                HangarConsole.IsHold(mount) ? MfdStrings.Hangar.CargoRoomShort(UnitConverter.WeightReading(station.hardpointSet.massLimit)) :
                count.Length > 0 ? MfdStrings.Hangar.CountAndWeight(count, UnitConverter.WeightReading(mount.mass * station.hardpointSet.hardpoints.Count))
                    : UnitConverter.WeightReading(mount.mass * station.hardpointSet.hardpoints.Count));
            AvText.Set(detail, detailText);
            float cost = mount == null || problem != null ? 0f : WeaponChecker.GetMountCost(mount, station.hardpointSet);
            AvText.Set(price, cost > 0f ? UnitConverter.ValueReading(cost) : "");
            AvTip.Set(Rect, problem != null ? problem : displayName);
            AvLay.Show(tick, fitted);
            Available = problem == null && station.dropdown.interactable;
            Selected = fitted;
        }

        public override void Place(AvSlot slot)
        {
            base.Place(slot);
            float textW = Mathf.Max(40f, slot.W - 206f);
            AvLay.Place(picture.rectTransform, 10f, 5f, 68f, slot.H - 10f);
            AvLay.Place(glyph, 10f, 5f, 68f, slot.H - 10f);
            AvLay.Place(name, 86f, 3f, textW, 22f);
            AvLay.Place(detail, 86f, 23f, textW, 18f);
            AvLay.Place(price, slot.W - 118f, 0f, 84f, slot.H);
            AvLay.Place(tick, slot.W - 28f, 0f, 18f, slot.H);
        }

        protected override void Ink(Color ink, Color dim)
        {
            name.color = ink;
            detail.color = Problem != null ? AvInk.State(AvState.Caution) : dim;
            price.color = dim;
            picture.color = Selected ? AvInk.Select : ink;
            glyph.color = Selected ? AvInk.Select : dim;
            tick.color = AvInk.Select;
        }
    }

    // ---- the store under the pointer ----

    private sealed class Inspector : AvPart
    {
        private const int Facts = 8, Columns = 3;
        private const float FactsTop = 62f, FactPitch = 48f, Lowest = 158f, Tallest = 286f;
        private static readonly string[] Keys = MfdStrings.Hangar.StoreFactLabels;
        // The radar return, the weight, the price and the drag are better when smaller.
        private static readonly bool[] Smaller = { false, false, false, false, true, true, true, true };
        private readonly Image picture, descRule;
        private readonly TMP_Text glyph, name, kind, text;
        private readonly TMP_Text[] keys = new TMP_Text[Facts], values = new TMP_Text[Facts], deltas = new TMP_Text[Facts];
        private readonly int[] better = new int[Facts];
        private readonly float[] mine = new float[Facts], theirs = new float[Facts];
        private float width, height = Tallest;

        public Inspector(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "Inspector");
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
                keys[i] = AvText.Make(Rect, Keys[i], AvTextRole.ProseSmall, Keys[i]);
                values[i] = AvText.Make(Rect, "Value", AvTextRole.DataStrong);
                AvText.Fit(values[i], false);
                deltas[i] = AvText.Make(Rect, "Delta", AvTextRole.DataSmall);
            }
            Restyle();
        }

        public override float Measure(float width) => height;

        // As tall as the longest text among these stores needs, so the list below stays put while the pointer moves over it.
        public void Fit(List<Row> rows, int used, WeaponSelector station)
        {
            height = Lowest;
            for (int i = 0; i < used; i++)
            {
                if (rows[i].Mount == null) continue;
                Read(rows[i].Mount, station, mine, out string seeker);
                int facts = seeker.Length > 0 ? 1 : 0;
                foreach (float value in mine) if (value > 0f) facts++;
                height = Mathf.Max(height, TextTop(facts) + text.GetPreferredValues(Describe(rows[i].Mount, station), width, 0f).y + 4f);
            }
            height = Mathf.Min(height, Tallest);
        }

        private static float TextTop(int facts) => FactsTop + (facts + Columns - 1) / Columns * FactPitch + 10f;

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
            AvLay.Place(picture.rectTransform, 0f, 4f, 96f, 48f);
            AvLay.Place(glyph, 0f, 4f, 96f, 48f);
            AvLay.Place(name, 110f, 2f, slot.W - 110f, 28f);
            AvLay.Place(kind, 110f, 30f, slot.W - 110f, 20f);
            width = slot.W;
            PlaceFacts();
        }

        // Facts that do not apply to a store leave no hole behind. The description gets the rest.
        private void PlaceFacts()
        {
            float column = width / Columns;
            int cell = 0;
            for (int i = 0; i < Facts; i++)
            {
                if (!keys[i].gameObject.activeSelf) continue;
                float x = cell % Columns * column, y = FactsTop + cell++ / Columns * FactPitch;
                AvLay.Place(keys[i], x, y, column - 6f, 16f);
                AvLay.Place(values[i], x, y + 15f, column - 6f, 18f);
                AvLay.Place(deltas[i], x, y + 32f, column - 6f, 15f);
            }
            float descY = TextTop(cell);
            bool hasDesc = !string.IsNullOrEmpty(text.text);
            AvLay.Show(descRule, hasDesc);
            if (hasDesc) AvLay.Place(descRule.rectTransform, 0f, descY - 6f, width, 1f);
            AvLay.Place(text, 0f, descY, width, height - descY);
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
            picture.color = name.color = AvInk.Ink;
            glyph.color = AvInk.Dim;
            kind.color = AvInk.Select;
            text.color = AvInk.Dim;
            descRule.color = AvInk.Hairline.WithAlpha(0.55f);
            for (int i = 0; i < Facts; i++)
            {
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

        sides = Flow.Buttons(new AvControl.Spec(MfdStrings.Hangar.Sides, SwitchSides, AvButtonStyle.Default, AvIcon.Link));
        cargo = Flow.Buttons(new AvControl.Spec(MfdStrings.Hangar.LoadCargo, LoadCargo, AvButtonStyle.Primary, AvIcon.Truck));
        bareGrid = Flow.Add(new HangarCards(Flow.Content, 1, 44f));
        for (int i = 0; i < grids.Length; i++)
        {
            groups[i] = new List<HangarCard>();
            titles[i] = Flow.Section(KindIcons[i], MfdStrings.Hangar.StoreCategoryLabel(i));
            grids[i] = Flow.Add(new HangarCards(Flow.Content, 1, 44f));
        }
        missingTitle = Flow.Section(AvIcon.Lock, MfdStrings.Hangar.NotAvailableHere);
        missingGrid = Flow.Add(new HangarCards(Flow.Content, 1, 44f));
        missingTitle.SetCollapsible(true, _ => missingGrid.SetShown(missing.Count > 0 && !missingTitle.Collapsed));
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
        pointed = null;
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
        cargo.SetShown(station.cargoButton != null && station.cargoButton.gameObject.activeSelf);

        for (int i = 0; i < station.dropdownOptions.Count; i++)
        {
            WeaponMount mount = station.dropdownOptions[i].Item2;
            Row row = Take(mount, i, mount == fitted, null);
            if (mount == null) bare.Add(row);
            else groups[(int)HangarConsole.KindOf(mount)].Add(row);
        }
        Player player = Menu.localPlayer;
        foreach (WeaponMount mount in station.hardpointSet.weaponOptions)
        {
            if (mount == null || station.dropdownOptions.Exists(option => option.Item2 == mount)) continue;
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
