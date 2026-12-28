using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using NuclearOption.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Storage;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Runtime;

using BoscaliSummer.Core.Ai.Flight.Control;
using BoscaliSummer.Core.Ai.Flight.Game;
using BoscaliSummer.Core.Ai.Tactical;

namespace BoscaliSummer.Features.Wing.Presentation;

internal static class WmcPostureActions
{
    public static readonly float[] FallBackRatios = { 0f, 1.5f, 2f, 3f };
    public const string HostOnly = "The host sets these";
    public static string Cannot(WmcContext c) => c != null && c.Client ? HostOnly : MfdStrings.Wing.WingCommandIsNotReady;

    public static void Axis(WmcContext c, DoctrineAxis axis, int value)
    {
        if (c == null) return;
        string word = WingDoctrine.ValueName(axis, (byte)value);
        if (word != null) WmcUi.Order(c, () => WingOrders.Run(new WingOrder { Kind = OrderKind.SetOverride, Number = (int)axis, Text = word, Scope = c.Scope }));
    }

    public static void Shape(WmcContext c, string id)
    { if (c != null && !string.IsNullOrEmpty(id)) WmcUi.Order(c, () => WingOrders.Run(new WingOrder { Kind = OrderKind.SetShape, Text = id, Scope = c.Scope })); }

    public static void Spacing(WmcContext c, int i) => WmcUi.Order(c, () => WingCommands.SetSpacing((SpacingPreset)i));
    public static void Power(WmcContext c, int i) => WmcUi.Order(c, () => WingCommands.Afterburner(i == 1));
}

internal static class WmcUserFile
{
    public static string Read(string path, List<string> errors, out bool unreadable)
    {
        unreadable = false;
        try { return File.Exists(path) ? File.ReadAllText(path) : null; }
        catch (Exception e) { errors.Add(e.Message); unreadable = true; return null; }
    }

    public static void Report(string tag, string path, List<string> errors, bool keepAside)
    {
        string name = Path.GetFileName(path);
        foreach (string e in errors) WingLog.Logger?.LogWarning(tag + " " + name + ": " + e);
        if (!keepAside || errors.Count == 0 || !File.Exists(path)) return;
        try { File.Copy(path, path + ".bad", true); WingLog.Logger?.LogWarning(tag + " kept the unreadable " + name + " as " + name + ".bad"); }
        catch (Exception e) { WingLog.Logger?.LogWarning(tag + " could not keep the unreadable " + name + " aside: " + e.Message); }
    }

    public static bool Write(string tag, string path, string json)
    {
        if (AtomicFile.WriteAllText(path, json, out string error)) return true;
        WingLog.Logger?.LogWarning(tag + " could not save " + Path.GetFileName(path) + ": " + error);
        return false;
    }
}

internal static class WmcStanceFiles
{
    private static StanceBook book;
    private static bool unreadable;
    private static string FilePath => Path.Combine(WingSettings.RecordsRoot, "stances.user.json");

    public static void Reset() { book = null; unreadable = false; }

    public static StanceBook Book
    {
        get
        {
            if (book != null) return book;
            var errors = new List<string>();
            string json = WmcUserFile.Read(FilePath, errors, out unreadable);
            book = StanceBook.FromJson(json, StanceDoctrine.BuiltIns, errors);
            WmcUserFile.Report("[Stances]", FilePath, errors, keepAside: !unreadable);
            return book;
        }
    }

    public static bool Save()
    {
        StanceBook b = Book;
        if (unreadable) { WingLog.Logger?.LogWarning("[Stances] not saving: stances.user.json could not be read this session, so it is left as it is"); return false; }
        return WmcUserFile.Write("[Stances]", FilePath, b.ToJson());
    }
}

internal static class WmcCtrl
{
    public static void SetControl(AvControl control, bool on)
    {
        if (control == null) return;
        if (control.Interactable != on) control.Interactable = on;
    }

    public static void BindRow(AvControl[] options, bool on)
    {
        for (int i = 0; i < options.Length; i++)
            SetControl(options[i], on);
    }

    public static Image MakeIcon(RectTransform parent)
    {
        Image icon = AvLay.Solid(parent, "Icon", Color.white);
        icon.preserveAspect = true;
        icon.enabled = false;
        return icon;
    }
}

internal static class WmcStanceActions
{
    public static StanceBook Book => WmcStanceFiles.Book;

    public static void Apply(WmcContext c, Stance s) { if (c != null && s != null) WmcUi.Order(c, () => Run(c.Scope, s)); }

    public static OrderResult Run(WingScope scope, Stance s)
    {
        OrderResult r = WingOrders.Run(new WingOrder { Kind = OrderKind.SetDoctrine, Text = StanceDoctrine.ToDoctrine(s.Axes).ToString(), Scope = scope });
        if (r.Accepted && scope.Kind == ScopeKind.Wing)
        {
            WingSettings w = WingSettings.Instance;
            if (s.FallBack >= 0 && s.FallBack < WmcPostureActions.FallBackRatios.Length) w.FallBackRatio.Value = WmcPostureActions.FallBackRatios[s.FallBack];
            if (s.Winchester >= 0 && s.Winchester <= (int)WinchesterAction.Refit) w.AfterWinchester.Value = (WinchesterAction)s.Winchester;
            if (s.Bingo >= 0 && s.Bingo <= (int)BingoAction.Refit) w.AfterBingo.Value = (BingoAction)s.Bingo;
        }
        return r;
    }

    public static Stance Matching(byte[] liveAxes)
    { foreach (Stance s in Book.All) if (StanceDiff.Mask(liveAxes, s.Axes) == 0) return s; return null; }
}

/// <summary>
/// The Wing panel's BEHAVIOUR tab: saved profiles (stances), what wingmen shoot at, range, weapons, radar and missile
/// reaction, and the rules for fallback, winchester, bingo and afterburner.
/// </summary>
internal sealed class WmcBehaviour : IWmcPage
{
    private const int MaxOverrides = WcSnapshot.MaxMembers, MaxNameChars = 16;
    private enum Kind { Axis, Missiles, FallBack, Winchester, Bingo, Power }
    private sealed class Row { public WmcTuneRow Seg; public string[] Tips; public Kind Kind; public DoctrineAxis Axis; public int Value = -2, Base = -2; }
    private readonly struct RowSpec
    {
        public readonly string Key; public readonly string[] Labels, Tips; public readonly Kind Kind; public readonly DoctrineAxis Axis; public readonly AvIcon Icon;
        public RowSpec(string key, string[] labels, string[] tips, Kind kind, AvIcon icon, DoctrineAxis axis = DoctrineAxis.Guard)
        { Key = key; Labels = labels; Tips = tips; Kind = kind; Icon = icon; Axis = axis; }
    }

    private static readonly RowSpec[] TuneSpecs =
    {
        new RowSpec("SHOOT AT", new[] { MfdStrings.Wing.Hold, MfdStrings.Wing.Air, MfdStrings.Wing.Ground, MfdStrings.Wing.Both, MfdStrings.Wing.Cover },
            new[] { "Shoot only when ordered.", "Engage enemy aircraft in range on their own.", "Engage ground targets in range on their own.", "Engage air and ground targets in range on their own.", "Take the one air threat nearest the protected aircraft." }, Kind.Axis, AvIcon.Crosshair, DoctrineAxis.Targets),
        new RowSpec("RANGE", new[] { MfdStrings.Wing.Value6Km, MfdStrings.Wing.Value12Km }, new[] { "Engage what comes within 6 km.", "Engage out to 12 km." }, Kind.Axis, AvIcon.Ruler2, DoctrineAxis.Reach),
        new RowSpec("WEAPONS", new[] { MfdStrings.Wing.Auto, MfdStrings.Wing.Missile, MfdStrings.Wing.Gun, MfdStrings.Wing.NoAG }, new[] { "Every weapon aboard.", "Missiles only, no guns or bombs.", "Guns only.", "Every weapon, at air targets only. Bombs are kept." }, Kind.Axis, AvIcon.Bomb, DoctrineAxis.Weapons),
        new RowSpec("RADAR", new[] { MfdStrings.Wing.On, MfdStrings.Wing.Silent, MfdStrings.Wing.Off }, new[] { "Radar stays on. The wing sees and shares its picture.", "Radar stays off until engaged. Enemy warners stay quiet.", "No radar and no radar-guided shots. The wing finds little on its own." }, Kind.Axis, AvIcon.Radar2, DoctrineAxis.Radar),
        new RowSpec("MISSILES", new[] { MfdStrings.Wing.HoldSlot, MfdStrings.Wing.Break, MfdStrings.Wing.Press }, new[] { "On an incoming missile, stay in formation and use flares and chaff only.", "On an incoming missile, notch, beam or flare out of it.", "On an incoming radar missile while ours is in the air, hold heading and chaff until it is 3 s out, then break." }, Kind.Missiles, AvIcon.Rocket),
    };

    private static readonly RowSpec[] RuleSpecs =
    {
        new RowSpec("FALL BACK", new[] { MfdStrings.Wing.Never, "1.5 : 1", "2 : 1", "3 : 1" }, new[] { "Never fall back, however outnumbered.", "Fall back into formation facing 1.5 enemy aircraft per fighting wingman.", "Fall back facing 2 enemy aircraft per fighting wingman.", "Fall back facing 3 enemy aircraft per fighting wingman." }, Kind.FallBack, AvIcon.ArrowBackUp),
        new RowSpec("WINCHESTER", new[] { MfdStrings.Wing.Rejoin, MfdStrings.Wing.Rtb, MfdStrings.Wing.Refit }, new[] { "Out of ammunition, rejoin the formation.", "Out of ammunition, land and return to the reserve.", "Out of ammunition, land, rearm and take off again." }, Kind.Winchester, AvIcon.AlertTriangle),
        new RowSpec("BINGO", new[] { MfdStrings.Wing.Rtb, MfdStrings.Wing.Refit }, new[] { "At bingo fuel, land and return to the reserve.", "At bingo fuel, land, refuel and take off again." }, Kind.Bingo, AvIcon.Gauge),
        new RowSpec("POWER", new[] { MfdStrings.Wing.Buster, MfdStrings.Wing.Gate }, new[] { "Full power, no afterburner.", "Afterburner allowed." }, Kind.Power, AvIcon.Flame),
    };

    private readonly List<Row> rows = new List<Row>(12);
    private readonly ConfirmGate gate = new ConfirmGate();
    private AvFlow flow, tuning;
    private AvSection nowSection, tuneSection, overrideSection;
    private WmcStanceSlots plates;
    private AvControl saveButton, updateButton, deleteButton;
    private WmcTuneRow keyRow;
    private WmcNameField nameField;
    private OverrideView overrides;
    private WmcContext last;
    private int serial = 1, version = 1, nearMask;
    private long plateKey = long.MinValue, overrideKey = long.MinValue, stateKey = long.MinValue;
    private string delLitId, delKey;
    private Stance lit, nearest;
    private byte[] live;
    private readonly string[] ovName = new string[MaxOverrides], ovSub = new string[MaxOverrides];
    private readonly uint[] ovMember = new uint[MaxOverrides];

    public string Hint => last != null && last.CanOrder ? "" : "The host manages wing profiles and rules.";
    private static StanceBook Book => WmcStanceActions.Book;

    public void Build(AvFlow pageFlow, AvTicker ticker, int pageIndex)
    {
        flow = pageFlow; nowSection = flow.Section(AvIcon.Activity, MfdStrings.Wing.WingProfile, ""); 
        AvFlow profiles = flow; tuning = flow;
        profiles.Section(AvIcon.Bookmark, MfdStrings.Wing.SavedProfiles, MfdStrings.Wing.WingKey16);
        plates = profiles.Add(new WmcStanceSlots(profiles.Content, PickPreset, StanceBook.MaxStances));
        AvButtons barPart = profiles.Buttons(new AvControl.Spec(MfdStrings.Wing.SaveNew, SaveNew, AvButtonStyle.Default, AvIcon.Bookmark),
            new AvControl.Spec(MfdStrings.Wing.Update, Update, AvButtonStyle.Default, AvIcon.Refresh), new AvControl.Spec(MfdStrings.Wing.Delete, Delete, AvButtonStyle.Danger, AvIcon.X));
        barPart.MinHeight = 28f;
        AvControl[] bar = barPart.Controls;
        saveButton = bar[0]; updateButton = bar[1]; deleteButton = bar[2];
        nameField = profiles.Add(new WmcNameField(profiles.Content, MfdStrings.Wing.Name, MaxNameChars, CommitName, "The profile's name. Enter keeps it (16 characters at most)."));
        nameField.SetShown(false);
        var keys = new[] { "W+1", "W+2", "W+3", "W+4", "W+5", "W+6" };
        keyRow = profiles.Add(new WmcTuneRow(profiles.Content, MfdStrings.Wing.WingKey, keys, PickKey));

        tuneSection = tuning.Section(AvIcon.AdjustmentsHorizontal, MfdStrings.Wing.EngagementTune, "");
        foreach (RowSpec spec in TuneSpecs) Add(spec);
        tuning.Section(AvIcon.Radio, MfdStrings.Wing.WingRules, MfdStrings.Wing.WholeWing);
        foreach (RowSpec spec in RuleSpecs) Add(spec);

        overrideSection = tuning.Section(AvIcon.Target, MfdStrings.Wing.Overrides, "");
        overrides = tuning.Add(new OverrideView(tuning.Content, ticker, MaxOverrides, BindOverride));
        overrides.Prime(MaxOverrides); overrideSection.SetShown(false);
    }

    private void Add(in RowSpec spec)
    {
        var row = new Row { Tips = spec.Tips, Kind = spec.Kind, Axis = spec.Axis };
        row.Seg = tuning.Add(new WmcTuneRow(tuning.Content, spec.Key, spec.Labels, i => Pick(row, i)));
        WmcCtrl.BindRow(row.Seg.Options, true);
        if (row.Tips != null)
            for (int i = 0; i < row.Seg.Options.Length && i < row.Tips.Length; i++)
                AvTip.Set(row.Seg.Options[i].Rect, row.Tips[i]);
        rows.Add(row);
    }

    public void Shown(WmcContext c) { plateKey = overrideKey = stateKey = long.MinValue; }

    public void Refresh(WmcContext c)
    {
        last = c; bool host = c.CanOrder, changed = false;
        WingSettings cfg = WingSettings.Instance;
        WingDoctrine d = default;
        bool uniform = host && c.ScopeDoctrine(out d);
        int fb = FallBackIndex(cfg), win = cfg != null ? (int)cfg.AfterWinchester.Value : -1, bng = cfg != null ? (int)cfg.AfterBingo.Value : -1;
        long nextState = ComputeStateKey(c, cfg, host, uniform, d, fb, win, bng, out bool delArmed);
        if (nextState == stateKey) { RefreshOverrides(c); return; }
        stateKey = nextState;
        live = uniform ? StanceDoctrine.Axes(d) : null;
        lit = live != null ? WmcStanceActions.Matching(live) : null;
        nearMask = 0; nearest = lit ?? (live != null ? StanceWords.Closest(Book.All, live, out nearMask) : null);
        int diff = StanceDiff.Count(nearMask);
        nowSection.SetCaption(c.Count == 0 ? MfdStrings.Wing.Unassigned : !host ? "" : live == null ? MfdStrings.Wing.Mixed(c.ScopeLabel)
            : lit != null ? c.ScopeLabel + " · " + lit.Name
            : nearest != null ? c.ScopeLabel + " · " + nearest.Name + " +" + diff + (diff == 1 ? " CHANGE" : " CHANGES") : MfdStrings.Wing.Custom(c.ScopeLabel));
        tuneSection.SetCaption(host && c.Count > 0 ? c.ScopeLabel : "");
        RefreshPresets(c, delArmed, ref changed); RefreshRows(c, cfg); RefreshOverrides(c);
        if (changed) flow.RequestRelayout();
    }

    private string DeleteKey(string id)
    {
        if (id == null) return "";
        if (!string.Equals(id, delLitId, StringComparison.Ordinal)) { delLitId = id; delKey = "del" + id; }
        return delKey;
    }

    private long ComputeStateKey(WmcContext c, WingSettings cfg, bool host, bool uniform, in WingDoctrine d, int fb, int win, int bng, out bool delArmed)
    {
        delArmed = false;
        unchecked
        {
            long k = version * 131L + Book.All.Count * 17L + c.Count * 31L
                + (host ? 1L : 0L) + (c.Client ? 2L : 0L) + (uniform ? 4L : 0L)
                + ((int)c.Scope.Kind << 3) + (c.Scope.Element << 6)
                + (c.ScopeLabel != null ? c.ScopeLabel.GetHashCode() * 7L : 0L);
            k = k * 31L + fb * 7L + win * 13L + bng * 23L;
            if (uniform) k = Hash(k, d);
            for (int i = 0; i < rows.Count; i++) k = k * 31L + Value(rows[i], c, cfg);
            if (lit != null && !lit.BuiltIn) delArmed = gate.IsArmed(DeleteKey(lit.Id), Time.unscaledTime);
            k = k * 2L + (delArmed ? 1L : 0L);
            return k;
        }
    }

    private void RefreshPresets(WmcContext c, bool delArmed, ref bool changed)
    {
        bool host = c.CanOrder, own = lit != null && !lit.BuiltIn;
        bool armed = own && (delArmed || gate.IsArmed(DeleteKey(lit.Id), Time.unscaledTime));
        long key = version * 131L + Book.All.Count * 7L + (lit?.Id.GetHashCode() ?? 0) + (armed ? 1 : 0);
        if (key != plateKey)
        {
            plateKey = key; int n = Book.All.Count; plates.SetShown(n);
            for (int i = 0; i < n; i++)
            {
                Stance s = Book.All[i]; int slot = SlotOf(s);
                plates.SetHint(i, slot >= 0 ? "W+" + (slot + 1) : "");
                plates.Set(i, s.Name, StanceSlotWords.Summary(s.Axes), true, s == lit);
            }
            changed = true;
        }
        WmcCtrl.SetControl(saveButton, host && live != null && Book.All.Count < StanceBook.MaxStances);
        bool canUpdate = host && live != null && nearest != null && !nearest.BuiltIn && nearMask != 0;
        updateButton.Label = canUpdate ? MfdStrings.Wing.UpdateFormat(nearest.Name) : MfdStrings.Wing.Update;
        WmcCtrl.SetControl(updateButton, canUpdate);
        deleteButton.Label = armed ? MfdStrings.Wing.DeleteUpper : MfdStrings.Wing.Delete;
        WmcCtrl.SetControl(deleteButton, own);
        bool wasNameShown = nameField.Shown;
        nameField.SetShown(own);
        changed |= wasNameShown != own;
        if (own) { nameField.EditingId = lit.Id; nameField.SetText(lit.Name); nameField.SetInteractable(true); }
        keyRow.Show(SlotOf(lit), -1, false);
        foreach (AvControl o in keyRow.Options) if (o.Interactable != (lit != null)) o.Interactable = lit != null;
    }

    private void RefreshRows(WmcContext c, WingSettings cfg)
    {
        bool host = c.CanOrder, members = c.Scope.Kind == ScopeKind.Members;
        foreach (Row r in rows)
        {
            int v = Value(r, c, cfg), b = BaseValue(r);
            if (r.Value != v || r.Base != b) { r.Value = v; r.Base = b; r.Seg.Show(v, b, b >= 0 && v >= 0 && b != v); }
            bool perElement = r.Kind == Kind.Missiles || (r.Kind == Kind.Axis && !MemberDoctrines.PerAircraft(r.Axis));
            bool on = host && !(members && perElement);
            WmcCtrl.BindRow(r.Seg.Options, on);
        }
    }

    private static int Value(Row r, WmcContext c, WingSettings cfg)
    {
        switch (r.Kind)
        {
            case Kind.Power: return c.Wing != null && !c.Client ? (c.Wing.AfterburnerAllowed ? 1 : 0) : -1;
            case Kind.FallBack: return c.Client ? -1 : FallBackIndex(cfg);
            case Kind.Winchester: return cfg != null && !c.Client ? (int)cfg.AfterWinchester.Value : -1;
            case Kind.Bingo: return cfg != null && !c.Client ? (int)cfg.AfterBingo.Value : -1;
            case Kind.Missiles: if (!c.CanOrder) return -1; int g = c.ScopeValue(DoctrineAxis.Guard), p = c.ScopeValue(DoctrineAxis.Response); return g < 0 ? -1 : g == 0 ? 0 : p < 0 ? -1 : 1 + p;
            default: return c.CanOrder ? c.ScopeValue(r.Axis) : -1;
        }
    }

    private int BaseValue(Row r) =>
        nearest == null ? -1 : r.Kind == Kind.Axis ? nearest.Axes[(int)r.Axis]
        : r.Kind == Kind.Missiles ? (nearest.Axes[(int)DoctrineAxis.Guard] == 0 ? 0 : 1 + nearest.Axes[(int)DoctrineAxis.Response]) : -1;

    private static int FallBackIndex(WingSettings cfg)
    {
        if (cfg == null) return -1;
        float v = cfg.FallBackRatio.Value; float[] ratios = WmcPostureActions.FallBackRatios; int best = 0;
        for (int i = 1; i < ratios.Length; i++) if (Mathf.Abs(ratios[i] - v) < Mathf.Abs(ratios[best] - v)) best = i;
        return best;
    }

    private void Pick(Row r, int i)
    {
        WmcContext c = last; if (c == null) return;
        WingSettings cfg = WingSettings.Instance;
        switch (r.Kind)
        {
            case Kind.Power: WmcPostureActions.Power(c, i); break;
            case Kind.FallBack: if (cfg != null && c.CanOrder) cfg.FallBackRatio.Value = WmcPostureActions.FallBackRatios[i]; break;
            case Kind.Winchester: if (cfg != null && c.CanOrder) cfg.AfterWinchester.Value = (WinchesterAction)i; break;
            case Kind.Bingo: if (cfg != null && c.CanOrder) cfg.AfterBingo.Value = (BingoAction)i; break;
            case Kind.Missiles: WmcPostureActions.Axis(c, DoctrineAxis.Guard, i == 0 ? 0 : 1); if (i > 0) WmcPostureActions.Axis(c, DoctrineAxis.Response, i - 1); break;
            default: WmcPostureActions.Axis(c, r.Axis, i); break;
        }
        stateKey = long.MinValue; Refresh(c);
    }

    private void PickPreset(int i)
    { if (last == null || i < 0 || i >= Book.All.Count) return; WmcStanceActions.Apply(last, Book.All[i]); gate.Press("", Time.unscaledTime); plateKey = stateKey = long.MinValue; Refresh(last); }

    private void PickKey(int i) { if (lit != null && Book.Assign(i, lit.Id)) { WingToast.Show(MfdStrings.Wing.IsOnWingKey(lit.Name, (i + 1))); Saved(); } }

    private Stance FromLive()
    {
        WingSettings cfg = WingSettings.Instance;
        return new Stance { Axes = (byte[])live.Clone(), FallBack = (sbyte)FallBackIndex(cfg), Winchester = cfg != null ? (sbyte)cfg.AfterWinchester.Value : (sbyte)-1, Bingo = cfg != null ? (sbyte)cfg.AfterBingo.Value : (sbyte)-1 };
    }

    private void SaveNew()
    {
        if (live == null) return;
        Stance s = FromLive(); do s.Id = "user" + serial++; while (Book.Find(s.Id) != null);
        s.Name = NewName(nearest != null ? nearest.Name : "CUSTOM");
        if (!Book.Add(s)) { WingToast.Show(MfdStrings.Wing.TheProfileListIsFullFormat(StanceBook.MaxStances)); return; }
        WingToast.Show(MfdStrings.Wing.Saved(s.Name)); Saved();
    }

    private void Update()
    {
        if (live == null || nearest == null || nearest.BuiltIn) return;
        Stance s = FromLive(); nearest.Axes = s.Axes; nearest.FallBack = s.FallBack; nearest.Winchester = s.Winchester; nearest.Bingo = s.Bingo;
        WingToast.Show(MfdStrings.Wing.Updated(nearest.Name)); Saved();
    }

    private void Delete()
    {
        Stance s = lit; if (s == null || s.BuiltIn) return;
        if (!gate.Press(DeleteKey(s.Id), Time.unscaledTime)) { WingToast.Show(MfdStrings.Wing.DeleteAgainToDelete(s.Name)); plateKey = stateKey = long.MinValue; if (last != null) Refresh(last); return; }
        Book.Remove(s.Id); WingToast.Show(MfdStrings.Wing.Deleted(s.Name)); Saved();
    }

    private void CommitName(string id, string typed)
    {
        Stance s = Book.Find(id); string name = (typed ?? "").Trim().ToUpperInvariant();
        if (s == null || s.BuiltIn || name.Length == 0) return;
        s.Name = name.Length > MaxNameChars ? name.Substring(0, MaxNameChars) : name; Saved();
    }

    private void Saved()
    { if (!WmcStanceFiles.Save()) WingToast.Show(MfdStrings.Wing.CouldNotSaveYourProfilesSeeThe); version++; plateKey = stateKey = long.MinValue; if (last != null) Refresh(last); }

    private static string NewName(string basis)
    {
        string stem = basis.Length > MaxNameChars - 3 ? basis.Substring(0, MaxNameChars - 3) : basis;
        for (int n = 2; n < 100; n++) { string name = stem + " " + n; bool taken = false; foreach (Stance s in Book.All) taken |= s.Name == name; if (!taken) return name; }
        return stem;
    }

    private static int SlotOf(Stance s) { if (s == null) return -1; for (int i = 0; i < StanceBook.Slots; i++) if (Book.Slot(i) == s) return i; return -1; }

    private void RefreshOverrides(WmcContext c)
    {
        WingService w = c.CanOrder ? c.Wing : null; long key = c.Client ? 19L : 17L;
        if (w != null) foreach (WingMember m in w.Members) { if (m.Released || !m.Alive || m.Aircraft == null) continue; key = Hash(Hash(key * 31L + m.Number, w.DoctrineFor(m)), w.DoctrineOf(w.ElementOf(m))) * 2L + (w.KeepsOwn(m) ? 1L : 0L); }
        if (key == overrideKey) return;
        overrideKey = key; int n = 0;
        if (w != null)
            foreach (WingMember m in w.Members)
            {
                if (n >= MaxOverrides) break;
                if (m.Released || !m.Alive || m.Aircraft == null) continue;
                byte[] own = StanceDoctrine.Axes(w.DoctrineFor(m));
                int mask = StanceDiff.Mask(own, StanceDoctrine.Axes(w.DoctrineOf(w.ElementOf(m))));
                if (mask == 0 && !w.KeepsOwn(m)) continue;
                ovName[n] = "#" + AvNum.Fixed(m.Number, 0);
                ovSub[n] = mask == 0 ? "SAME AS ITS ELEMENT · KEEPS ITS OWN" : StanceWords.ChangedWords(mask, own);
                ovMember[n++] = m.Aircraft.persistentID.Id;
            }
        overrides.SetCount(n); overrideSection.SetCaption(MfdStrings.Wing.Aircraft(AvNum.Fixed(n, 0))); overrideSection.SetShown(n > 0); flow.RequestRelayout();
    }

    private static long Hash(long key, in WingDoctrine d) { for (int a = 0; a < Stance.AxisCount; a++) key = key * 31L + d.Get((DoctrineAxis)a); return key; }

    private void BindOverride(int item, AvRow row)
    {
        row.Set(ovName[item] ?? "", ovSub[item] ?? "", "", AvState.Caution);
        if (overrides.Clears[item] != null) return;
        int k = item; AvControl clear = row.AddTrailing(new AvControl.Spec(MfdStrings.Wing.Clear, () => Clear(k)));
        if (clear == null) return; overrides.Clears[item] = clear;
    }

    private void Clear(int i) { uint member = ovMember[i]; if (last?.Wing != null && member != 0u) WmcUi.Order(last, () => WingOrders.Run(new WingOrder { Kind = OrderKind.ClearDoctrine, Scope = WingScope.OfMembers(member) })); }

    private sealed class OverrideView : AvPart
    {
        private readonly AvList list; private int count; public readonly AvControl[] Clears;
        public OverrideView(RectTransform parent, AvTicker ticker, int max, Action<int, AvRow> binder) { Rect = AvLay.Child(parent, "Overrides"); Clears = new AvControl[max]; list = new AvList(Rect, ticker, max, binder); SetCount(0); }
        public void Prime(int max) { list.SetCount(max); SetCount(0); }
        public void SetCount(int n) { count = n; list.SetCount(n); AvLay.Show(list.Rect, n > 0); SetShown(n > 0); }
        public override float Measure(float width) => count > 0 ? list.Measure(width) : 0f;
        public override void Place(AvSlot s) { base.Place(s); if (count > 0) list.Place(new AvSlot(0f, 0f, s.W, s.H)); }
        public override void Restyle() { }
    }
}

internal static class StanceSlotWords
{
    public static readonly string[] Targets = { "HOLD", "AIR", "GND", "BOTH", "COVER" }, Reach = { "6K", "12K" }, Radar = { "ON", "SILENT", "OFF" }, Weapons = { "AUTO", "MSL", "GUN", "NO A-G" };
    private static string Pick(string[] words, byte v) => v < words.Length ? words[v] : "?";

    public static string Summary(byte[] axes)
    {
        if (axes == null || axes.Length < Stance.AxisCount) return "";
        string s = Pick(Targets, axes[(int)DoctrineAxis.Targets]) + " · " + Pick(Reach, axes[(int)DoctrineAxis.Reach]) + " · " + Pick(Radar, axes[(int)DoctrineAxis.Radar]);
        byte w = axes[(int)DoctrineAxis.Weapons];
        return w == 0 ? s : s + " · " + Pick(Weapons, w);
    }
}

/// <summary>
/// Grid of clickable saved-profile tiles on the BEHAVIOUR tab, each with its name, a short summary of its settings and the
/// wing key digit that recalls it.
/// </summary>
internal sealed class WmcStanceSlots : AvPart
{
    private const float CellH = 38f, Gap = 4f;
    private sealed class Slot { public RectTransform Root; public AvRowChrome Chrome; public TMP_Text Hint, Name, Detail; public bool On, Hover, Filled; }
    private readonly Slot[] slots;
    private readonly Action<int> pick;
    private int shown;

    public WmcStanceSlots(RectTransform parent, Action<int> picked, int count = StanceBook.MaxStances)
    {
        Rect = AvLay.Child(parent, "StanceSlots"); pick = picked; shown = count; slots = new Slot[count];
        for (int i = 0; i < count; i++)
        {
            int k = i;
            RectTransform root = AvLay.Child(Rect, "Slot" + i);
            var chrome = new AvRowChrome(root, default(AvChamfer), false, "Slot", "SlotRail");
            chrome.Frame.Radius = 0f; chrome.Frame.Bracket = 0f;
            var s = new Slot
            {
                Root = root, Chrome = chrome,
                Hint = MakeLabel(root, "Hint", AvTextRole.DataSmall, TextAlignmentOptions.TopLeft, MfdStrings.Wing.W((i + 1))),
                Name = MakeLabel(root, "Name", AvTextRole.Label, TextAlignmentOptions.TopLeft),
                Detail = MakeLabel(root, "Detail", AvTextRole.ProseSmall, TextAlignmentOptions.TopLeft),
            };
            AvHit hit = AvHit.On(chrome.Frame); hit.Hover = h => { s.Hover = h; Style(s); }; hit.Click = e => pick(k);
            slots[i] = s;
        }
        Restyle();
    }

    private static TextMeshProUGUI MakeLabel(RectTransform parent, string name, AvTextRole role, TextAlignmentOptions align, string text = "")
    {
        TextMeshProUGUI t = AvText.Make(parent, name, role, text, align);
        AvText.Fit(t, false); t.overflowMode = TextOverflowModes.Ellipsis;
        return t;
    }

    public override float Measure(float width)
    { int columns = Columns(width), rows = (shown + columns - 1) / columns; return rows == 0 ? 0f : rows * (CellH + Gap) - Gap; }

    public bool SetShown(int n)
    {
        n = Mathf.Clamp(n, 0, slots.Length); if (n == shown) return false; shown = n;
        for (int i = 0; i < slots.Length; i++) AvLay.Show(slots[i].Root, i < n);
        return true;
    }

    public void SetHint(int i, string hint) => AvText.Set(slots[i].Hint, hint);
    private static int Columns(float width) => Mathf.Clamp(Mathf.FloorToInt((width + Gap) / (180f + Gap)), 1, 3);

    public override void Place(AvSlot s)
    {
        base.Place(s); int columns = Columns(s.W); float w = AvFlowMath.ColumnWidth(s.W, columns, Gap);
        for (int i = 0; i < slots.Length; i++)
        {
            float x = i % columns * (w + Gap), y = i / columns * (CellH + Gap); Slot c = slots[i];
            AvLay.Place(c.Root, x, y, w, CellH); c.Chrome.Place(CellH, railWidth: 3f);
            AvLay.Place(c.Hint.rectTransform, w - 38f, 2f, 32f, 16f);
            AvLay.Place(c.Name.rectTransform, 10f, 2f, w - 52f, 16f); AvLay.Place(c.Detail.rectTransform, 10f, 19f, w - 18f, 16f);
        }
    }

    public void Set(int i, string name, string detail, bool filled, bool on)
    { Slot s = slots[i]; AvText.Set(s.Name, filled ? name : "—"); AvText.Set(s.Detail, detail); if (s.On == on && s.Filled == filled) return; s.On = on; s.Filled = filled; Style(s); }

    private void Style(Slot s)
    {
        Color key = AvInk.Dim, picked = AvInk.Select;
        Color s2 = AvStyleHost.FuiColor("surface", AvTheme.Surface), s3 = AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised);
        s.Chrome.Frame.Stroke = s.On || s.Hover ? 1f : 0f;
        s.Chrome.PaintCustom(
            s.On ? s3 : s.Hover ? Color.Lerp(s2, s3, 0.7f) : s2,
            s.On ? picked : s.Hover ? AvInk.Frame : Color.clear,
            s.On ? picked : Color.clear);
        s.Hint.color = s.On ? picked : key;
        s.Name.color = s.Filled ? AvInk.Ink : AvInk.Muted;
        s.Detail.color = AvInk.Dim;
    }

    public override void Restyle() { foreach (Slot s in slots) Style(s); }
}

internal sealed class WmcTuneRow : AvPart
{
    private const float RowH = 26f, LabelW = 88f, WellPad = 2f;
    private readonly AvFrame well;
    private readonly TMP_Text label;
    private readonly AvControl[] options;
    private readonly string name;
    private bool edited;
    public AvControl[] Options => options;

    public WmcTuneRow(RectTransform parent, string labelText, string[] choices, Action<int> set, AvIcon rowIcon = AvIcon.None)
    {
        _ = rowIcon;
        Rect = AvLay.Child(parent, "Tune " + labelText); name = labelText;
        well = AvFrame.Add(Rect, "Well", default);
        well.Radius = 0f; well.Stroke = 0f; well.Bracket = 0f; well.Recessed = true; well.raycastTarget = false;
        label = AvText.Make(Rect, "Label", AvTextRole.Label, labelText, TextAlignmentOptions.MidlineLeft);
        AvText.Fit(label, false); label.overflowMode = TextOverflowModes.Ellipsis;
        options = new AvControl[choices.Length];
        for (int i = 0; i < choices.Length; i++)
        {
            int k = i;
            options[i] = AvControl.Make(Rect, new AvControl.Spec(choices[i], () => set(k)), "seg-option");
            options[i].SingleLine(); options[i].Bracket = 0f;
            options[i].SetRadius(0f);
        }
        Restyle();
    }

    public override float Measure(float width) => RowH;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        AvLay.Place(label.rectTransform, 0f, 0f, LabelW - 4f, s.H);
        float groupW = Mathf.Max(1f, s.W - LabelW);
        AvLay.Place(well.rectTransform, LabelW, 0f, groupW, s.H);
        float innerW = Mathf.Max(1f, groupW - 2f * WellPad);
        float w = AvFlowMath.ColumnWidth(innerW, options.Length, 2f);
        for (int i = 0; i < options.Length; i++) AvLay.Place(options[i].Rect, LabelW + WellPad + i * (w + 2f), WellPad, w, s.H - 2f * WellPad);
    }

    public void Show(int current, int baseValue, bool isEdited)
    {
        for (int i = 0; i < options.Length; i++) { options[i].Latched = i == current; options[i].Armed = isEdited && i == baseValue && i != current; }
        if (edited == isEdited) return; edited = isEdited; label.text = isEdited ? name + " *" : name; Restyle();
    }

    public override void Restyle()
    {
        well.Paint(AvStyleHost.FuiColor("surface-sunken", AvInk.Ground), Color.clear);
        label.color = edited ? AvInk.State(AvState.Caution) : AvInk.Dim;
        foreach (AvControl o in options) o.Restyle();
    }
}

/// <summary>
/// The Wing panel's SUPPLY tab: buy a wingman by choosing aircraft, pilot, loadout, fuel and launch base, watch inbound
/// wingmen, and adopt friendly AI aircraft selected on the map.
/// </summary>
internal sealed class WmcSupply : IWmcPage
{
    private static readonly string ClientWhy = ShopRules.WingReason(WingBlock.Client, default);
    private const int Airframes = 0, CrewAndBase = 1, Equipment = 2;
    private const float RequisitionQuiet = 0.6f;

    private AvFlow flow;
    private WmcSubPages sections;
    private readonly WmcLoadout loadout = new WmcLoadout();
    private bool relayout, snapFresh, client, pinSet, adoptVisible, fitClient, fitSet, pilotClient;
    private WmcContext last;
    private Aircraft caller;
    private FactionHQ hq;
    private ShopWing wing;
    private ShopAirframe air;
    private ShopQuote quote;
    private AircraftDefinition selected, pinSelected, fitFor;
    private Airbase field, pinField;
    private string hint, pinFit, adoptWhy, adoptKey, fitShown;
    private int hintKey = int.MinValue, pinKey = int.MinValue, airCountShown = -1, inboundCount, inboundKey = int.MinValue, adoptSkipped, adoptHash = int.MinValue, adoptShown = int.MinValue, basePage, baseChipKey = -1, baseKey = int.MinValue, modeKey = -1, fuelShown = -1, fitRevision = -1, pilotVersion = int.MinValue;
    private float requisitionQuiet, adoptCost;
    private WmcDispatchCard dispatch;
    private AvControl requisition, adoptButton, editButton;
    private WingPilot pinPilot;
    private WmcAirGrid tiles;
    private AvSection airHead, baseHead, fitHead, pilotHead;
    private readonly AircraftDefinition[] tileDef = new AircraftDefinition[WmcAirGrid.Capacity];
    private readonly InboundRow[] inbound = new InboundRow[8];
    private WmcStripBlock inboundBlock, adoptBlock, baseList;
    private readonly List<Aircraft> recruits = new List<Aircraft>();
    private ConfirmGate adoptGate = new ConfirmGate();
    private WmcTuneRow modeRow, fitRow, fuelRow;
    private AvNote baseEmpty;
    private readonly Airbase[] baseDef = new Airbase[BezelLayout.BaseRows];
    private readonly string[] fitIds = new string[3];
    private WmcPilotCard pilotCard;
    private readonly List<WingPilot> free = new List<WingPilot>();

    public string Hint => hint;

    public void Build(AvFlow pageFlow, AvTicker pageTicker, int index)
    {
        flow = pageFlow; BuildPin(flow); BuildInbound(); BuildAdopt();
        sections = WmcSubPages.AddTabbed(flow, new[] { MfdStrings.Wing.Airframes, MfdStrings.Wing.CrewBase, MfdStrings.Wing.Equipment }, new[] { AvIcon.Plane, AvIcon.UsersGroup, AvIcon.Stack2 });
        BuildAirframe(sections.Flow(Airframes)); BuildPilot(sections.Flow(CrewAndBase)); BuildBase(sections.Flow(CrewAndBase));
        BuildFit(sections.Flow(Equipment)); loadout.BuildEditor(sections.Flow(Equipment));
    }

    private static string StepCaption(string text, string cls) => AvStates.Glyph(WmcState.Of(cls)) + text;

    private void Snapshot(WmcContext c, bool force)
    {
        last = c; snapFresh = force; client = c.Client; WingService w = c.Wing;
        caller = WingRequisition.CallerOf(w, client); hq = WingRequisition.HqOf(caller);
        WingRequisition.RefreshLists(caller, force); WingRequisition.SelectDefault(caller);
        wing = WingRequisition.Wing(caller); if (client) wing.Host = false;
        selected = WingRequisition.Selected; air = selected != null ? WingRequisition.For(selected, hq) : default;
        quote = selected != null ? ShopRules.Quote(wing, air) : default;
        field = selected != null && !client ? WingRequisition.PickField(caller, selected) : null;
    }

    public void Refresh(WmcContext c)
    {
        if (!ReferenceEquals(last, c) || !snapFresh) Snapshot(c, false);
        snapFresh = false;
        RefreshInbound(); RefreshAdopt(c); RefreshAirframe(); RefreshPilot(); RefreshFit(); loadout.Refresh(c, selected); RefreshBase(); RefreshPin();
        if (relayout) { relayout = false; flow.RequestRelayout(); }
        int k = (client ? 1 : 0) + inboundCount * 2;
        if (k != hintKey) { hintKey = k; hint = SupplyWords.Hint(client, inboundCount); }
    }

    public void Shown(WmcContext c) { Snapshot(c, true); pinSet = false; }

    private void BuildPin(AvFlow f)
    {
        dispatch = f.Add(new WmcDispatchCard(f.Content, SupplyWords.Requisition(0f), Requisition));
        requisition = dispatch.Button;
    }

    private void RefreshPin()
    {
        WingPilot pilot = client ? null : WingPilotRoster.Upcoming; string fit = WingRequisition.FitOf(selected); int key;
        unchecked
        {
            key = (int)quote.Wing * 3 + (int)quote.Tile * 29 + (int)(quote.Price * 10f) * 7 + (quote.OverLimit ? 1013 : 0)
                + WingRequisition.FuelPercent * 131 + inboundCount * 17 + wing.FactionAi * 37 + (int)(wing.FactionAiLimit * 10f) * 41
                + wing.Members * 43 + wing.Pending * 47 + (int)wing.Mode * 53 + (client ? 59 : 0) + wing.PlayerRank * 61
                + (wing.Sandbox ? 67 : 0) + (int)ShopRules.WingBlocker(wing) * 71 + Mathf.RoundToInt(wing.Funds * 10f) * 73 + air.FactionStock * 79;
        }
        if (pinSet && key == pinKey && ReferenceEquals(selected, pinSelected) && ReferenceEquals(pilot, pinPilot) && ReferenceEquals(field, pinField) && ReferenceEquals(fit, pinFit)) return;
        pinSet = true; pinKey = key; pinSelected = selected; pinPilot = pilot; pinField = field; pinFit = fit;
        string cls = "info", word = client ? "CLIENT" : ShopRules.State(quote, selected != null, inboundCount, out cls), blocker;
        if (selected == null)
        {
            WingBlock b = client ? WingBlock.Client : ShopRules.WingBlocker(wing);
            string why = b != WingBlock.None ? ShopRules.WingReason(b, wing) : "";
            blocker = why.Length > 0 ? "BLOCKED · " + why : null;
            dispatch.Set(word, WmcState.Of(cls), MfdStrings.Wing.NoAirframe, null, "", blocker, blocker != null ? "warn" : "");
            dispatch.SetMeta("");
        }
        else
        {
            string line = ShopRules.DispatchLine(pilot != null ? WmcText.Cut(pilot.Callsign, PilotPick.CallsignChars) : null, SupplyWords.Fit(fit),
                WingRequisition.FuelPercent, field != null ? BaseName.Short(WingRequisition.NameOf(field)) : null);
            blocker = ShopRules.Blocker(quote, wing, air);
            string runway = field != null ? SupplyWords.ShortRunway(selected.unitName, SupplyWords.Code(selected.code, selected.unitName), WingRequisition.RunwayOf(field), WingRequisition.FuelPercent) : null;
            string level = blocker != null || runway != null ? "warn" : quote.OverLimit ? "info" : "ok";
            dispatch.Set(word, WmcState.Of(cls), selected.unitName + " · " + Credits.Price(quote.Price), IconFactory.Aircraft(selected), line, blocker ?? runway ?? (quote.OverLimit ? ShopRules.OverLimitNote(wing) : null), level);
            dispatch.SetMeta(client ? "" : SupplyWords.FundsAfter(wing.Sandbox, quote.Price, wing.Funds, air.FactionStock));
        }
        bool go = !client && selected != null && quote.Allowed;
        requisition.Label = selected != null ? SupplyWords.Requisition(quote.Price) : MfdStrings.Wing.Requisition;
        requisition.SetStyle(go ? AvButtonStyle.Primary : AvButtonStyle.Default);
        requisition.Interactable = go;
        relayout = true;
    }

    private void Requisition()
    {
        if (last == null || Time.unscaledTime < requisitionQuiet) return;
        WmcUi.Order(last, () =>
        {
            AircraftDefinition d = WingRequisition.Selected; if (d == null) return;
            if (!ReferenceEquals(pinSelected, d)) WmcPanel.Instance?.Refresh();
            OrderResult sent = WingOrders.Run(new WingOrder
            {
                Kind = OrderKind.Call, Number = 1,
                Call = new CallSpec { Airframe = d.jsonKey, Field = pinField != null ? WingRequisition.KeyOf(pinField) : null, Pilot = pinPilot != null ? pinPilot.Callsign : null, Fit = pinFit, Fuel = WingRequisition.FuelPercent / 100f },
            });
            if (sent.Accepted) requisitionQuiet = Time.unscaledTime + RequisitionQuiet;
            WmcPanel.Instance?.Refresh();
        });
    }

    private void BuildAirframe(AvFlow f) { airHead = f.Section(AvIcon.Plane, MfdStrings.Wing.AvailableAircraft); tiles = f.Add(new WmcAirGrid(f.Content, PickTile)); }

    private void RefreshAirframe()
    {
        List<AircraftDefinition> cat = WingRequisition.Catalogue;
        if (cat.Count != airCountShown) { airCountShown = cat.Count; airHead.SetCaption(StepCaption(cat.Count > 0 ? WmcText.N(cat.Count) : MfdStrings.Wing.NoneListed, cat.Count > 0 ? "live" : "warn")); relayout = true; }
        tiles.ShowEmpty(cat.Count > 0 || caller == null ? null : SupplyWords.NoneOffered);
        for (int s = 0; s < WmcAirGrid.Capacity; s++)
        {
            if (s >= cat.Count) { tileDef[s] = null; tiles.Hide(s); continue; }
            AircraftDefinition d = cat[s]; tileDef[s] = d;
            ShopAirframe a = WingRequisition.For(d, hq); ShopQuote q = ShopRules.Quote(wing, a); bool sel = ReferenceEquals(d, selected); int key;
            unchecked { key = d.GetHashCode() * 31 + (int)q.Tile * 7 + (int)(q.Price * 10f) * 131 + a.FactionStock * 1009 + (int)q.Wing * 19 + (sel ? 3 : 0) + (wing.Sandbox ? 5 : 0) + (q.OverLimit ? 11 : 0); }
            if (!tiles.NeedsBind(s, key)) continue;
            bool blocked = q.Tile != TileBlock.None;
            // The dispatch card explains the wing-wide limit. Reserve tile warnings for individual blockers.
            string reason = blocked ? AirReason(q, a) : wing.Sandbox ? "" : WmcText.N(a.FactionStock) + " LEFT";
            string level = q.Tile == TileBlock.Funds ? "bad" : blocked ? "warn" : "";
            RoleOf(d, out string roleTag, out Color roleColor);
            tiles.Bind(s, IconFactory.Aircraft(d), SupplyWords.Code(d.code, d.unitName), SupplyWords.Name(d.unitName, d.code),
                Credits.Price(q.Price), reason, level, sel ? "live" : blocked ? "warn" : "inert", sel, true, TileTip(d, q, a), roleTag, roleColor);
            relayout = true;
        }
    }

    private static void RoleOf(AircraftDefinition d, out string tag, out Color color)
    {
        if (d == null) { tag = ""; color = AvInk.Dim; return; }
        string code = d.code ?? "";
        string name = d.unitName ?? "";
        if (code.StartsWith("EW-", StringComparison.OrdinalIgnoreCase)
            || name.IndexOf("Medusa", StringComparison.OrdinalIgnoreCase) >= 0
            || (d.roleIdentity.antiRadar >= 0.7f && d.roleIdentity.antiAir < 0.4f))
        { tag = "EW"; color = AvStyleHost.FuiColor("picked", AvTheme.Picked); return; }
        if (code.StartsWith("SFB-", StringComparison.OrdinalIgnoreCase)
            || code.StartsWith("B-", StringComparison.OrdinalIgnoreCase)
            || name.IndexOf("Darkreach", StringComparison.OrdinalIgnoreCase) >= 0)
        { tag = "BMB"; color = AvInk.State(AvState.Danger); return; }
        AirframeClass cls = ProfileReader.ClassOf(d);
        if (code.StartsWith("VL-", StringComparison.OrdinalIgnoreCase)
            || cls == AirframeClass.Tiltwing
            || name.IndexOf("Tarantula", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("Megaplane", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("Skylark", StringComparison.OrdinalIgnoreCase) >= 0
            || (d.captureCapacity > 0 && d.roleIdentity.antiSurface < 0.4f && d.roleIdentity.antiAir < 0.4f))
        { tag = "TRN"; color = AvInk.Dim; return; }
        if (cls == AirframeClass.Rotary
            || code.StartsWith("UH-", StringComparison.OrdinalIgnoreCase)
            || code.StartsWith("SAH-", StringComparison.OrdinalIgnoreCase)
            || code.StartsWith("CH-", StringComparison.OrdinalIgnoreCase)
            || code.StartsWith("AH-", StringComparison.OrdinalIgnoreCase))
        { tag = "HEL"; color = AvInk.State(AvState.Ready); return; }
        if (code.StartsWith("A-", StringComparison.OrdinalIgnoreCase)
            || code.StartsWith("T/A-", StringComparison.OrdinalIgnoreCase)
            || code.StartsWith("CI-", StringComparison.OrdinalIgnoreCase)
            || d.roleIdentity.antiSurface > d.roleIdentity.antiAir + 0.15f)
        { tag = "ATK"; color = AvInk.State(AvState.Caution); return; }
        tag = "FTR"; color = AvInk.State(AvState.Info);
    }

    private static string AirReason(in ShopQuote q, in ShopAirframe a) => q.Tile == TileBlock.Funds ? MfdStrings.Wing.Funds : ShopRules.TileFoot(q, a, false);
    private string TileTip(AircraftDefinition d, in ShopQuote q, in ShopAirframe a)
    {
        string why = q.Tile == TileBlock.None && q.Wing != WingBlock.None ? ShopRules.WingReason(q.Wing, wing) : ShopRules.TileFoot(q, a, wing.Sandbox);
        return why.Length > 0 ? d.unitName + " · " + why : d.unitName;
    }
    private void PickTile(int slot) { AircraftDefinition d = slot >= 0 && slot < tileDef.Length ? tileDef[slot] : null; if (d != null) { WingRequisition.Selected = d; WmcPanel.Instance?.Refresh(); } }

    private void BuildFit(AvFlow f)
    {
        fitHead = f.Section(AvIcon.Settings, MfdStrings.Wing.FitFuel);
        fitRow = f.Add(new WmcTuneRow(f.Content, MfdStrings.Wing.Stores, new[] { MfdStrings.Wing.Auto, MfdStrings.Wing.YourLoadout, MfdStrings.Wing.CustomUpper }, PickFit, AvIcon.Stack2));
        var fuel = new string[SupplyWords.FuelSteps.Length]; for (int i = 0; i < fuel.Length; i++) fuel[i] = SupplyWords.FuelSteps[i] + " %";
        fuelRow = f.Add(new WmcTuneRow(f.Content, MfdStrings.Wing.Fuel, fuel, SetFuel, AvIcon.Gauge));
        editButton = f.Buttons(new AvControl.Spec(MfdStrings.Wing.EditLoadout, EditFit, AvButtonStyle.Default, AvIcon.Stack2)).Controls[0];
    }

    private void RefreshFit()
    {
        string fit = WingRequisition.FitOf(selected); int fuel = WingRequisition.FuelPercent, revision = WingLoadoutTemplates.Revision;
        if (fitSet && ReferenceEquals(selected, fitFor) && ReferenceEquals(fit, fitShown) && fuel == fuelShown && client == fitClient && revision == fitRevision) return;
        fitSet = true; fitFor = selected; fitShown = fit; fuelShown = fuel; fitClient = client; fitRevision = revision; relayout = true;
        LoadoutTemplateRecord custom = selected != null ? WingLoadoutTemplates.CustomFor(selected) : null;
        fitIds[0] = null; fitIds[1] = CallSpec.YourLoadout; fitIds[2] = custom?.Id;
        int at = fit == null ? 0 : fit == CallSpec.YourLoadout ? 1 : custom != null && fit == custom.Id ? 2 : 0;
        fitRow.Show(selected != null ? at : -1, -1, false);
        fitHead.SetCaption(selected == null ? "" : MfdStrings.Wing.FuelFormat(SupplyWords.Fit(fit), fuel));
        string why = client ? ClientWhy : selected == null ? "Pick an airframe first." : null;
        for (int i = 0; i < fitIds.Length; i++)
        {
            AvControl c = fitRow.Options[i]; bool on = why == null && (i < 2 || custom != null);
            c.Interactable = on;
            AvTip.Set(c.Rect, on ? null : why ?? "Create a custom loadout first.");
        }
        WmcCtrl.SetControl(editButton, why == null);
        AvTip.Set(editButton.Rect, why);
        fuelRow.Show(SupplyWords.FuelIndex(fuel), -1, false);
        WmcCtrl.BindRow(fuelRow.Options, !client);
    }

    private void PickFit(int i) { if (!client && selected != null && i >= 0 && i < fitIds.Length && (i != 2 || fitIds[2] != null)) { WingRequisition.SetFit(selected, fitIds[i]); WmcPanel.Instance?.Refresh(); } }
    private void EditFit() { if (!client && selected != null) { editButton.Latched = !loadout.IsOpen; loadout.SetOpen(editButton.Latched); WmcPanel.Instance?.Refresh(); } }
    private void SetFuel(int step) { if (!client && step >= 0 && step < SupplyWords.FuelSteps.Length) { WingRequisition.FuelPercent = SupplyWords.FuelSteps[step]; WmcPanel.Instance?.Refresh(); } }

    private void BuildBase(AvFlow f)
    {
        baseHead = f.Section(AvIcon.BuildingBank, MfdStrings.Wing.LaunchBase);
        modeRow = f.Add(new WmcTuneRow(f.Content, MfdStrings.Wing.LaunchFrom, new[] { MfdStrings.Wing.Nearest, MfdStrings.Wing.AnyField }, i => SetMode(i == 0 ? LaunchMode.Nearest : LaunchMode.Any), AvIcon.Runway));
        baseList = f.Add(new WmcStripBlock(f.Content, "Airfields", BezelLayout.BaseRows, TurnBases, (row, k) => ToggleBase(row), new AvControl.Spec(MfdStrings.Wing.On, null, AvButtonStyle.Default)));
        baseEmpty = f.Add(new AvNote(f.Content) { CollapseEmpty = true });
    }

    private void RefreshBase()
    {
        List<Airbase> fields = WingRequisition.Fields;
        modeRow.Show(WingRequisition.Mode == LaunchMode.Nearest ? 0 : 1, -1, false);
        if ((client ? 1 : 0) != modeKey)
        {
            modeKey = client ? 1 : 0;
            WmcCtrl.SetControl(modeRow.Options[0], !client);
            WmcCtrl.SetControl(modeRow.Options[1], !client);
        }
        int per = BezelLayout.BaseRows, pages = Pages.Count(fields.Count, per);
        basePage = Pages.Clamp(basePage, fields.Count, per);
        int on = 0, key = fields.Count * 7919 + (client ? 1 : 0) + basePage * 17;
        unchecked
        {
            foreach (Airbase f in fields)
            {
                if (f == null) continue;
                bool isOn = WingRequisition.IsOn(f); if (isOn) on++;
                string status = selected == null ? (isOn ? "ON" : "OFF") : WingRequisition.Status(f, selected);
                key = key * 31 + f.GetHashCode() + (isOn ? 3 : 0) + (ReferenceEquals(f, field) ? 5 : 0) + (status != null ? status.GetHashCode() * 7 : 0) + (selected != null ? 11 : 0);
                if (caller != null) key += Mathf.RoundToInt((f.transform.position - caller.transform.position).magnitude / 1000f) * 13;
            }
        }
        int chip = on * 1000 + fields.Count;
        if (chip != baseChipKey)
        {
            baseChipKey = chip; baseHead.SetCaption(StepCaption(SupplyWords.BaseChip(on, fields.Count), on > 0 ? "live" : "warn"));
            baseEmpty.Set(fields.Count == 0 && caller != null ? SupplyWords.NoField : ""); relayout = true;
        }
        if (key == baseKey) return;
        baseKey = key; int first = basePage * per;
        for (int s = 0; s < per; s++) { Airbase f = first + s < fields.Count ? fields[first + s] : null; baseDef[s] = f; if (f == null) baseList.Hide(s); else BindBase(s, f); }
        baseList.SetPaging(basePage, pages, (first + 1) + "-" + Mathf.Min(fields.Count, first + per) + " OF " + fields.Count); relayout = true;
    }

    private void BindBase(int slot, Airbase f)
    {
        if (f == null) { baseList.Hide(slot); return; }
        bool isOn = WingRequisition.IsOn(f), picked = ReferenceEquals(f, field);
        string status = selected == null ? (isOn ? "ON" : "OFF") : WingRequisition.Status(f, selected);
        AvState state = status == "READY" ? AvState.Ready : status == "OFF" || status == "SHORT" ? AvState.Caution : isOn ? AvState.Info : AvState.Inert;
        string km = caller != null ? SupplyWords.FieldDistance((f.transform.position - caller.transform.position).magnitude / 1000f) : "";
        string sub = (km.Length > 0 ? km : "") + (picked ? (km.Length > 0 ? " · " : "") + "LAUNCH FIELD" : "");
        baseList.SetIcon(slot, AvIcon.Runway);
        baseList.Set(slot, "●", state, BaseName.Short(WingRequisition.NameOf(f), 40), sub, -1f, AvStates.Glyph(state) + status, state, picked ? AvState.Ready : state);
        AvControl toggle = baseList.Button(slot, 0); toggle.Label = isOn ? MfdStrings.Wing.On : MfdStrings.Wing.Off; toggle.Latched = isOn;
        WmcCtrl.SetControl(toggle, !client);
    }

    private void TurnBases(int dir) { basePage = Pages.Clamp(basePage + dir, WingRequisition.Fields.Count, BezelLayout.BaseRows); baseKey = int.MinValue; WmcPanel.Instance?.Refresh(); }
    private void SetMode(LaunchMode mode) { if (!client) { WingRequisition.Mode = mode; WmcPanel.Instance?.Refresh(); } }
    private void ToggleBase(int slot) { Airbase f = slot >= 0 && slot < baseDef.Length ? baseDef[slot] : null; if (!client && f != null) { WingRequisition.SetOn(f, !WingRequisition.IsOn(f)); WmcPanel.Instance?.Refresh(); } }

    private void BuildInbound() { inboundBlock = flow.Add(new WmcStripBlock(flow.Content, "Inbound", BezelLayout.InboundMax, null, null)); inboundBlock.SetShown(false); }

    private void RefreshInbound()
    {
        inboundCount = client || SpawnService.Instance == null ? 0 : SpawnService.Instance.Inbound(inbound);
        int rows = BezelLayout.InboundRows(inboundCount);
        if (inboundBlock.Shown != rows > 0) { inboundBlock.SetShown(rows > 0); inboundKey = int.MinValue; relayout = true; }
        int key = rows * 7919 + inboundCount;
        unchecked
        {
            for (int i = 0; i < rows; i++)
            {
                InboundRow row = inbound[i];
                key = key * 31 + (int)row.Phase * 100003 + (float.IsNaN(row.Eta) ? 99999 : (int)row.Eta);
                key = key * 31 + (row.Type != null ? row.Type.GetHashCode() : 0) + (row.Pilot != null ? row.Pilot.GetHashCode() * 3 : 0) + (row.Field != null ? row.Field.GetHashCode() * 7 : 0);
            }
        }
        if (key == inboundKey) return; inboundKey = key;
        for (int i = 0; i < inboundBlock.Capacity; i++) if (i >= rows) inboundBlock.Hide(i); else BindInbound(i);
        relayout = true;
    }

    private void BindInbound(int item)
    {
        bool more = item == BezelLayout.InboundMax - 1 && inboundCount > BezelLayout.InboundMax; InboundRow r = inbound[item];
        if (more) { inboundBlock.SetIcon(item, AvIcon.None); inboundBlock.Set(item, "", AvState.Inert, InboundWords.More(inboundCount - (BezelLayout.InboundMax - 1)), "", -1f, "", AvState.Inert, AvState.Inert); return; }
        AvState state = r.Phase == InboundPhase.Queued || r.Phase == InboundPhase.Spawning ? AvState.Inert : r.Phase == InboundPhase.Joining ? AvState.Ready : AvState.Info;
        string code = r.Type != null ? SupplyWords.Code(r.Type.code, r.Type.unitName) : WmcText.Unknown;
        string pilot = r.Pilot != null ? WmcText.Cut(r.Pilot.Callsign, PilotPick.CallsignChars) : null;
        string sub = (pilot != null ? pilot + " · " : "") + InboundWords.Phase(r.Phase) + (r.Field != null ? " · " + BaseName.Short(WingRequisition.NameOf(r.Field)).ToUpperInvariant() : "");
        inboundBlock.SetIcon(item, AvIcon.Plane);
        inboundBlock.Set(item, "INBOUND", AvState.Info, code, sub, SupplyWords.InboundProgress(r.Phase), float.IsNaN(r.Eta) ? "" : "JOIN " + LegMath.Clock(r.Eta), AvState.Info, state);
    }

    private void BuildAdopt()
    {
        adoptBlock = flow.Add(new WmcStripBlock(flow.Content, "Adopt", 1, null, (r, k) => Adopt(), new AvControl.Spec(MfdStrings.Wing.Adopt, null, AvButtonStyle.Primary)));
        adoptBlock.SetShown(false); adoptButton = adoptBlock.Button(0, 0);
    }

    private void CountAdopt(WmcContext c)
    {
        recruits.Clear(); adoptCost = 0f; adoptSkipped = 0; adoptWhy = null;
        WingService w = c.Wing; DynamicMap map = SceneSingleton<DynamicMap>.i; Aircraft player = w != null ? w.Player : null;
        if (map == null || w == null || client || player == null || map.selectedIcons == null) return;
        int room = WingService.MaxMembers - w.Members.Count - (SpawnService.Instance != null ? SpawnService.Instance.PendingTotal : 0);
        foreach (MapIcon icon in map.selectedIcons)
        {
            if (!(icon is UnitMapIcon u) || !(u.unit is Aircraft a) || a == player || a.NetworkHQ != player.NetworkHQ || w.IsMember(a)) continue;
            string why;
            if (recruits.Count >= room || recruits.Count >= WingOrder.MaxUnits) why = "the wing is full";
            else if (w.CanRecruit(a, out why)) { CallQuote q = WingAdoption.Quote(a, adoptCost); if (q.Allowed) { recruits.Add(a); adoptCost += q.Charge; continue; } why = q.Reason; }
            adoptSkipped++; if (adoptWhy == null) adoptWhy = why;
        }
    }

    private void RefreshAdopt(WmcContext c)
    {
        CountAdopt(c); adoptVisible = AdoptRow.Visible(recruits.Count, client);
        if (adoptBlock.Shown != adoptVisible) { adoptBlock.SetShown(adoptVisible); adoptShown = int.MinValue; relayout = true; }
        int hash = recruits.Count; unchecked { foreach (Aircraft a in recruits) hash = hash * 486187739 + (int)a.persistentID.Id; }
        if (hash != adoptHash) { adoptHash = hash; adoptGate = new ConfirmGate(); adoptKey = adoptVisible ? AdoptRow.Key(RecruitIds()) : null; }
        if (!adoptVisible) return;
        bool asking = adoptKey != null && adoptGate.IsArmed(adoptKey, Time.unscaledTime); int key;
        unchecked { key = hash * 31 + (int)(adoptCost * 10f) * 7 + adoptSkipped * 131 + (asking ? 1 : 0) + (adoptWhy != null ? adoptWhy.GetHashCode() : 0); }
        if (key == adoptShown) return; adoptShown = key;
        adoptButton.Label = asking ? MfdStrings.Wing.AdoptUpper : MfdStrings.Wing.Adopt; adoptButton.Latched = asking;
        AircraftDefinition first = recruits.Count > 0 ? recruits[0].definition : null;
        string what = first != null ? SupplyWords.Code(first.code, first.unitName) : WmcText.Unknown;
        adoptBlock.SetIcon(0, AvIcon.Plus);
        adoptBlock.Set(0, "ADOPT", AvState.Info, recruits.Count > 1 ? what + " ×" + recruits.Count : what, AdoptRow.Note(adoptSkipped, adoptWhy), -1f, Credits.Price(adoptCost), AvState.Info, AvState.Info);
        relayout = true;
    }

    private uint[] RecruitIds() { var units = new uint[recruits.Count]; for (int i = 0; i < units.Length; i++) units[i] = recruits[i].persistentID.Id; return units; }

    private void Adopt()
    {
        if (last == null || recruits.Count == 0 || adoptKey == null) return;
        WmcUi.Order(last, () =>
        {
            if (!adoptGate.Press(adoptKey, Time.unscaledTime)) { WingToast.Show(AdoptRow.Ask(recruits.Count, adoptCost)); adoptShown = int.MinValue; WmcPanel.Instance?.Refresh(); return; }
            if (!WingOrders.Run(new WingOrder { Kind = OrderKind.Recruit, Units = RecruitIds() }).Accepted) return;
            DynamicMap map = SceneSingleton<DynamicMap>.i; CombatHUD hud = SceneSingleton<CombatHUD>.i;
            bool flying = hud != null && hud.aircraft != null && !hud.aircraft.disabled; WingService w = last.Wing;
            foreach (Aircraft a in recruits)
            {
                if (a == null || w == null || !w.IsMember(a)) continue;
                if (flying && hud.GetTargetList().Contains(a)) hud.DeSelectUnit(a); else if (map != null) map.DeselectIcon(a);
            }
            recruits.Clear(); WmcPanel.Instance?.Refresh();
        });
    }

    private void BuildPilot(AvFlow f) { pilotHead = f.Section(AvIcon.User, MfdStrings.Wing.PilotCrew); pilotCard = f.Add(new WmcPilotCard(f.Content, StepPilot)); SetStepper(true); }

    private void RefreshPilot()
    {
        int v = WingPilotRoster.Version; if (v == pilotVersion && client == pilotClient) return;
        pilotVersion = v; pilotClient = client; relayout = true;
        if (client) { pilotCard.Set(WmcText.Unknown, "THE HOST KEEPS THE ROSTER", "", AvState.Inert); pilotCard.Portrait.SetPilot(null); pilotHead.SetCaption(StepCaption(WmcText.Unknown, "inert")); SetStepper(false); return; }
        WingPilotRoster.FreePilots(free); WingPilot up = WingPilotRoster.Upcoming; int i = PilotPick.Index(free.IndexOf(up), free.Count);
        pilotCard.Set(PilotPick.NameLine(up?.Callsign, up?.Name), PilotPick.RankLine(up != null ? WingPilotRoster.RankName(up.Rank) : null, up != null ? up.Xp : 0), PilotPick.Status(up != null), up != null ? AvState.Info : AvState.Inert);
        pilotCard.Portrait.SetPilot(up); pilotHead.SetCaption(StepCaption(SupplyWords.PilotCaption(i, free.Count), free.Count > 0 ? "live" : "info"));
        SetStepper(free.Count > 1);
    }

    private void SetStepper(bool on)
    {
        WmcCtrl.SetControl(pilotCard.Prev, on);
        WmcCtrl.SetControl(pilotCard.Next, on);
    }

    private void StepPilot(int dir)
    {
        if (client) return; WingPilotRoster.FreePilots(free); if (free.Count <= 1) return;
        int i = PilotPick.Index(free.IndexOf(WingPilotRoster.Upcoming), free.Count);
        WingPilotRoster.Select(free[PilotPick.Step(i, free.Count, dir)]); WmcPanel.Instance?.Refresh();
    }
}

internal static class LegMath
{
    public static string Clock(float seconds)
    { if (float.IsNaN(seconds) || float.IsInfinity(seconds) || seconds < 0f) return "—"; int s = (int)Math.Round(seconds); return (s / 60).ToString(CultureInfo.InvariantCulture) + ":" + (s % 60).ToString("00", CultureInfo.InvariantCulture); }
}

internal static class AdoptRow
{
    public const int NoteChars = 38;
    public static bool Visible(int n, bool client) => n > 0 && !client;
    public static string Ask(int n, float price) => MfdStrings.Wing.AdoptAircraftForPressAdoptAgain(WmcText.N(n), Credits.Price(price));
    public static string Note(int skipped, string reason)
    {
        if (skipped <= 0) return "FRIENDLY AI SELECTED ON THE MAP";
        string head = "+" + WmcText.N(skipped) + " CANNOT JOIN";
        return string.IsNullOrEmpty(reason) ? head : WmcText.Cut(head + " · " + reason.ToUpperInvariant(), NoteChars);
    }
    public static string Key(IReadOnlyList<uint> ids) => string.Join(",", ids);
}

/// <summary>
/// The fold-out loadout editor on the SUPPLY tab: picks weapons per hardpoint, keeps mirrored stations linked, checks rank
/// and warhead limits, and sets the livery that aircraft type's wingmen wear.
/// </summary>
internal sealed class WmcLoadout
{
    private const string EmptyStationText = MfdStrings.Wing.Empty;
    private AvFlow flow;
    private bool relayout, client, open, resolvedTactical, resolvedStrategic;
    public bool IsOpen => open;
    private readonly List<AvPart> folds = new List<AvPart>(8);
    private AircraftDefinition airframe, resolvedAirframe, liveryFor;
    private StationLayout layout;
    private LoadoutTemplateRecord current;
    private readonly List<string> keys = new List<string>(), standard = new List<string>(), knownKeys = new List<string>(), liveryTokens = new List<string>();
    private FactionHQ hq;
    private MissionFacts mission;
    private FitSummary summary;
    private StoreFacts[] setFacts = Array.Empty<StoreFacts>();
    private WingLoadoutCatalog.StoreOption[] setOptions = Array.Empty<WingLoadoutCatalog.StoreOption>();
    private bool[] fittedSets = Array.Empty<bool>(), clearedSets = Array.Empty<bool>();
    private int pageKey = int.MinValue, resolvedRevision = -1, resolvedRank = -1, selStation = -1, pickerPage, splitVersion;
    private string liveryValue = "";
    private WmcBuildCard card;
    private AvStepper liveryRow;
    private readonly List<WingLoadoutTemplates.LiveryOption> liveries = new List<WingLoadoutTemplates.LiveryOption>();
    private Faction liveryFaction;
    private AvSection hpHead;
    private AvNote hpEmpty;
    private WmcStationBoard hpBoard;
    private WmcStorePicker picker;
    private readonly List<WingLoadoutCatalog.StoreOption> stores = new List<WingLoadoutCatalog.StoreOption>();
    private readonly List<int> pylonCounts = new List<int>();
    private readonly List<bool> mirroredStations = new List<bool>();
    private readonly HashSet<int> splitPairs = new HashSet<int>();
    private struct PickerEntry { public string Key, Name, Verdict, Level, Tip; public bool Selected; }
    private readonly List<PickerEntry> entries = new List<PickerEntry>();

    private T Fold<T>(AvFlow f, T part) where T : AvPart { f.Add(part); part.SetShown(false); folds.Add(part); return part; }

    public void BuildEditor(AvFlow pageFlow) { flow = pageFlow; BuildCard(flow); BuildHardpoints(flow); BuildLivery(flow); }

    public bool SetOpen(bool on)
    {
        if (on == open) return false; open = on;
        foreach (AvPart fold in folds) fold.SetShown(on);
        if (on) { liveryFor = null; pageKey = int.MinValue; }
        flow.RequestRelayout(); return true;
    }

    private void ReadFaction()
    {
        GameManager.GetLocalPlayer(out Player player);
        hq = player != null && player.HQ != null ? player.HQ : WingService.Instance != null && WingService.Instance.Leader != null ? WingService.Instance.Leader.NetworkHQ : null;
        mission = WingLoadoutCatalog.Mission(player != null ? player.PlayerRank : 0);
    }

    private bool Editable => !client && layout != null && airframe != null && !string.IsNullOrEmpty(airframe.jsonKey);

    private void Resolve()
    {
        layout = airframe != null ? WingLoadoutCatalog.Layout(airframe) : null;
        LoadoutTemplateRecord t = airframe != null ? WingLoadoutTemplates.CustomFor(airframe) : null;
        int rev = WingLoadoutTemplates.Revision;
        if (ReferenceEquals(t, current) && rev == resolvedRevision && ReferenceEquals(airframe, resolvedAirframe) && mission.Rank == resolvedRank
            && mission.TacticalOpen == resolvedTactical && mission.StrategicOpen == resolvedStrategic) return;
        if (!ReferenceEquals(airframe, resolvedAirframe)) { selStation = -1; pickerPage = 0; splitPairs.Clear(); hpBoard.SetPage(0); }
        current = t; resolvedRevision = rev; resolvedAirframe = airframe; resolvedRank = mission.Rank; resolvedTactical = mission.TacticalOpen; resolvedStrategic = mission.StrategicOpen;
        keys.Clear(); if (current != null) keys.AddRange(current.MountKeys); else if (airframe != null) WingLoadoutCatalog.StandardKeys(airframe, keys);
        if (layout != null) layout.Normalize(keys);
        int sets = layout != null ? layout.Sets : 0;
        if (setFacts.Length != sets) setFacts = new StoreFacts[sets]; if (setOptions.Length != sets) setOptions = new WingLoadoutCatalog.StoreOption[sets];
        for (int s = 0; s < sets; s++)
        {
            WingLoadoutCatalog.StoreOption o = WingLoadoutCatalog.StoreOn(airframe, s, keys[s]); setOptions[s] = o; StoreFacts f = o.Facts;
            if (f.Known) f.Refused = !StoreRules.Flies(StoreRules.Check(WingLoadoutCatalog.FactsOf(o, hq), mission));
            setFacts[s] = f;
        }
        summary = layout != null ? LoadoutSummary.Of(layout, setFacts) : default;
        if (fittedSets.Length != sets) { fittedSets = new bool[sets]; clearedSets = new bool[sets]; }
        for (int s = 0; s < sets; s++) fittedSets[s] = setFacts[s].Known && !setFacts[s].Refused;
        if (layout != null) layout.WillClear(fittedSets, clearedSets);
        pageKey = int.MinValue;
    }

    private int RankFor(in WingLoadoutCatalog.StoreOption o) => (int)(o.Strategic ? mission.StrategicMinRank : mission.TacticalMinRank);

    public void Refresh(WmcContext c, AircraftDefinition selected)
    {
        if (!open) return; client = c.Client; airframe = selected; ReadFaction(); Resolve();
        string fit = WingRequisition.FitOf(airframe); int key;
        unchecked
        {
            key = (current != null ? current.Id.GetHashCode() : 1) + WingLoadoutTemplates.Revision * 31 + (airframe != null ? airframe.GetHashCode() : 0)
                + selStation * 7 + pickerPage * 131 + hpBoard.Page * 197 + (client ? 3 : 0) + splitVersion * 211
                + (fit != null ? fit.GetHashCode() : 0) + mission.Rank * 13 + (mission.TacticalOpen ? 19 : 0) + (mission.StrategicOpen ? 23 : 0);
        }
        if (key != pageKey)
        { pageKey = key; RefreshCard(fit); RefreshHardpoints(); RefreshLivery(); relayout = true; }
        if (relayout) { relayout = false; flow.RequestRelayout(); }
    }

    private void BuildCard(AvFlow f) => card = Fold(f, new WmcBuildCard(f.Content));

    private void RefreshCard(string fit)
    {
        string code = airframe != null ? SupplyWords.Code(airframe.code, airframe.unitName) : WmcText.Unknown, state = "warn";
        string word = layout != null ? LoadoutWords.Chip(current != null, current != null && fit == current.Id, out state) : airframe == null ? "NONE" : "UNREADABLE";
        Sprite icon = airframe != null ? IconFactory.Aircraft(airframe) : null;
        string chain = airframe == null ? LoadoutWords.NoAirframe : layout == null ? LoadoutWords.Unreadable : LoadoutWords.Build(summary, summary.Refused);
        card.Set(airframe != null ? LoadoutWords.Title(code, current != null) : MfdStrings.Wing.NoAirframe, chain, word, state, state, icon, summary.Stations > 0 ? (float)summary.Fitted / summary.Stations : 0f);
    }

    private void BuildLivery(AvFlow f) =>
        liveryRow = Fold(f, new AvStepper(f.Content, MfdStrings.Wing.Livery, () => liveryValue, () => StepLivery(-1), () => StepLivery(1)) { ValueMax = 160f });

    private void RefreshLivery()
    {
        Faction faction = hq != null ? hq.faction : null;
        if (!ReferenceEquals(liveryFor, airframe) || !ReferenceEquals(liveryFaction, faction))
        {
            liveryFor = airframe; liveryFaction = faction; WingLoadoutTemplates.Liveries(airframe, faction, liveries);
            liveryTokens.Clear(); foreach (WingLoadoutTemplates.LiveryOption o in liveries) liveryTokens.Add(o.Token);
        }
        int i = LiveryChoice.IndexOf(liveryTokens, WingLoadoutTemplates.LiveryTokenOf(airframe)); bool offered = airframe != null && liveries.Count > 1;
        string name = LoadoutWords.Livery(liveries.Count > 0 ? liveries[i].Label : LoadoutWords.Standard);
        liveryValue = liveries.Count > 0 ? name + " · " + (i + 1) + "/" + liveries.Count : name;
        liveryRow.Refresh();
        string tip = client ? LoadoutWords.ClientWhy : offered ? "STANDARD is the faction's own."
            : airframe == null ? "Pick an airframe first." : "This faction offers no other livery for it.";
        WmcCtrl.SetControl(liveryRow.Minus, offered && !client);
        AvTip.Set(liveryRow.Rect, tip);
        WmcCtrl.SetControl(liveryRow.Plus, offered && !client);
    }

    private void StepLivery(int dir)
    {
        if (client || airframe == null || liveries.Count <= 1) return;
        int i = LiveryChoice.IndexOf(liveryTokens, WingLoadoutTemplates.LiveryTokenOf(airframe));
        WingLoadoutTemplates.SetLivery(airframe, liveryTokens[LiveryChoice.Step(i, liveries.Count, dir)]); WmcPanel.Instance?.Refresh();
    }

    private void BuildHardpoints(AvFlow f)
    {
        hpHead = Fold(f, new AvSection(f.Content, AvIcon.Stack2, MfdStrings.Wing.Hardpoints));
        hpEmpty = Fold(f, new AvNote(f.Content) { CollapseEmpty = true });
        hpBoard = Fold(f, new WmcStationBoard(f.Content, SelectStation, ClearStation, TurnStations, ToggleLink));
        picker = Fold(f, new WmcStorePicker(f.Content, PickStore, TurnStores));
    }

    private void RefreshHardpoints()
    {
        int stations = layout != null ? layout.Stations : 0;
        string note = layout != null ? LoadoutWords.Stations(summary) + " FITTED" : "";
        if (layout != null && summary.Blocked > 0) note += " · " + AvNum.Fixed(summary.Blocked, 0) + " BLOCKED";
        hpHead.SetCaption(note);
        string empty = airframe == null ? LoadoutWords.NoAirframe : layout == null ? LoadoutWords.Unreadable : null;
        hpEmpty.Set(empty ?? ""); int n = empty == null ? stations : 0;
        pylonCounts.Clear(); mirroredStations.Clear();
        for (int st = 0; st < n; st++) { pylonCounts.Add(layout.PylonsAt(st)); mirroredStations.Add(layout.MirrorsPrevious(st)); }
        hpBoard.SetStations(n, pylonCounts, mirroredStations);
        if (selStation < 0 || selStation >= n)
        {
            selStation = -1; for (int st = 0; st < n && selStation < 0; st++) if (CanPick(st)) selStation = st;
            if (selStation < 0 && n > 0) selStation = 0; pickerPage = 0; hpBoard.SetPage(Mathf.Max(0, selStation) / WmcStationBoard.RowsPerPage);
        }
        for (int st = 0; st < n; st++) BindStation(st);
        hpBoard.SetSelected(selStation); hpBoard.Rebuild(); RefreshPicker(n);
    }

    private bool CanPick(int st) => layout != null && st >= 0 && st < layout.Stations && !(st < setOptions.Length && setOptions[st].IsEmpty && layout.BlockedBy(KnownKeys(), st) >= 0);

    private void BindStation(int st)
    {
        int pylons = layout.PylonsAt(st); WingLoadoutCatalog.StoreOption o = setOptions[st];
        int blockedBy = layout.BlockedBy(KnownKeys(), st); bool fitted = !o.IsEmpty; StoreVerdict verdict = StoreVerdict.Ok; string storeText;
        if (fitted) { MountFacts f = WingLoadoutCatalog.FactsOf(o, hq); f.Blocked = st < clearedSets.Length && clearedSets[st]; verdict = StoreRules.Check(f, mission); storeText = StoreWords.Row(o.Known ? o.Label : null, verdict, RankFor(o)); }
        else storeText = blockedBy >= 0 ? StoreWords.BlockedBy(layout.Name(blockedBy)) : EmptyStationText;
        bool flies = fitted && StoreRules.Flies(verdict), can = fitted || blockedBy < 0;
        string tip = LoadoutWords.StationName(layout.Name(st), pylons) + " · " + (!can ? StoreWords.Why(StoreVerdict.Blocked, 0) : fitted && !flies ? StoreWords.Why(verdict, RankFor(o)) : client ? LoadoutWords.ClientWhy : "Pick the store for " + layout.Name(st) + ".");
        hpBoard.Bind(st, storeText, flies ? "ready" : fitted ? "caution" : "inert", fitted && !client, can, tip, client || layout.Partner(st) < 0 ? 0 : Linked(st) ? 1 : 2);
    }

    private void Commit()
    {
        if (current != null) { WingLoadoutTemplates.SetMounts(current, keys); return; }
        WingLoadoutCatalog.StandardKeys(airframe, standard); layout.Normalize(standard);
        bool same = standard.Count == keys.Count; for (int i = 0; i < keys.Count && same; i++) same = standard[i] == keys[i];
        if (!same) current = WingLoadoutTemplates.Start(airframe, keys);
    }

    private bool Linked(int st) { int p = layout != null ? layout.Partner(st) : -1; return p >= 0 && !splitPairs.Contains(Mathf.Min(st, p)) && layout.KeyOf(keys, st) == layout.KeyOf(keys, p); }

    private void ToggleLink(int st)
    {
        if (!Editable || st < 0 || st >= layout.Stations) return; int p = layout.Partner(st); if (p < 0) return; splitVersion++;
        if (Linked(st)) { splitPairs.Add(Mathf.Min(st, p)); WmcPanel.Instance?.Refresh(); return; }
        splitPairs.Remove(Mathf.Min(st, p)); string key = layout.KeyOf(keys, st);
        if (string.IsNullOrEmpty(key)) layout.Clear(keys, p);
        else if (layout.Pick(keys, p, key, KnownKeys()) < 0) WingToast.Show(StoreWords.Why(StoreVerdict.Blocked, 0));
        Commit(); WmcPanel.Instance?.Refresh();
    }

    private List<string> KnownKeys() { knownKeys.Clear(); for (int s = 0; s < keys.Count; s++) knownKeys.Add(s < setFacts.Length && setFacts[s].Known ? keys[s] : null); return knownKeys; }
    private void SelectStation(int st) { if (layout != null && st >= 0 && st < layout.Stations) { selStation = st; pickerPage = 0; hpBoard.SetPage(st / WmcStationBoard.RowsPerPage); WmcPanel.Instance?.Refresh(); } }
    private void TurnStations(int dir) { hpBoard.SetPage(hpBoard.Page + dir); pageKey = int.MinValue; WmcPanel.Instance?.Refresh(); }

    private void RefreshPicker(int stations)
    {
        entries.Clear();
        if (layout == null || airframe == null || selStation < 0 || selStation >= stations)
        { picker.SetHead(MfdStrings.Wing.Stores, ""); picker.SetBody(airframe == null ? LoadoutWords.NoAirframe : layout == null ? LoadoutWords.Unreadable : ""); picker.SetCount(0); picker.SetPaging(0, 0); return; }
        int st = selStation; WingLoadoutCatalog.StoreOption held = setOptions[st];
        picker.SetHead(LoadoutWords.PickerHead(st, layout.Name(st)), LoadoutWords.PickerHolds(!held.IsEmpty && held.Known ? held.Label : null));
        int blockedBy = layout.BlockedBy(KnownKeys(), st);
        if (client || (held.IsEmpty && blockedBy >= 0))
        { picker.SetBody(client ? LoadoutWords.ClientWhy : StoreWords.BlockedBy(layout.Name(blockedBy)) + " · " + StoreWords.Why(StoreVerdict.Blocked, 0)); picker.SetCount(0); picker.SetPaging(0, 0); return; }
        picker.SetBody(null); WingLoadoutCatalog.StoresFor(airframe, st, stores); string key = layout.KeyOf(keys, st);
        for (int pass = 0; pass < 2; pass++)
            foreach (WingLoadoutCatalog.StoreOption o in stores)
            {
                StoreVerdict v = StoreRules.Check(WingLoadoutCatalog.FactsOf(o, hq), mission);
                if (!StoreRules.Pickable(v) || (v == StoreVerdict.Ok ? 0 : 1) != pass) continue;
                entries.Add(new PickerEntry { Key = o.Key, Name = WmcText.Cut(o.Label, LoadoutWords.StoreChars), Verdict = StoreWords.Detail(v, o.Kind, o.Ammo, RankFor(o)), Level = v == StoreVerdict.Ok ? "ok" : "warn", Selected = o.Key == key, Tip = v == StoreVerdict.Ok ? "Fit " + o.Label + "." : StoreWords.Why(v, RankFor(o)) });
            }
        entries.Add(new PickerEntry { Key = null, Name = LoadoutWords.EmptyStore, Verdict = "CLEAR THE STATION", Level = "", Selected = held.IsEmpty, Tip = "Empty this station." });
        pickerPage = Mathf.Clamp(pickerPage, 0, (entries.Count - 1) / WmcStorePicker.PerPage);
        int first = pickerPage * WmcStorePicker.PerPage, shown = Mathf.Min(WmcStorePicker.PerPage, entries.Count - first);
        picker.SetCount(shown);
        for (int i = 0; i < shown; i++) { PickerEntry e = entries[first + i]; picker.Bind(i, e.Name, e.Verdict, e.Level, e.Selected, e.Tip); }
        picker.SetPaging(pickerPage, entries.Count);
    }

    private void TurnStores(int dir) { pickerPage = Mathf.Max(0, pickerPage + dir); pageKey = int.MinValue; WmcPanel.Instance?.Refresh(); }

    private void PickStore(int i)
    {
        if (!Editable || selStation < 0 || i < 0 || i >= entries.Count) return;
        if (entries[i].Key == null) { ClearStation(selStation); return; }
        bool linked = Linked(selStation); int emptied = layout.Pick(keys, selStation, entries[i].Key, KnownKeys());
        if (emptied < 0) { WingToast.Show(StoreWords.Why(StoreVerdict.Blocked, 0)); return; }
        if (linked) emptied += Math.Max(0, layout.Pick(keys, layout.Partner(selStation), entries[i].Key, KnownKeys()));
        Commit();
        if (emptied > 0) WingToast.Show(emptied == 1 ? MfdStrings.Wing.Value1StationEmptiedTheNewStoreBlocks : MfdStrings.Wing.StationsEmptiedTheNewStoreBlocksThem(AvNum.Fixed(emptied, 0)));
        WmcPanel.Instance?.Refresh();
    }

    private void ClearStation(int st) { if (Editable && st >= 0 && st < layout.Stations) { if (Linked(st)) layout.Clear(keys, layout.Partner(st)); layout.Clear(keys, st); Commit(); WmcPanel.Instance?.Refresh(); } }
}

internal sealed class WmcBuildCard : AvPart
{
    private const float Pad = 8f, ChipW = 96f, TopH = 22f, TapeH = 6f;
    private readonly AvRowChrome chrome;
    private readonly Image icon;
    private readonly AvGaugeGraphic tapeBar;
    private readonly AvChip chip;
    private readonly TMP_Text title, chain;
    private string tapeState = "inert", railState = "inert";
    private float tape;

    public WmcBuildCard(RectTransform parent)
    {
        Rect = AvLay.Child(parent, "BuildCard");
        chrome = new AvRowChrome(Rect, default(AvChamfer)); chrome.Frame.Radius = 0f; chrome.Frame.Stroke = 0f; chrome.Frame.Bracket = 0f;
        icon = WmcCtrl.MakeIcon(Rect);
        chip = new AvChip(Rect);
        TextMeshProUGUI tt = AvText.Make(Rect, "Title", AvTextRole.Label, ""); AvText.Fit(tt, false); tt.overflowMode = TextOverflowModes.Ellipsis; title = tt;
        chain = AvText.Make(Rect, "Chain", AvTextRole.ProseSmall, "", TextAlignmentOptions.TopLeft, true);
        tapeBar = SqdTone.MakeSegments(Rect, "Tape", 10, 1.5f); Restyle();
    }

    public void Set(string titleText, string chainText, string word, string stateClass, string railClass, Sprite sprite, float tapeFraction)
    {
        AvBind.Text(title, titleText); AvBind.Text(chain, chainText);
        chip.Set(word, WmcState.Of(stateClass)); icon.sprite = sprite; icon.enabled = sprite != null;
        tape = Mathf.Clamp01(tapeFraction); tapeState = stateClass; railState = railClass;
        Restyle();
    }

    private float TextX => icon.enabled ? Pad + 44f : Pad + 4f;
    private float ChainW(float width) => Mathf.Max(1f, width - TextX - Pad);
    public override float Measure(float width) => Pad + TopH + 2f + Mathf.Max(AvText.Height(chain, ChainW(width)), 15f) + 6f + TapeH + Pad;

    public override void Place(AvSlot s)
    {
        base.Place(s); chrome.Place(s.H, railWidth: 3f); AvBind.Place(icon.rectTransform, Pad + 2f, Pad, 36f, 26f);
        chip.Place(new AvSlot(s.W - Pad - ChipW, Pad, ChipW, AvGridTokens.ChipStrip));
        AvBind.Place(title.rectTransform, TextX, Pad, Mathf.Max(0f, s.W - TextX - ChipW - 2f * Pad), TopH);
        float ch = Mathf.Max(AvText.Height(chain, ChainW(s.W)), 15f);
        AvBind.Place(chain.rectTransform, TextX, Pad + TopH + 2f, ChainW(s.W), ch);
        AvBind.Place(tapeBar.rectTransform, TextX, Pad + TopH + 2f + ch + 6f, ChainW(s.W), TapeH);
    }

    public override void Restyle()
    {
        Color railColor = WmcState.Color(railState);

        chrome.Frame.Paint(AvStyleHost.FuiColor("surface", AvTheme.Surface), Color.clear);

        AvBind.Color(chrome.Rail, railColor); AvBind.Color(title, AvInk.Ink);
        AvBind.Color(chain, AvInk.Dim);
        SqdTone.SetBar(tapeBar, tape, WmcState.Color(tapeState), AvStyleHost.FuiFill("metric-track", AvTheme.Hairline));
        AvBind.Color(icon, AvTheme.Friendly); chip.Restyle();
    }
}

/// <summary>
/// Grid of aircraft tiles on the SUPPLY tab, each showing silhouette, code, role tag, price and the stock left or the
/// reason it cannot be bought; clicking one picks it.
/// </summary>
internal sealed class WmcAirGrid : AvPart
{
    public const int Capacity = 30;
    private const float TileH = 64f, Gap = 5f;
    private sealed class Tile
    {
        public RectTransform Root; public AvRowChrome Chrome; public AvFrame RoleFrame; public Image Icon;
        public TMP_Text Code, Name, Foot, Status, Role;
        public string CodeFull, NameFull, FootFull, StatusFull, RoleFull = "", Level = "";
        public Color RoleColor;
        public int Key = int.MinValue; public bool Selected, Enabled = true, Hover, Shown; public AvState State = AvState.Inert;
    }
    private readonly Tile[] tiles = new Tile[Capacity];
    private readonly TMP_Text emptyText;
    private bool empty;
    private float tileW = 140f;

    public WmcAirGrid(RectTransform parent, Action<int> pick)
    {
        Rect = AvLay.Child(parent, "AirGrid");
        for (int i = 0; i < Capacity; i++) tiles[i] = Build(i, pick);
        emptyText = AvText.Make(Rect, "EmptyText", AvTextRole.ProseSmall, "", TextAlignmentOptions.TopLeft, true);
        AvLay.Show(emptyText, false); Restyle();
    }

    private static TextMeshProUGUI Label(RectTransform root, string name, AvTextRole role, TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft)
    {
        TextMeshProUGUI t = AvText.Make(root, name, role, "", align); AvText.Fit(t, false); t.overflowMode = TextOverflowModes.Ellipsis; return t;
    }

    private Tile Build(int slot, Action<int> pick)
    {
        RectTransform root = AvLay.Child(Rect, "Tile" + slot);
        var t = new Tile { Root = root, Chrome = new AvRowChrome(root, default(AvChamfer)), Icon = WmcCtrl.MakeIcon(root) };
        t.Chrome.Frame.Radius = 0f; t.Chrome.Frame.Bracket = 0f;
        t.RoleFrame = AvFrame.Add(root, "RoleFrame", default(AvChamfer)); t.RoleFrame.Radius = 0f; t.RoleFrame.Stroke = 1f; t.RoleFrame.raycastTarget = false;
        t.Code = Label(root, "Code", AvTextRole.Head); t.Name = Label(root, "Name", AvTextRole.ProseSmall);
        t.Role = Label(root, "Role", AvTextRole.Label, TextAlignmentOptions.Center);
        t.Foot = Label(root, "Foot", AvTextRole.DataSmall); t.Status = Label(root, "Status", AvTextRole.DataSmall, TextAlignmentOptions.MidlineRight);
        AvHit hit = AvHit.On(t.Chrome.Frame); hit.Hover = h => { t.Hover = h; Paint(t); }; hit.Click = e => pick(slot);
        AvLay.Show(root, false); return t;
    }

    public bool NeedsBind(int slot, int key) { Tile t = tiles[slot]; if (t.Key == key && t.Shown) return false; t.Key = key; return true; }

    public void Bind(int slot, Sprite icon, string code, string name, string foot, string status, string level, string railClass, bool selected, bool enabled, string tip, string roleTag = "", Color roleColor = default)
    {
        Tile t = tiles[slot];
        if (!t.Shown) { t.Shown = true; AvLay.Show(t.Root, true); Changed(); }
        t.Icon.sprite = icon; t.Icon.enabled = icon != null; t.CodeFull = code ?? ""; t.NameFull = name ?? ""; t.FootFull = foot ?? ""; t.StatusFull = status ?? ""; t.Level = level ?? "";
        AvTip.Set(t.Root, tip);
        t.RoleFull = roleTag ?? ""; t.RoleColor = roleColor.a > 0f ? roleColor : AvInk.Dim;
        t.State = WmcState.Of(railClass); t.Selected = selected; t.Enabled = enabled;
        if (t.Chrome.Frame.TryGetComponent<AvHit>(out var hit)) hit.Interactable = enabled;
        Fit(t); Paint(t);
    }

    public void Hide(int slot) { Tile t = tiles[slot]; t.Key = int.MinValue; if (!t.Shown) return; t.Shown = false; AvLay.Show(t.Root, false); Changed(); }
    public void ShowEmpty(string text) { bool on = text != null; if (on) AvText.Set(emptyText, text); if (on == empty) return; empty = on; AvLay.Show(emptyText, on); Changed(); }
    private int ShownCount() { int n = 0; foreach (Tile t in tiles) if (t.Shown) n++; return n; }
    private static int Columns(float width) => Mathf.Clamp(Mathf.FloorToInt((width + Gap) / (180f + Gap)), 1, 3);

    public override float Measure(float w)
    { if (empty) return Mathf.Max(26f, AvText.Height(emptyText, w - 16f) + 10f); int columns = Columns(w), rows = (ShownCount() + columns - 1) / columns; return rows == 0 ? 0f : rows * (TileH + Gap) - Gap; }

    public override void Place(AvSlot s)
    {
        base.Place(s); int columns = Columns(s.W); tileW = AvFlowMath.ColumnWidth(s.W, columns, Gap);
        AvLay.Place(emptyText.rectTransform, 8f, 5f, Mathf.Max(0f, s.W - 16f), AvText.Height(emptyText, s.W - 16f));
        int at = 0;
        foreach (Tile t in tiles) { if (!t.Shown) continue; AvLay.Place(t.Root, at % columns * (tileW + Gap), at / columns * (TileH + Gap), tileW, TileH); at++; Fit(t); }
    }

    private void Fit(Tile t)
    {
        float w = tileW, textX = 44f, textW = Mathf.Max(0f, w - textX - 6f);
        t.Chrome.Place(TileH, railWidth: 3f); AvLay.Place(t.Icon.rectTransform, 8f, 6f, 30f, 30f);
        bool hasRole = t.RoleFull.Length > 0;
        AvBind.Active(t.RoleFrame, hasRole); AvBind.Active(t.Role, hasRole);
        float rw = 0f;
        if (hasRole)
        {
            AvText.Set(t.Role, t.RoleFull);
            rw = Mathf.Clamp(AvText.Width(t.Role) + 10f, 30f, 44f);
            float rx = w - 6f - rw;
            AvLay.Place(t.RoleFrame.rectTransform, rx, 4f, rw, 16f);
            AvLay.Place(t.Role.rectTransform, rx, 4f, rw, 16f);
        }
        float codeW = Mathf.Max(20f, textW - (rw > 0f ? rw + 4f : 0f));
        AvText.Set(t.Code, t.CodeFull); AvLay.Place(t.Code.rectTransform, textX, 4f, codeW, 18f);
        AvText.Set(t.Name, t.NameFull); AvLay.Place(t.Name.rectTransform, textX, 23f, textW, 16f);
        float inner = Mathf.Max(0f, w - 15f);
        AvText.Set(t.Status, t.StatusFull); float sw = Mathf.Min(inner * 0.55f, AvText.Width(t.Status) + 2f); AvLay.Place(t.Status.rectTransform, w - 6f - sw, TileH - 19f, sw, 15f);
        float fw = Mathf.Max(0f, inner - sw - 4f);
        AvText.Set(t.Foot, t.FootFull); AvLay.Place(t.Foot.rectTransform, 9f, TileH - 19f, fw, 15f);
    }

    private void Paint(Tile t)
    {
        Color s2 = AvStyleHost.FuiColor("surface", AvTheme.Surface), s3 = AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised);
        Color picked = AvInk.Select;
        t.Chrome.Frame.Stroke = t.Selected || (t.Hover && t.Enabled) ? 1f : 0f;
        t.Chrome.PaintCustom(
            t.Selected ? s3 : t.Hover && t.Enabled ? Color.Lerp(s2, s3, 0.7f) : s2,
            t.Selected ? picked : t.Hover && t.Enabled ? AvInk.Frame : Color.clear,
            t.Selected ? picked : t.State == AvState.Caution || t.State == AvState.Danger ? AvInk.State(t.State) : Color.clear);
        if (t.RoleFull.Length > 0)
        {
            Color rc = t.Enabled ? t.RoleColor : AvInk.Muted;
            t.RoleFrame.Paint(rc.WithAlpha(0.13f), Color.clear);
            AvBind.Color(t.Role, rc);
        }
        AvBind.Color(t.Code, !t.Enabled ? AvInk.Muted : AvInk.Ink); AvBind.Color(t.Name, AvInk.Dim); AvBind.Color(t.Foot, AvInk.Ink);
        AvBind.Color(t.Status, t.Level.Length == 0 ? AvInk.Dim :
            t.Selected || t.Hover ? AvInk.State(t.Level == "bad" ? AvState.Danger : AvState.Caution) : AvInk.Dim);
        AvBind.Color(t.Icon, t.Selected ? picked : t.Enabled ? AvInk.Ink : AvInk.Dim);
    }

    public override void Restyle() { foreach (Tile t in tiles) if (t != null) Paint(t); if (emptyText != null) emptyText.color = AvInk.Dim; }
}

internal sealed class WmcPilotCard : AvPart
{
    private const float Height = 40f, ArrowW = 34f;
    private readonly AvRowChrome chrome;
    private readonly TMP_Text nameText, infoText;
    private string nameFull = "", infoFull = "";
    private float width;
    private AvState state = AvState.Inert;
    public AvPortrait Portrait { get; }
    public AvControl Prev { get; }
    public AvControl Next { get; }

    public WmcPilotCard(RectTransform parent, Action<int> step)
    {
        Rect = AvLay.Child(parent, "PilotCard"); chrome = new AvRowChrome(Rect);
        chrome.Frame.Radius = 0f; chrome.Frame.Stroke = 0f; chrome.Frame.Bracket = 0f;
        Portrait = new AvPortrait(Rect, "Pilot", "", 34f, 0f);
        TextMeshProUGUI nt = AvText.Make(Rect, "Name", AvTextRole.Label, ""); AvText.Fit(nt, false); nt.overflowMode = TextOverflowModes.Ellipsis; nameText = nt;
        TextMeshProUGUI it = AvText.Make(Rect, "Info", AvTextRole.ProseSmall, ""); AvText.Fit(it, false); it.overflowMode = TextOverflowModes.Ellipsis; infoText = it;
        Prev = AvControl.Make(Rect, new AvControl.Spec("", () => step(-1), AvButtonStyle.Quiet, AvIcon.ChevronLeft));
        Next = AvControl.Make(Rect, new AvControl.Spec("", () => step(1), AvButtonStyle.Quiet, AvIcon.ChevronRight));
        Restyle();
    }

    public void Set(string name, string rank, string status, AvState s)
    {
        nameFull = name ?? ""; infoFull = string.IsNullOrEmpty(rank) ? status ?? "" : string.IsNullOrEmpty(status) ? rank : rank + " · " + status;
        Fit(); if (s == state) return; state = s; Restyle();
    }

    public override float Measure(float w) => Height;

    public override void Place(AvSlot s)
    {
        base.Place(s); width = s.W; chrome.Place(s.H, railWidth: 3f);
        Portrait.Place(new AvSlot(8f, 3f, 30f, 34f));
        AvBind.Place(Next.Rect, s.W - 6f - ArrowW, 6f, ArrowW, 28f); AvBind.Place(Prev.Rect, s.W - 8f - 2f * ArrowW, 6f, ArrowW, 28f); Fit();
    }

    private void Fit()
    {
        float w = Mathf.Max(0f, (width > 0f ? width : 400f) - 46f - 2f * ArrowW - 18f);
        AvBind.Text(nameText, nameFull); AvBind.Text(infoText, infoFull);
        AvBind.Place(nameText.rectTransform, 46f, 3f, w, 18f); AvBind.Place(infoText.rectTransform, 46f, 21f, w, 16f);
    }

    public override void Restyle()
    {
        Color railColor = state == AvState.Inert ? Color.clear : WmcState.Color(AvStates.Class(state));

        chrome.PaintCustom(AvStyleHost.FuiColor("surface", AvTheme.Surface), Color.clear, railColor);
        AvBind.Color(nameText, AvInk.Ink); AvBind.Color(infoText, AvInk.Dim);
        Portrait?.Restyle();
        if (Prev != null) Prev.Restyle();
        if (Next != null) Next.Restyle();
    }
}

/// <summary>
/// The order summary at the top of the SUPPLY tab: chosen aircraft and price, pilot, loadout, fuel and base, funds left,
/// what blocks the purchase, and the requisition button.
/// </summary>
internal sealed class WmcDispatchCard : AvPart
{
    private const float Pad = 8f, ChipW = 96f, TopH = 20f, ButtonH = 26f;
    private readonly AvRowChrome chrome;
    private readonly Image icon;
    private readonly AvChip chip;
    private readonly TMP_Text title, line, meta, blocker;
    private AvState state = AvState.Info;
    private string blockerLevel = "", titleFull = "";
    private float width;
    public AvControl Button { get; }

    public WmcDispatchCard(RectTransform parent, string requisitionLabel, Action requisition)
    {
        Rect = AvLay.Child(parent, "DispatchCard"); chrome = new AvRowChrome(Rect, default(AvChamfer));
        chrome.Frame.Radius = 0f; chrome.Frame.Stroke = 0f; chrome.Frame.Bracket = 0f;
        chip = new AvChip(Rect);
        TextMeshProUGUI tt = AvText.Make(Rect, "Title", AvTextRole.Label, ""); AvText.Fit(tt, false); tt.overflowMode = TextOverflowModes.Ellipsis; title = tt;
        icon = WmcCtrl.MakeIcon(Rect);
        line = AvText.Make(Rect, "Line", AvTextRole.ProseSmall, "", TextAlignmentOptions.TopLeft, true);
        meta = AvText.Make(Rect, "Meta", AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineLeft, true);
        blocker = AvText.Make(Rect, "Blocker", AvTextRole.ProseSmall, "", TextAlignmentOptions.TopLeft, true);
        Button = AvControl.Make(Rect, new AvControl.Spec(requisitionLabel, requisition, AvButtonStyle.Primary, AvIcon.Check)); Restyle();
    }

    public void SetMeta(string text) { AvBind.Text(meta, text); Changed(); }

    public void Set(string word, AvState s, string titleText, Sprite sprite, string lineText, string blockerText, string level)
    {
        chip.Set(word, s); titleFull = titleText ?? ""; icon.sprite = sprite; icon.enabled = sprite != null;
        AvBind.Text(line, lineText); AvBind.Text(blocker, blockerText); blockerLevel = level ?? ""; state = s;
        Restyle(); Fit(); Changed();
    }

    private float LineW(float w) => Mathf.Max(1f, w - 2f * Pad - 4f);
    private float LineH(float w) => line.text.Length > 0 ? AvText.Height(line, LineW(w)) + 4f : 0f;
    private float ButtonW(float w) => Mathf.Min(w * 0.5f, Mathf.Max(150f, Mathf.Max(44f, (Button.Label ?? "").Length * 7.2f + 14f) + 8f));
    private float MetaW(float w) => Mathf.Max(1f, LineW(w) - ButtonW(w) - 8f);
    private float RowC(float w) => Mathf.Max(ButtonH, AvText.Height(meta, MetaW(w)));

    public override float Measure(float w) =>
        Pad + TopH + 4f + LineH(w) + RowC(w) + (blocker.text.Length > 0 ? 2f + AvText.Height(blocker, LineW(w)) : 0f) + Pad;

    public override void Place(AvSlot s)
    {
        base.Place(s); width = s.W; chrome.Place(s.H, railWidth: 3f);
        chip.Place(new AvSlot(Pad, Pad + 1f, ChipW, AvGridTokens.ChipStrip)); AvBind.Place(icon.rectTransform, s.W - Pad - 20f, Pad, 20f, 20f); Fit();
        float y = Pad + TopH + 4f; AvBind.Place(line.rectTransform, Pad + 4f, y, LineW(s.W), AvText.Height(line, LineW(s.W))); y += LineH(s.W);
        float rc = RowC(s.W), bw = ButtonW(s.W); AvBind.Place(meta.rectTransform, Pad + 4f, y, MetaW(s.W), rc);
        AvBind.Place(Button.Rect, s.W - Pad - bw, y + (rc - ButtonH) * 0.5f, bw, ButtonH); y += rc;
        AvBind.Place(blocker.rectTransform, Pad + 4f, y + 2f, LineW(s.W), AvText.Height(blocker, LineW(s.W)));
    }

    private void Fit() { float w = width > 0f ? width : 400f; AvBind.Text(title, titleFull); AvBind.Place(title.rectTransform, Pad + ChipW + 8f, Pad, Mathf.Max(0f, w - Pad - ChipW - 8f - Pad - (icon.enabled ? 26f : 0f)), TopH); }

    public override void Restyle()
    {
        Color railColor = state == AvState.Inert ? Color.clear : WmcState.Color(AvStates.Class(state));

        chrome.Frame.Paint(AvStyleHost.FuiColor("surface", AvTheme.Surface), Color.clear);

        AvBind.Color(chrome.Rail, railColor); AvBind.Color(title, AvInk.Ink); AvBind.Color(line, AvInk.Dim); AvBind.Color(meta, AvInk.Dim);
        AvBind.Color(blocker, blockerLevel == "info" || blockerLevel == "warn" ? AvInk.State(AvState.Caution) :
            blockerLevel.Length > 0 ? WmcUi.LevelColor(blockerLevel) : line.color);
        chip.Restyle(); if (Button != null) Button.Restyle();
    }
}
