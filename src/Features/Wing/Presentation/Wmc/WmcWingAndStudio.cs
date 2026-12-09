using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Wing.Configuration;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Networking;
using BoscaliSummer.Features.Wing.Runtime;

namespace BoscaliSummer.Features.Wing.Presentation.Wmc;

internal static class WmcPilots
{
    public static PilotStatus StatusOf(WingPilot p, WingService wing, out int number)
    {
        WingMember m = MemberOf(p, wing); number = m != null ? m.Number : 0;
        if (p == null) return PilotStatus.Free;
        bool down = p.RecoveryStatus == PilotRecoveryStatus.Downed || p.RecoveryStatus == PilotRecoveryStatus.Missing;
        bool local = down && WingSearchAndRescue.LocalRecoveryRemaining(p) >= 0f;
        int rescuer = p.RecoveryStatus == PilotRecoveryStatus.Downed && wing != null ? wing.RescuerNumber(p) : 0;
        PilotStatus s = PilotStatuses.Of(p.Lost, p.RecoveryStatus, WingPilotRoster.IsFlying(p), WingPilotRoster.IsReserved(p), local, rescuer > 0);
        if (s == PilotStatus.Rescue) number = rescuer;
        return s;
    }

    public static WingMember MemberOf(WingPilot p, WingService wing)
    {
        if (wing == null || p == null) return null;
        foreach (WingMember m in wing.Members) if (!m.Released && m.Aircraft != null && ReferenceEquals(WingPilotRoster.Of(m.Aircraft), p)) return m;
        return null;
    }
}

internal sealed class WmcWing
{
    public const int SubRoster = 0, SubStudio = 1;
    private static readonly string[] SubLabels = { "ROSTER", "STUDIO" };
    private static readonly AvIcon[] SubIcons = { AvIcon.UsersGroup, AvIcon.Pencil };
    private const int PerPage = 6, RowNameChars = 19;

    private readonly WmcStudio studioPage = new WmcStudio();
    private AvFlow flow, rosterFlow;
    private AvTicker ticker;
    private int pageIndex, sub = -1, scanVersion = int.MinValue, flying, sar, mia, kia, captured, listPage, rowsKey = int.MinValue, alertVersion = int.MinValue, fileKey = int.MinValue, perksKey = int.MinValue, barKey = int.MinValue, iconFor = int.MinValue;
    private WmcSubPages subPages;
    private AvControl[] subTabs;
    private bool relayout, client, scanClient;
    private WmcContext last;
    private WingService wing, scanWing;
    private readonly List<WingPilot> roster = new List<WingPilot>();
    private PilotStatus[] status = Array.Empty<PilotStatus>();
    private int[] number = Array.Empty<int>();
    private float[] localLeft = Array.Empty<float>();
    private WingPilot upcoming, inspected;
    private string hint, alert, airWhy, localWhy;
    private WingSquadronHead head;
    private WingPilotList list;
    private WingRosterFoot foot;
    private AvCard fileCard;
    private WingFileTop fileTop;
    private AvControl releaseButton, assignAir, assignLocal;
    private readonly ConfirmGate releaseGate = new ConfirmGate(), localGate = new ConfirmGate();
    private readonly FileFace face = new FileFace();
    private readonly RibbonId[] rack = new RibbonId[Ribbons.Max];
    private AvSection perksSection;
    private readonly WingPerkCard[] perks = new WingPerkCard[PerkCards.Slots];
    private WingAssignLine assign;
    private readonly InboundRow[] inboundRows = new InboundRow[8];

    public string Hint => sub == SubStudio ? studioPage.Hint : hint;
    public string Alert => alert;

    public void Build(AvFlow pageFlow, AvTicker pageTicker, int index)
    {
        flow = pageFlow; ticker = pageTicker; pageIndex = index;
        subTabs = WmcSubPages.Tabs(flow, SubLabels, SubIcons, ShowSub);
        subTabs[SubRoster].Help = "This mission's pilots and the selected pilot's personnel file: rank, record, ribbons, perks, SAR.";
        subTabs[SubStudio].Help = "The saved pilots and the pilot studio: identity, look, radio and bio.";
        subPages = flow.Add(new WmcSubPages(flow, SubLabels.Length));
        BuildRoster(subPages.Flow(SubRoster)); BuildStudio(subPages.Flow(SubStudio)); ShowSub(SubRoster);
    }

    private void BuildStudio(AvFlow f) { studioPage.Build(f, ticker, pageIndex); studioPage.UsePopup(new AvPopup(flow.Content, flow.Width), flow.Content); }

    public void ShowSub(int k)
    {
        if (subPages == null || k < 0 || k >= SubLabels.Length) return;
        if (sub == SubStudio && k != SubStudio) studioPage.Hide();
        sub = k; subPages.Show(k);
        for (int i = 0; i < subTabs.Length; i++) subTabs[i].Latched = i == k;
        AvPopup.CloseAny();
        if (last != null) Refresh(last);
    }

    private void Snapshot(WmcContext c)
    {
        last = c; client = c.Client; wing = client ? null : c.Wing; int v = WingPilotRoster.Version;
        if (v != scanVersion || client != scanClient || !ReferenceEquals(wing, scanWing)) Rescan(v);
        for (int i = 0; i < roster.Count; i++) localLeft[i] = status[i] == PilotStatus.LocalSar ? WingSearchAndRescue.LocalRecoveryRemaining(roster[i]) : -1f;
    }

    private void Rescan(int v)
    {
        scanVersion = v; scanClient = client; scanWing = wing; roster.Clear();
        if (!client) WingPilotRoster.Roster(roster);
        if (status.Length < roster.Count) { status = new PilotStatus[roster.Count + 8]; number = new int[roster.Count + 8]; }
        if (localLeft.Length < roster.Count) localLeft = new float[roster.Count + 8];
        flying = sar = mia = kia = captured = 0;
        for (int i = 0; i < roster.Count; i++)
        {
            status[i] = StatusOf(roster[i], out number[i]);
            switch (status[i])
            {
                case PilotStatus.Free: case PilotStatus.Inbound: break;
                case PilotStatus.Flying: flying++; break;
                case PilotStatus.Kia: kia++; break;
                case PilotStatus.Captured: captured++; break;
                case PilotStatus.Missing: mia++; break;
                default: sar++; break;
            }
        }
        upcoming = client ? null : WingPilotRoster.Upcoming;
        if (inspected == null || !roster.Contains(inspected))
        { inspected = upcoming ?? (roster.Count > 0 ? roster[0] : null); int at = inspected != null ? roster.IndexOf(inspected) : -1; listPage = at >= 0 ? Pages.Of(at, PerPage) : listPage; }
        listPage = Pages.Clamp(listPage, roster.Count, PerPage);
    }

    private PilotStatus StatusOf(WingPilot p, out int n) => WmcPilots.StatusOf(p, wing, out n);
    private int IndexOf(WingPilot p) => p != null ? roster.IndexOf(p) : -1;

    public bool ShowSubNamed(string name)
    {
        for (int i = 0; i < SubLabels.Length; i++) if (string.Equals(SubLabels[i], name, StringComparison.OrdinalIgnoreCase)) { ShowSub(i); return true; }
        return false;
    }

    public void Refresh(WmcContext c)
    {
        Snapshot(c);
        if (sub == SubStudio) { RefreshAlert(); studioPage.Refresh(c); return; }
        RefreshRoster();
        bool filed = !client && inspected != null; fileCard.SetShown(filed);
        if (filed) { RefreshFile(); RefreshPerks(); RefreshAssignment(); }
        else fileKey = perksKey = barKey = int.MinValue;
        RefreshAlert();
        if (relayout) { relayout = false; rosterFlow.RequestRelayout(); }
    }

    private void RefreshAlert()
    {
        if (alertVersion == scanVersion) return; alertVersion = scanVersion;
        hint = SquadronWords.Hint(client, roster.Count); alert = null;
        for (int i = 0; i < roster.Count && alert == null; i++) alert = SquadronWords.Alert(status[i], WmcText.Cut(roster[i].Callsign, PilotPick.CallsignChars));
    }

    private void BuildRoster(AvFlow f)
    {
        rosterFlow = f; head = f.Add(new WingSquadronHead(f.Content));
        list = f.Add(new WingPilotList(f.Content, PerPage, PressRow));
        foot = f.Add(new WingRosterFoot(f.Content, TurnPage, Recruit, OpenStudio));
        BuildFile(f);
    }

    private void RefreshRoster()
    {
        int key;
        unchecked
        {
            key = scanVersion * 31 + listPage * 7 + (client ? 3 : 0) + IndexOf(inspected) * 131 + IndexOf(upcoming) * 1009;
            for (int i = 0; i < roster.Count; i++) if (localLeft[i] >= 0f) key = key * 17 + (int)localLeft[i];
        }
        if (key == rowsKey) return; rowsKey = key;
        head.SetCounts(client ? WmcText.Unknown : SquadronWords.CountLine(roster.Count, flying, upcoming != null ? 1 : 0, sar, mia, captured, kia));
        bool none = client || roster.Count == 0; int first = Pages.First(listPage, PerPage);
        int shown = none ? 0 : Mathf.Clamp(roster.Count - first, 0, list.Count);
        list.Show(shown, none, client ? SquadronWords.ClientWhy : SquadronWords.Empty);
        for (int i = 0; i < shown; i++)
        {
            int at = first + i; WingPilotRow v = list[i]; WingPilot p = roster[at]; bool next = ReferenceEquals(p, upcoming);
            v.Pilot = p; v.SetIdentity(p.Rank, WmcText.Cut(p.Callsign, PilotPick.CallsignChars), WmcText.Cut(p.Name, RowNameChars), p.Kills, p.Sorties);
            v.SetState(SquadronWords.Tag(status[at], next, number[at], localLeft[at]), SquadronWords.Rail(status[at], next));
            v.SetSelected(ReferenceEquals(p, inspected));
        }
        foot.Set(listPage, Pages.Count(roster.Count, PerPage)); foot.SetEnabled(!client, SquadronWords.ClientWhy);
        foot.Recruit.Interactable = !client; foot.Recruit.Help = client ? SquadronWords.ClientWhy : SquadronWords.RecruitTip;
        relayout = true;
    }

    private void PressRow(int index) { WingPilot p = index >= 0 && index < list.Count ? list[index].Pilot : null; if (p != null) Inspect(p); }

    public void Inspect(WingPilot p)
    {
        if (p == null) return; if (last != null) Snapshot(last); inspected = p;
        int at = roster.IndexOf(p); if (at >= 0) listPage = Pages.Of(at, PerPage); WmcPanel.Instance?.Refresh();
    }

    private void TurnPage(int dir) { if (!client && roster.Count > 0) { listPage = Pages.Turn(listPage, dir, roster.Count, PerPage); WmcPanel.Instance?.Refresh(); } }
    private void OpenStudio() { if (!client && inspected != null) studioPage.Focus(inspected); ShowSub(SubStudio); }

    private void Recruit()
    { if (!client && WingPilotRoster.RecruitManual() is WingPilot p) { WingToast.Show(SquadronWords.Recruited(p.Callsign, p.Name)); Inspect(p); } }

    private void BuildFile(AvFlow f)
    {
        fileCard = f.Add(new AvCard(f.Content, f.Ticker, f.Inner)); AvFlow c = fileCard.Flow;
        fileTop = c.Add(new WingFileTop(c.Content)); BuildAssignment(c); BuildPerks(c);
        AvControl[] actions = c.Buttons(new AvControl.Spec("AIR SAR", AirSar, AvButtonStyle.Default, AvIcon.Plane),
            new AvControl.Spec("LOCAL SAR", LocalSar, AvButtonStyle.Default, AvIcon.Flag),
            new AvControl.Spec("RELEASE", Release, AvButtonStyle.Danger, AvIcon.Unlink)).Controls;
        assignAir = actions[0]; assignLocal = actions[1]; releaseButton = actions[2]; releaseButton.Help = SquadronWords.ReleaseTip;
    }

    private void RefreshFile()
    {
        WingPilot p = inspected; int at = IndexOf(p); PilotStatus s = at >= 0 ? status[at] : PilotStatus.Free;
        bool asking = releaseGate.IsArmed(p.Callsign, Time.unscaledTime); int key;
        unchecked { key = scanVersion * 31 + at * 7 + (asking ? 5 : 0) + (at >= 0 && localLeft[at] >= 0f ? (int)localLeft[at] * 13 + 1 : 0); }
        if (key == fileKey) return; fileKey = key; relayout = true; fileTop.SetPilot(p);
        bool next = ReferenceEquals(p, upcoming);
        face.Tab = SquadronWords.FileTitle + " · " + PersonnelFile.Number(p.Callsign, p.Name);
        face.Callsign = "\"" + WmcText.Cut(p.Callsign, PilotPick.CallsignChars) + "\"";
        face.Name = WmcText.Cut(p.Name, 24).ToUpperInvariant(); face.RankLine = PilotXp.RankLine(p.Xp);
        face.Stats = SquadronWords.Record(p.Kills, p.Sorties); face.Radio = SquadronWords.Persona(p.Persona.ToString());
        face.Stamp = SquadronWords.Tag(s, next, number[at], localLeft[at]); face.Rail = SquadronWords.Rail(s, next);
        face.Rank = p.Rank; face.Xp = PilotXp.Fill(p.Xp); face.Dim = s == PilotStatus.Kia;
        face.RibbonCount = Ribbons.For(p.Kills, p.Sorties, (int)p.Rank, rack);
        for (int i = 0; i < face.RibbonCount; i++) face.Rack[i] = rack[i];
        face.RibbonHelp = RibbonHelp(face.RibbonCount); fileTop.Show(face);
        SetRelease(s == PilotStatus.Flying, asking, SquadronWords.ReleaseWhy(s, false));
    }

    private string RibbonHelp(int n)
    {
        if (n == 0) return "No ribbons yet: 5 kills, 5 sorties or the first rank-up earn one.";
        var sb = new System.Text.StringBuilder("Ribbons:");
        for (int i = 0; i < n; i++) sb.Append(i == 0 ? " " : " · ").Append(Ribbons.Word(rack[i]));
        return sb.ToString();
    }

    private void SetRelease(bool on, bool asking, string why)
    { releaseButton.Label = SquadronWords.ReleaseLabel(asking); releaseButton.Latched = asking; releaseButton.Interactable = on; releaseButton.Help = on ? SquadronWords.ReleaseTip : why; }

    private void Release()
    {
        WingPilot p = inspected; if (last == null || p == null || client) return;
        WmcUi.Order(last, () =>
        {
            WingMember m = WmcPilots.MemberOf(p, wing); if (m == null) return;
            if (!releaseGate.Press(p.Callsign, Time.unscaledTime)) { WingToast.Show(SquadronWords.ReleaseAsk(WmcText.Cut(p.Callsign, PilotPick.CallsignChars), m.Number)); fileKey = int.MinValue; WmcPanel.Instance?.Refresh(); return; }
            WingOrders.Run(new WingOrder { Kind = OrderKind.Release, Scope = WingScope.OfMembers(m.Aircraft.persistentID.Id) }); fileKey = int.MinValue; WmcPanel.Instance?.Refresh();
        });
    }

    private void BuildPerks(AvFlow f)
    {
        perksSection = f.Section(AvIcon.Star, "Pilot perks"); AvCellGrid grid = f.Grid(2);
        for (int i = 0; i < perks.Length; i++) { perks[i] = new WingPerkCard(f.Content, i); grid.Add(perks[i]); }
    }

    private void RefreshPerks()
    {
        WingPilot p = inspected; bool off = !WingSettings.Instance.PilotProgression.Value || WingSettings.Instance.RankEffect.Value <= 0f;
        int key; unchecked { key = scanVersion * 31 + IndexOf(p) * 7 + (off ? 3 : 0); }
        if (key == perksKey) return; perksKey = key;
        perksSection.SetCaption(PerkCards.Head(p.Perks.Count, p.Rank, p.Lost, off));
        for (int i = 0; i < perks.Length; i++) perks[i].Set(PerkCards.For(i, p.Perks), off);
        relayout = true;
    }

    private void BuildAssignment(AvFlow f) => assign = f.Add(new WingAssignLine(f.Content));

    private void RefreshAssignment()
    {
        WingPilot p = inspected; int at = IndexOf(p); PilotStatus s = at >= 0 ? status[at] : PilotStatus.Free;
        WingMember m = s == PilotStatus.Flying ? WmcPilots.MemberOf(p, wing) : null;
        int row = m != null ? WingRows.IndexOf(last.Rows, last.Count, m.Aircraft.persistentID.Id) : -1;
        InboundRow launch = default; bool isInbound = (s == PilotStatus.Flying || s == PilotStatus.Inbound) && FindLaunch(p, out launch);
        float left = at >= 0 ? localLeft[at] : -1f;
        float cost = s == PilotStatus.Downed || s == PilotStatus.Missing ? WingSearchAndRescue.LocalCost(p) : -1f;
        float funds = cost > 0f && GameManager.GetLocalPlayer(out Player player) && player != null ? player.Allocation : 0f;
        bool asking = localGate.IsArmed(p.Callsign, Time.unscaledTime);
        string air = null; PilotDismounted survivor = s == PilotStatus.Downed ? WingSearchAndRescue.SurvivorOf(p) : null;
        bool airCan = survivor != null && wing != null && wing.CanRescue(survivor, out air);
        if (s == PilotStatus.Downed && survivor == null) air = SquadronWords.LocalGone;
        int key;
        unchecked
        {
            key = scanVersion * 31 + at * 7 + (asking ? 5 : 0) + (int)(funds * 10f) * 13 + (int)(cost * 10f) * 17 + (left >= 0f ? (int)left + 1 : 0) * 19
                + (airCan ? 23 : 0) + (air != null ? air.GetHashCode() : 0)
                + (row >= 0 ? last.Rows[row].Duty * 29 + last.Rows[row].Behaviour * 37 + last.Rows[row].Flags * 41 + last.Rows[row].Element * 43 : 0)
                + (isInbound ? (int)launch.Phase * 47 + 1 : 0);
        }
        if (key == barKey) return; barKey = key; relayout = true;
        bool next = ReferenceEquals(p, upcoming); assign.SetRail(SquadronWords.Rail(s, next));
        AircraftDefinition current = m != null ? m.Aircraft.definition : isInbound ? launch.Type : null;
        assign.SetText(WmcText.Cut(SquadronWords.Airframe(current != null ? current.unitName : null, p.LastAircraft), 44), Slot(p, s, next, m, row, isInbound, launch, left, cost, airCan));
        SetIcon(current != null ? current : LastFlown(p));
        int rescuer = s == PilotStatus.Rescue ? number[at] : 0;
        airWhy = SquadronWords.AirWhy(s, false) ?? (airCan ? null : "AIR SAR · " + air);
        SetSar(assignAir, SquadronWords.AirLabel(rescuer), airWhy == null, rescuer > 0, airWhy ?? SquadronWords.AirTip);
        string countdown = left >= 0f ? WmcText.Clock(left) : null;
        localWhy = SquadronWords.LocalWhy(s, false) is string stateWhy ? stateWhy : WingSearchAndRescue.CanOrganizeLocalRecovery(p, out string why) ? null : why;
        SetSar(assignLocal, SquadronWords.LocalLabel(asking, countdown), localWhy == null, asking || countdown != null, localWhy ?? SquadronWords.LocalTip(Credits.Price(cost)));
    }

    private string Slot(WingPilot p, PilotStatus s, bool next, WingMember m, int row, bool isInbound, in InboundRow launch, float left, float cost, bool airCan)
    {
        switch (s)
        {
            case PilotStatus.Flying:
                if (isInbound) return "#" + AvNum.Fixed(m != null ? m.Number : 0, 0) + " · " + SquadronWords.InboundSlot(InboundWords.Phase(launch.Phase), FieldName(launch.Field));
                if (m == null || row < 0) return SquadronWords.Row(s, false, 0);
                return SquadronWords.FlyingSlot(m.Number, "ELEMENT " + WmcText.Cut(wing.Roster.Name(last.Rows[row].Element), 12), WingRows.State(last.Rows[row]));
            case PilotStatus.Inbound: return isInbound ? SquadronWords.InboundSlot(InboundWords.Phase(launch.Phase), FieldName(launch.Field)) : SquadronWords.InboundSlot(InboundWords.Phase(InboundPhase.Queued), null);
            case PilotStatus.Downed: return SquadronWords.DownedSlot(Credits.Price(cost), airCan);
            case PilotStatus.Rescue: return SquadronWords.RescueSlot(number[IndexOf(p)]);
            case PilotStatus.Missing: return SquadronWords.MissingSlot(Credits.Price(cost), WmcText.Clock(WingSearchAndRescue.LocalRecoveryDuration));
            case PilotStatus.LocalSar: return SquadronWords.LocalSarSlot(WmcText.Clock(left));
            case PilotStatus.Captured: return SquadronWords.CapturedSlot;
            case PilotStatus.Kia: return SquadronWords.KiaSlot(p.LossCause, p.KilledBy);
            default: return SquadronWords.FreeSlot(next);
        }
    }

    private static string FieldName(Airbase field) => field != null ? BaseName.Short(WingRequisition.NameOf(field)).ToUpperInvariant() : null;

    private bool FindLaunch(WingPilot p, out InboundRow launch)
    {
        launch = default; if (p == null || SpawnService.Instance == null) return false;
        int n = SpawnService.Instance.Inbound(inboundRows);
        for (int i = 0; i < n && i < inboundRows.Length; i++) if (ReferenceEquals(inboundRows[i].Pilot, p)) { launch = inboundRows[i]; return true; }
        return false;
    }

    private static AircraftDefinition LastFlown(WingPilot p)
    {
        Encyclopedia enc = Encyclopedia.i;
        if (p == null || string.IsNullOrEmpty(p.LastAircraft) || enc == null || enc.aircraft == null) return null;
        foreach (AircraftDefinition d in enc.aircraft) if (d != null && d.unitName == p.LastAircraft) return d;
        return null;
    }

    private void SetIcon(AircraftDefinition d) { int k = d != null ? d.GetHashCode() : 0; if (k != iconFor) { iconFor = k; assign.SetIcon(d != null ? IconFactory.Aircraft(d) : null); } }
    private static void SetSar(AvControl b, string label, bool on, bool latched, string tip) { b.Label = label; b.Latched = latched; b.Interactable = on; b.Help = tip; }

    private void AirSar()
    {
        WingPilot p = inspected; if (last == null || p == null || client || airWhy != null) return;
        WmcUi.Order(last, () => { PilotDismounted survivor = WingSearchAndRescue.SurvivorOf(p); if (survivor != null) { WingOrders.Run(new WingOrder { Kind = OrderKind.Rescue, Units = new[] { survivor.persistentID.Id } }); barKey = int.MinValue; WmcPanel.Instance?.Refresh(); } });
    }

    private void LocalSar()
    {
        WingPilot p = inspected; if (p == null || client || localWhy != null) return;
        if (!localGate.Press(p.Callsign, Time.unscaledTime)) WingToast.Show(SquadronWords.LocalAsk(WmcText.Cut(p.Callsign, PilotPick.CallsignChars), Credits.Price(WingSearchAndRescue.LocalCost(p)), WmcText.Clock(WingSearchAndRescue.LocalRecoveryDuration)));
        else WingSearchAndRescue.OrganizeLocalRecovery(p);
        barKey = int.MinValue; WmcPanel.Instance?.Refresh();
    }
}

internal sealed class WmcStudio
{
    private sealed class Entry { public CustomPilotRecord Saved; public WingPilot Live; public string Callsign; }

    private static readonly LookLayer[] Layers = { LookLayer.Body, LookLayer.Face, LookLayer.Hair, LookLayer.Suit, LookLayer.Scene, LookLayer.Accessory };
    private static readonly string[] LayerKeys = { "BODY", "FACE", "HAIR", "SUIT", "SCENE", "GEAR" };
    private const float BioH = 72f, StudioKeyW = 84f;

    private readonly List<Entry> entries = new List<Entry>();
    private readonly List<WingPilot> roster = new List<WingPilot>();
    private readonly System.Random rng = new System.Random();
    private AvFlow flow;
    private AvPopup popup;
    private RectTransform popupParent;
    private bool built, layout, client, scanClient, draftNew, touched, cloned;
    private WmcContext last;
    private WingService wing;
    private int storeVersion = int.MinValue, rosterVersion = int.MinValue, draftSerial, draftRevision, stateRevision = -1, stateStore = int.MinValue, stateRoster = int.MinValue, studioKey = int.MinValue, pickerKey = int.MinValue, recordKey = int.MinValue;
    private string selected, draftOriginal, problem, recruitReason, radioText = WmcText.Unknown;
    private CustomPilotRecord draft, draftStart;
    private WingPilot draftLive, focusRequest;
    private readonly ConfirmGate rowGate = new ConfirmGate(), deleteGate = new ConfirmGate(), dischargeGate = new ConfirmGate();
    private DraftState stateShown;
    private PickerPart picker;
    private LookPart look;
    private WingIdCard idCard;
    private readonly IdCardFace idFace = new IdCardFace();
    private WmcNameField callsignField, nameField, bioField;
    private AvSection bioSection, lookSection;
    private AvStepper radioStepper;
    private AvNote noteLines, serviceLines;
    private AvAlert problemAlert;
    private AvControl saveButton, revertButton, cloneButton, deleteButton, recruitButton, meButton, clearPngButton;
    private readonly string[] layerText = { WmcText.Unknown, WmcText.Unknown, WmcText.Unknown, WmcText.Unknown, WmcText.Unknown, WmcText.Unknown };
    private readonly List<AvControl> tracked = new List<AvControl>(20);
    private readonly List<AvPopupEntry> pickEntries = new List<AvPopupEntry>(16);

    public string Hint => StudioWords.Hint;

    public void Build(AvFlow pageFlow, AvTicker ticker, int pageIndex)
    { flow = pageFlow; tracked.Clear(); BuildView(); built = true; pickerKey = studioKey = recordKey = int.MinValue; FillFields(); }

    public void UsePopup(AvPopup shared, RectTransform content) { popup = shared; popupParent = content; }
    public void Hide() { WmcNameField.BlurAny(); AvPopup.CloseAny(); }

    public void Refresh(WmcContext c)
    {
        last = c; Scan(c);
        if (focusRequest != null)
        {
            Entry e = Find(focusRequest.Callsign); focusRequest = null;
            if (e != null && !(!draftNew && string.Equals(e.Callsign, selected, StringComparison.OrdinalIgnoreCase)))
            { if (Dirty && !rowGate.Press(e.Callsign, Time.unscaledTime)) WingToast.Show(StudioWords.UnsavedAsk); else Select(e); }
        }
        if (!built) return;
        RefreshPicker(); RefreshStudio(); RefreshRecord();
        if (layout) { layout = false; flow.RequestRelayout(); }
    }

    public void Focus(WingPilot p) => focusRequest = p;

    private void Scan(WmcContext c)
    {
        client = c != null && c.Client; wing = client || c == null ? null : c.Wing; SavedPilotStore store = WingSavedPilots.Store;
        if (store.Version == storeVersion && WingPilotRoster.Version == rosterVersion && client == scanClient) return;
        bool sourceMoved = storeVersion != int.MinValue; storeVersion = store.Version; rosterVersion = WingPilotRoster.Version; scanClient = client;
        roster.Clear(); if (!client) WingPilotRoster.Roster(roster);
        entries.Clear();
        foreach (CustomPilotRecord r in store.Records) entries.Add(new Entry { Saved = r, Live = client ? null : WingPilotRoster.FindByCallsign(r.Callsign), Callsign = r.Callsign });
        foreach (WingPilot p in roster) if (store.Find(p.Callsign) == null) entries.Add(new Entry { Live = p, Callsign = p.Callsign });
        pickerKey = studioKey = recordKey = int.MinValue;
        if (draftNew) return;
        Entry sel = Find(selected);
        if (sel == null) { if (entries.Count > 0) Select(entries[0]); else Clear(); return; }
        draftLive = sel.Live; draftOriginal = sel.Saved?.Callsign;
        if (sourceMoved && !touched && !WmcNameField.Typing && !PilotStudio.Same(draftStart, sel.Saved ?? FromLive(sel.Live))) Select(sel);
    }

    private Entry Find(string callsign) { if (string.IsNullOrEmpty(callsign)) return null; foreach (Entry e in entries) if (string.Equals(e.Callsign, callsign, StringComparison.OrdinalIgnoreCase)) return e; return null; }
    private int IndexOf(string callsign) { for (int i = 0; i < entries.Count; i++) if (string.Equals(entries[i].Callsign, callsign, StringComparison.OrdinalIgnoreCase)) return i; return -1; }

    private void Select(Entry e)
    { selected = e.Callsign; draft = e.Saved != null ? PilotStudio.DraftOf(e.Saved) : FromLive(e.Live); draftStart = draft.Clone(); draftOriginal = e.Saved?.Callsign; draftLive = e.Live; draftNew = false; NewDraft(); }

    private void Clear() { selected = null; draft = draftStart = null; draftOriginal = null; draftLive = null; draftNew = false; NewDraft(); }
    private void NewDraft() { draftSerial++; draftRevision++; touched = cloned = false; problem = null; FillFields(); }

    private static CustomPilotRecord FromLive(WingPilot p)
    {
        var r = new CustomPilotRecord { Callsign = p.Callsign, Name = p.Name, DialogueTag = p.DialogueTag, Persona = p.Persona, Background = p.Background ?? "" };
        r.ApplySelection(PilotStudio.Frozen(p.Name, p.Callsign, p.PortraitSelection, p.PortraitFaction >= 0 ? p.PortraitFaction : PortraitFactions.Local));
        return r;
    }

    private DraftState StateOf()
    {
        if (draftRevision == stateRevision && storeVersion == stateStore && rosterVersion == stateRoster) return stateShown;
        stateRevision = draftRevision; stateStore = storeVersion; stateRoster = rosterVersion;
        CustomPilotRecord stored = draftOriginal != null ? WingSavedPilots.Store.Find(draftOriginal) : null;
        return stateShown = draft == null || draftNew ? DraftState.New
            : stored != null ? (PilotStudio.Same(draft, stored) ? DraftState.Saved : DraftState.Edited)
            : draftLive != null ? (PilotStudio.Same(draft, FromLive(draftLive)) ? DraftState.NotSaved : DraftState.Edited) : DraftState.New;
    }

    private bool Dirty => draft != null && (draftNew ? touched || cloned : StateOf() == DraftState.Edited);
    private void Edited() { touched = true; draftRevision++; problem = null; WmcPanel.Instance?.Refresh(); }
    private static bool Taken(string callsign) => WingSavedPilots.IsSaved(callsign) || WingPilotRoster.ContainsCallsign(callsign);

    private void Open(int entry)
    {
        if (entry < 0 || entry >= entries.Count) return; Entry e = entries[entry];
        if (!draftNew && string.Equals(e.Callsign, selected, StringComparison.OrdinalIgnoreCase)) return;
        if (Dirty && !rowGate.Press(e.Callsign, Time.unscaledTime)) { WingToast.Show(StudioWords.UnsavedAsk); return; }
        WmcNameField.BlurAny(); Select(e); WmcPanel.Instance?.Refresh();
    }

    private void NewPilot()
    {
        WmcNameField.BlurAny(); draft = PilotStudio.Generate(rng.Next, Taken); draftStart = draft.Clone();
        selected = null; draftOriginal = null; draftLive = null; draftNew = true; NewDraft(); WmcPanel.Instance?.Refresh();
    }

    private void Clone()
    {
        if (draft == null) return; ReadFields(); WmcNameField.BlurAny();
        string callsign = WingSavedPilots.Store.CloneName(draft.Callsign, WingPilotRoster.ContainsCallsign);
        CustomPilotRecord copy = draft.Clone(callsign); copy.DialogueTag = PilotStudio.TagAfterRename(draft.Callsign, callsign, draft.DialogueTag);
        draft = copy; draftStart = copy.Clone(); selected = null; draftOriginal = null; draftLive = null; draftNew = true; NewDraft(); cloned = true; WmcPanel.Instance?.Refresh();
    }

    private void Delete()
    {
        if (draftNew || draftOriginal == null) return; string callsign = draftOriginal;
        if (!deleteGate.Press(callsign, Time.unscaledTime)) { WingToast.Show(StudioWords.DeleteAsk(callsign)); pickerKey = int.MinValue; WmcPanel.Instance?.Refresh(); return; }
        if (!WingSavedPilots.Delete(callsign, out string why)) problem = why; else WingToast.Show("Deleted " + callsign + " from the saved pilots");
        WmcPanel.Instance?.Refresh();
    }

    private void Import() { WingSavedPilots.Import(out int added, out int skipped, out int files); WingToast.Show(StudioWords.ImportToast(added, skipped, files)); WmcPanel.Instance?.Refresh(); }
    private void Export() => WingToast.Show(WingSavedPilots.Export(out int n) ? StudioWords.ExportToast(n) : "EXPORT failed: see the log");
    private void ToggleMe() { if (draft != null && !draftNew && draftOriginal != null && !WingSavedPilots.IsMe(draftOriginal)) { WingSavedPilots.SetMe(draftOriginal); WingToast.Show("You fly as " + draftOriginal); WmcPanel.Instance?.Refresh(); } }

    private void LoadPng()
    {
        if (draft == null) return; ReadFields(); WmcNameField.BlurAny();
        string source = FileDialog.OpenImage("Portrait for " + draft.Callsign, WingSavedPilots.PortraitFolder); if (source == null) return;
        if (WingSavedPilots.LoadPortrait(draft.Callsign, source, out string why)) WingToast.Show("Portrait loaded for " + draft.Callsign); else problem = why;
        studioKey = int.MinValue; WmcPanel.Instance?.Refresh();
    }

    private void SavePng()
    {
        if (draft == null) return; ReadFields(); WmcNameField.BlurAny(); System.IO.Directory.CreateDirectory(WingSavedPilots.PortraitFolder);
        string from = PilotPortrait.FromFile(draft.Callsign) != null || draftNew || draftOriginal == null ? draft.Callsign : draftOriginal;
        string target = FileDialog.SavePng("Save the portrait of " + draft.Callsign, WingSavedPilots.PortraitFolder, draft.Callsign + "_portrait.png"); if (target == null) return;
        if (WingSavedPilots.SavePortrait(from, draft.Selection, target, out string why)) WingToast.Show("Portrait saved: " + System.IO.Path.GetFileName(target)); else problem = why;
        WmcPanel.Instance?.Refresh();
    }

    private void ClearPng()
    {
        if (draft == null) return;
        if (WingSavedPilots.ClearPortrait(draft.Callsign) | (!draftNew && draftOriginal != null && WingSavedPilots.ClearPortrait(draftOriginal)))
            WingToast.Show("PNG portrait dropped: the stepped look is back");
        studioKey = int.MinValue; WmcPanel.Instance?.Refresh();
    }

    private void RecruitOrDischarge()
    {
        if (client || draft == null || recruitReason != null) return;
        WingPilot live = draftNew ? null : draftLive;
        if (live == null)
        {
            CustomPilotRecord stored = draftOriginal != null ? WingSavedPilots.Store.Find(draftOriginal) : null;
            WingPilot joined = stored != null ? WingPilotRoster.Enlist(stored) : null;
            WingToast.Show(joined != null ? "Recruited " + joined.Callsign + " for this mission" : "Could not recruit " + draft.Callsign);
            WmcPanel.Instance?.Refresh(); return;
        }
        if (!dischargeGate.Press(live.Callsign, Time.unscaledTime)) { WingToast.Show("Discharge " + live.Callsign + " from this mission? Press DISCHARGE again"); recordKey = int.MinValue; WmcPanel.Instance?.Refresh(); return; }
        WingToast.Show(WingPilotRoster.RemoveFromSquadron(live) ? "Discharged " + live.Callsign + " from this mission" : "Could not discharge " + live.Callsign);
        WmcPanel.Instance?.Refresh();
    }

    private bool IsCurrent(string id) => draft != null && id == draftSerial.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private void CommitCallsign(string id, string text)
    {
        if (!IsCurrent(id)) return; string callsign = PilotText.Callsign(text);
        if (callsign.Length == 0 || callsign == draft.Callsign) { callsignField.SetText(draft.Callsign); return; }
        draft.DialogueTag = PilotStudio.TagAfterRename(draft.Callsign, callsign, draft.DialogueTag); draft.Callsign = callsign; callsignField.SetText(callsign); Edited();
    }

    private void CommitName(string id, string text)
    {
        if (!IsCurrent(id)) return; string name = PilotText.Name(text);
        if (name.Length == 0 || name == draft.Name) { nameField.SetText(draft.Name); return; }
        draft.Name = name; nameField.SetText(name); Edited();
    }

    private void CommitBio(string id, string text)
    {
        if (!IsCurrent(id)) return; string bio = PilotText.Bio(text); bioField.SetText(bio);
        if (bio != (draft.Background ?? "")) { draft.Background = bio; Edited(); }
    }

    private void ReadFields()
    {
        if (draft == null || callsignField == null) return;
        string id = draftSerial.ToString(System.Globalization.CultureInfo.InvariantCulture);
        CommitCallsign(id, callsignField.Text); CommitName(id, nameField.Text); CommitBio(id, bioField.Text);
    }

    private void StepLook(LookLayer layer, int dir) { if (draft != null) { draft.ApplySelection(PilotStudio.Step(draft.Selection, layer, dir)); Edited(); } }
    private void RandomLook() { if (draft != null) { draft.ApplySelection(PilotStudio.RandomLook(rng.Next)); Edited(); } }
    private void StepRadio(int dir) { if (draft != null) { draft.Persona = (ChatterPersona)((((int)draft.Persona + dir) % ChatterPersonas.Count + ChatterPersonas.Count) % ChatterPersonas.Count); Edited(); } }

    private void RandomCallsign()
    {
        if (draft == null) return; ReadFields();
        string callsign = PilotText.Callsign(PilotIdentity.Callsign(rng.Next, c => Taken(PilotText.Callsign(c))));
        draft.DialogueTag = PilotStudio.TagAfterRename(draft.Callsign, callsign, draft.DialogueTag); draft.Callsign = callsign; callsignField.SetText(callsign); Edited();
    }

    private void RandomName() { if (draft != null) { ReadFields(); draft.Name = PilotText.Name(PilotIdentity.Name(rng.Next)); nameField.SetText(draft.Name); Edited(); } }
    private void GenerateBio() { if (draft != null) { ReadFields(); draft.Background = PilotText.Bio(PilotIdentity.Background(rng.Next, draft.Persona)); bioField.SetText(draft.Background); Edited(); } }

    private void Save()
    {
        if (draft == null) return; ReadFields(); WmcNameField.BlurAny(); string callsign = draft.Callsign;
        if (!WingSavedPilots.Save(draft, draftNew ? null : draftOriginal, client || draftNew ? null : draftLive, out string why)) { problem = why; WmcPanel.Instance?.Refresh(); return; }
        WingToast.Show(StudioWords.Saved(callsign)); draftNew = false; selected = callsign; storeVersion = int.MinValue;
        Scan(last); Entry e = Find(callsign); if (e != null) Select(e); WmcPanel.Instance?.Refresh();
    }

    private void Revert()
    {
        if (draft == null) return; ReadFields();
        if (Dirty && !rowGate.Press("#revert", Time.unscaledTime)) { WingToast.Show(StudioWords.UnsavedAsk); return; }
        WmcNameField.BlurAny(); Entry e = draftNew ? null : Find(selected);
        if (e != null) Select(e); else if (draftStart != null) { draft = draftStart.Clone(); NewDraft(); }
        WmcPanel.Instance?.Refresh();
    }

    private void BuildView()
    {
        AvFlow f = flow;
        f.Section(AvIcon.User, "Pilot");
        picker = f.Add(new PickerPart(f.Content, () => Step(-1), OpenPicker, () => Step(1)));
        picker.Prev.Help = "The previous pilot."; picker.Next.Help = "The next pilot."; picker.Pick.Help = "Pick a pilot: saved pilots first, then this mission's unsaved ones.";
        AvControl[] file = f.Buttons(
            new AvControl.Spec("NEW", NewPilot, AvButtonStyle.Default, AvIcon.Plus),
            new AvControl.Spec("CLONE", Clone, AvButtonStyle.Default, AvIcon.Copy),
            new AvControl.Spec("DELETE", Delete, AvButtonStyle.Danger, AvIcon.Trash),
            new AvControl.Spec("IMPORT", Import, AvButtonStyle.Default, AvIcon.ArrowDown),
            new AvControl.Spec("EXPORT", Export, AvButtonStyle.Default, AvIcon.ArrowUpRight),
            new AvControl.Spec("FOLDER", () => WingSavedPilots.OpenFolder(), AvButtonStyle.Default, AvIcon.Folder)).Controls;
        file[0].Help = "A new pilot as a draft: a random identity, look and bio. Nothing is saved until SAVE.";
        cloneButton = file[1]; cloneButton.Help = "Copy this pilot into a new draft under the next free callsign.";
        deleteButton = file[2]; deleteButton.Help = "Delete this saved pilot (press twice). This mission keeps them.";
        file[3].Help = "Add pilots from the Pilots folder: new callsigns only, the files are left as they are.";
        file[4].Help = "Write every saved pilot to Pilots/exported_pilots.json."; file[5].Help = "Open the Pilots folder.";

        idCard = f.Add(new WingIdCard(f.Content)); problemAlert = f.Add(new AvAlert(f.Content)); noteLines = f.Add(new AvNote(f.Content) { CollapseEmpty = true });
        AvControl[] verbs = f.Buttons(new AvControl.Spec("SAVE", Save, AvButtonStyle.Primary, AvIcon.CircleCheck),
            new AvControl.Spec("REVERT", Revert, AvButtonStyle.Default, AvIcon.ArrowBackUp),
            new AvControl.Spec("RECRUIT", RecruitOrDischarge, AvButtonStyle.Default, AvIcon.UsersGroup),
            new AvControl.Spec("FLY AS", ToggleMe, AvButtonStyle.Default, AvIcon.User)).Controls;
        saveButton = verbs[0]; revertButton = verbs[1]; recruitButton = verbs[2]; meButton = verbs[3];
        saveButton.Help = "Keep this pilot for every mission: identity, look and bio."; revertButton.Help = "Drop the edits since the last save or pick.";
        recruitButton.Help = StudioWords.RecruitTip; serviceLines = f.Add(new AvNote(f.Content) { CollapseEmpty = true });

        lookSection = f.Section(AvIcon.MoodSmile, "Look", "Steps the portrait");
        look = f.Add(new LookPart(f.Content, layerText, StepLook));
        for (int i = 0; i < Layers.Length; i++) { AvStepper s = look.Steppers[i]; s.Minus.Help = s.Plus.Help = "Step this layer of the portrait."; Track(s.Minus); Track(s.Plus); }
        AvControl[] lookVerbs = f.Buttons(new AvControl.Spec("RANDOM", RandomLook, AvButtonStyle.Default, AvIcon.Refresh),
            new AvControl.Spec("LOAD PNG", LoadPng, AvButtonStyle.Default, AvIcon.Camera),
            new AvControl.Spec("SAVE PNG", SavePng, AvButtonStyle.Default, AvIcon.DeviceFloppy),
            new AvControl.Spec("CLEAR PNG", ClearPng, AvButtonStyle.Danger, AvIcon.X)).Controls;
        lookVerbs[0].Help = "A random face, hair, uniform, gear and scene.";
        lookVerbs[1].Help = "Pick a PNG or JPG for this pilot's portrait (cropped to 4:5). It shows at once, everywhere; the steppers wait under it.";
        lookVerbs[2].Help = "Write this portrait to a PNG file you choose.";
        clearPngButton = lookVerbs[3]; clearPngButton.Help = "Drop the PNG portrait and go back to the stepped look (the file is kept as .png.old).";
        Track(lookVerbs[0]); Track(lookVerbs[1]); Track(lookVerbs[2]);

        f.Section(AvIcon.Typography, "Identity");
        callsignField = f.Add(new WmcNameField(f.Content, "CALLSIGN", PilotText.CallsignChars, CommitCallsign,
            "The callsign the wing and the radio use: letters, digits and hyphens, 14 at most. SAVE keeps it.", "CALLSIGN",
            keyWidth: StudioKeyW, button: new AvControl.Spec("RANDOM", RandomCallsign, AvButtonStyle.Default, AvIcon.Refresh)));
        callsignField.Button.Help = "A random callsign nobody in the squadron uses."; Track(callsignField.Button);
        nameField = f.Add(new WmcNameField(f.Content, "NAME", PilotText.NameChars, CommitName,
            "The pilot's name, 24 characters at most. SAVE keeps it.", "NAME",
            keyWidth: StudioKeyW, button: new AvControl.Spec("RANDOM", RandomName, AvButtonStyle.Default, AvIcon.Refresh)));
        nameField.Button.Help = "A random name."; Track(nameField.Button);
        radioStepper = f.Add(new AvStepper(f.Content, "RADIO", () => radioText, () => StepRadio(-1), () => StepRadio(1)));
        radioStepper.Minus.Help = radioStepper.Plus.Help = "How this pilot talks on the radio."; Track(radioStepper.Minus); Track(radioStepper.Plus);

        bioSection = f.Section(AvIcon.Message2, "Service bio", StudioWords.BioCounter(0));
        AvControl generate = f.Buttons(new AvControl.Spec("GENERATE", GenerateBio, AvButtonStyle.Default, AvIcon.Refresh)).Controls[0];
        generate.Help = "A new bio in this pilot's radio voice."; Track(generate);
        bioField = f.Add(new WmcNameField(f.Content, null, PilotText.BioChars, CommitBio, "A few lines about the pilot, 280 characters at most. SAVE keeps it.", "BIO", multiline: true, height: BioH));
    }

    private void Track(AvControl b) { if (tracked.Count < 20) tracked.Add(b); }

    private void FillFields()
    {
        if (callsignField == null) return;
        string id = draft != null ? draftSerial.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
        foreach (WmcNameField f in new[] { callsignField, nameField, bioField }) { f.EditingId = id; f.SetInteractable(draft != null); }
        callsignField.SetText(draft?.Callsign ?? ""); nameField.SetText(draft?.Name ?? ""); bioField.SetText(draft?.Background ?? ""); studioKey = int.MinValue;
    }

    private void EnsurePopup() { if (popup == null) { popupParent = flow.Content; popup = new AvPopup(flow.Content, flow.Width); } }

    private void OpenPicker()
    {
        if (entries.Count == 0) return; EnsurePopup(); int at = IndexOf(selected); pickEntries.Clear();
        foreach (Entry e in entries)
        {
            int n = 0; PilotStatus s = e.Live != null ? WmcPilots.StatusOf(e.Live, wing, out n) : PilotStatus.Free;
            string detail = (WingSavedPilots.IsMe(e.Saved?.Callsign) ? "YOU · " : "") + (e.Saved != null ? "SAVED" : "NOT SAVED") + " · " + (client ? "" : e.Live != null ? SquadronWords.Row(s, false, n) : "NOT IN MISSION");
            pickEntries.Add(new AvPopupEntry(WmcText.Cut(e.Callsign, PilotText.CallsignChars), detail, pickEntries.Count == at));
        }
        popup.Show(WmcPopup.Area(popupParent, picker.Pick.Rect, pickEntries.Count), pickEntries, Open);
    }

    private void Step(int dir)
    {
        if (entries.Count == 0) return; int at = draftNew ? -1 : IndexOf(selected);
        Open(at < 0 ? (dir > 0 ? 0 : entries.Count - 1) : ((at + dir) % entries.Count + entries.Count) % entries.Count);
    }

    private static void Enable(AvControl b, bool on) { if (b.Interactable != on) b.Interactable = on; }

    private void RefreshPicker()
    {
        int at = IndexOf(selected); bool deleting = draftOriginal != null && deleteGate.IsArmed(draftOriginal, Time.unscaledTime); int key;
        unchecked { key = storeVersion * 31 + rosterVersion * 17 + at * 131 + (client ? 3 : 0) + (draftNew ? 5 : 0) + draftRevision * 7 + entries.Count * 1009 + (deleting ? 11 : 0); }
        if (key == pickerKey) return; pickerKey = key;
        string name = draft == null ? (entries.Count == 0 ? (WingSavedPilots.Problem != null ? "SAVED PILOTS UNREADABLE" : "NO PILOTS · NEW STARTS ONE") : "PICK A PILOT") : WmcText.Cut(draft.Callsign, PilotText.CallsignChars);
        picker.Pick.Label = name + " ›"; picker.Pick.Help = WingSavedPilots.Problem ?? "Pick a pilot: saved pilots first, then this mission's unsaved ones.";
        bool several = entries.Count > 1 || (draftNew && entries.Count > 0); Enable(picker.Prev, several); Enable(picker.Next, several); Enable(picker.Pick, entries.Count > 0);
        bool saved = !draftNew && draftOriginal != null; Enable(cloneButton, draft != null); Enable(deleteButton, saved);
        deleteButton.Label = saved && deleting ? "DELETE?" : "DELETE";
        deleteButton.Help = saved ? "Delete this saved pilot (press twice). This mission keeps them." : "Only a saved pilot can be deleted.";
    }

    private void RefreshStudio()
    {
        Sprite portrait = FilePortrait(); int key;
        unchecked { key = draftRevision * 31 + draftSerial * 7 + storeVersion * 131 + rosterVersion * 17 + (problem != null ? problem.GetHashCode() : 0) + (portrait != null ? portrait.GetInstanceID() : 0) * 3 + (WingSavedPilots.IsMe(draftNew ? null : draftOriginal) ? 5 : 0); }
        if (key == studioKey) return; studioKey = key; layout = true; bool has = draft != null; DraftState state = has ? StateOf() : DraftState.Saved; string rail = "inert";
        picker.Chip.Set(has ? StudioWords.Chip(state, out rail) : WmcText.Unknown, has ? WmcState.Of(rail) : AvState.Inert);
        RefreshCard(has, portrait); PortraitSelection sel = has ? draft.Selection : PilotPortraitGenerator.DefaultSelection;
        layerText[0] = PilotPortraitGenerator.BodyLabel(sel.Body); layerText[1] = StudioWords.Face(sel.Face);
        layerText[2] = StudioWords.Hair(sel.Hair); layerText[3] = PilotPortraitGenerator.UniformLabel(sel.Uniform);
        layerText[4] = StudioWords.Scene(sel.Backdrop); layerText[5] = PilotPortraitGenerator.AccessoryLabel(sel.Accessory);
        look.RefreshValues(); radioText = has ? StudioWords.Radio(draft.Persona) : WmcText.Unknown; radioStepper.Refresh();
        bioSection.SetCaption(StudioWords.BioCounter(has ? (draft.Background ?? "").Length : 0));
        foreach (AvControl b in tracked) Enable(b, has);
        bool png = has && portrait != null; Enable(clearPngButton, png);
        lookSection.SetCaption(png ? "PNG PORTRAIT · CLEAR PNG TO STEP" : "STEPS THE PORTRAIT");
        bool me = has && WingSavedPilots.IsMe(draftNew ? null : draftOriginal);
        meButton.Latched = me; meButton.Label = me ? "YOU" : "FLY AS"; Enable(meButton, has && WingSavedPilots.Me != null && !me && !draftNew && draftOriginal != null);
        meButton.Help = WingSavedPilots.Me == null ? "The SQD dossier is not running." : me ? "You fly as this pilot: the SQD dossier shows them. FLY AS on another pilot changes it."
            : draftNew || draftOriginal == null ? "Save the pilot first: you can fly as a saved pilot." : "Fly as this pilot: the SQD dossier takes their callsign, name, bio and portrait.";
        Enable(saveButton, has && state != DraftState.Saved);
        saveButton.Help = !has ? StudioWords.NoPilot : state == DraftState.Saved ? "Saved: nothing to save." : "Keep this pilot for every mission: identity, look and bio.";
        Enable(revertButton, has && (state == DraftState.Edited || (draftNew && touched)));
        if (problem != null) problemAlert.Show(AvIcon.AlertTriangle, "PROBLEM", problem, AvState.Caution); else problemAlert.Hide();
        noteLines.Set(problem != null ? "" : !has ? StudioWords.NoPilot : state == DraftState.Edited ? "EDITED · SAVE keeps it, REVERT drops it" : "");
    }

    private void RefreshCard(bool has, Sprite portrait)
    {
        if (!has)
        {
            idFace.Callsign = idFace.Name = idFace.Number = idFace.Bio = ""; idFace.Radio = WmcText.Unknown;
            idFace.RankWord = PilotPerks.RankName(WingRank.Rookie).ToUpperInvariant(); idFace.Rank = WingRank.Rookie;
            idFace.Portrait = PilotPortrait.Preview(PilotPortraitGenerator.DefaultSelection); idCard.Show(idFace); return;
        }
        CustomPilotRecord stored = !draftNew && draftOriginal != null ? WingSavedPilots.Store.Find(draftOriginal) : null;
        WingRank rank = draftLive != null && !draftNew ? draftLive.Rank : stored != null ? PilotPerks.RankFor(stored.Xp) : WingRank.Rookie;
        idFace.Callsign = WmcText.Cut(draft.Callsign ?? "", PilotText.CallsignChars); idFace.Name = WmcText.Cut(draft.Name ?? "", PilotText.NameChars);
        idFace.Rank = rank; idFace.RankWord = PilotPerks.RankName(rank).ToUpperInvariant(); idFace.Radio = StudioWords.Radio(draft.Persona);
        idFace.Number = PersonnelFile.Number(draft.Callsign, draft.Name);
        string excerpt = PersonnelFile.Excerpt(draft.Background, 150); idFace.Bio = excerpt.Length > 0 ? "\"" + excerpt + "\"" : "";
        idFace.Portrait = portrait != null ? portrait : PilotPortrait.Preview(draft.Selection); idCard.Show(idFace);
    }

    private Sprite FilePortrait()
    {
        if (draft == null) return null;
        Sprite file = PilotPortrait.FromFile(draft.Callsign);
        return file != null ? file : (draftNew ? null : PilotPortrait.FromFile(draftOriginal));
    }

    private void RefreshRecord()
    {
        CustomPilotRecord stored = !draftNew && draftOriginal != null ? WingSavedPilots.Store.Find(draftOriginal) : null;
        WingPilot live = draftNew || client ? null : draftLive; int n = 0; PilotStatus s = live != null ? WmcPilots.StatusOf(live, wing, out n) : PilotStatus.Free;
        bool asking = live != null && dischargeGate.IsArmed(live.Callsign, Time.unscaledTime); int key;
        unchecked { key = storeVersion * 31 + rosterVersion * 17 + draftSerial * 7 + (int)s * 131 + n * 1009 + (asking ? 3 : 0) + (client ? 5 : 0) + (draftNew ? 11 : 0) + (stored != null ? 13 : 0); }
        if (key == recordKey) return; recordKey = key; layout = true;
        recruitReason = client ? StudioWords.ClientRecord : draft == null ? StudioWords.NoPilot
            : live == null && stored == null ? "Save the pilot first: RECRUIT adds a saved pilot to this mission." : live != null ? StudioWords.DischargeWhy(s) : null;
        recruitButton.Label = StudioWords.RecruitLabel(live != null, asking); recruitButton.Latched = asking; Enable(recruitButton, recruitReason == null);
        recruitButton.Help = recruitReason ?? (live != null ? StudioWords.DischargeTip : StudioWords.RecruitTip);
        serviceLines.Set(stored != null ? StudioWords.Service(stored.Missions, stored.Sorties, stored.Kills) + " · " + StudioWords.BestRank(stored.Missions, stored.Xp)
            : draft == null ? "" : live != null ? SquadronWords.Row(s, ReferenceEquals(live, WingPilotRoster.Upcoming), n) + " · " + StudioWords.NotSaved : StudioWords.NotSaved);
    }

    private sealed class PickerPart : AvPart
    {
        private const float StepW = 34f, ChipW = 104f, Gap = AvGridTokens.Gap / 2f;
        public readonly AvControl Prev, Pick, Next; public readonly AvChip Chip;
        public PickerPart(RectTransform parent, Action prev, Action pick, Action next)
        {
            Rect = AvLay.Child(parent, "Picker"); Prev = AvControl.Make(Rect, new AvControl.Spec("", prev, AvButtonStyle.Quiet, AvIcon.ChevronLeft));
            Pick = AvControl.Make(Rect, new AvControl.Spec("PILOT", pick, AvButtonStyle.Default, AvIcon.User)); Next = AvControl.Make(Rect, new AvControl.Spec("", next, AvButtonStyle.Quiet, AvIcon.ChevronRight));
            Chip = new AvChip(Rect); Chip.Set(WmcText.Unknown, AvState.Inert);
        }
        public override float Measure(float width) => AvGridTokens.Row;
        public override void Place(AvSlot s) { base.Place(s); float pickW = s.W - 2f * StepW - ChipW - 3f * Gap; AvLay.Place(Prev.Rect, 0f, 0f, StepW, s.H); AvLay.Place(Pick.Rect, StepW + Gap, 0f, pickW, s.H); AvLay.Place(Next.Rect, StepW + Gap + pickW + Gap, 0f, StepW, s.H); AvLay.Place(Chip.Rect, s.W - ChipW, (s.H - AvGridTokens.ChipStrip) * 0.5f, ChipW, AvGridTokens.ChipStrip); }
        public override void Restyle() { Prev.Restyle(); Pick.Restyle(); Next.Restyle(); Chip.Restyle(); }
    }

    private sealed class LookPart : AvPart
    {
        public readonly AvStepper[] Steppers = new AvStepper[6];
        public LookPart(RectTransform parent, string[] values, Action<LookLayer, int> step)
        {
            Rect = AvLay.Child(parent, "Look");
            for (int i = 0; i < Steppers.Length; i++) { int k = i; LookLayer layer = Layers[i]; Steppers[i] = new AvStepper(Rect, LayerKeys[i], () => values[k], () => step(layer, -1), () => step(layer, 1)) { Parent = this }; }
            Restyle();
        }
        public void RefreshValues() { foreach (AvStepper s in Steppers) s.Refresh(); }
        public override float Measure(float width) { float cw = AvFlowMath.ColumnWidth(width, 2, AvGridTokens.Gap), height = 0f; for (int i = 0; i < Steppers.Length; i += 2) height += RowHeight(i, cw) + (i == 0 ? 0f : 2f); return height; }
        private float RowHeight(int index, float width) => Mathf.Max(Steppers[index].Measure(width), Steppers[index + 1].Measure(width));
        public override void Place(AvSlot s) { base.Place(s); float cw = AvFlowMath.ColumnWidth(s.W, 2, AvGridTokens.Gap), y = 0f; for (int i = 0; i < Steppers.Length; i += 2) { float height = RowHeight(i, cw); Steppers[i].Place(new AvSlot(0f, y, cw, height)); Steppers[i + 1].Place(new AvSlot(cw + AvGridTokens.Gap, y, cw, height)); y += height + 2f; } }
        public override void Restyle() { foreach (AvStepper s in Steppers) s.Restyle(); }
    }
}

internal readonly struct WingInk
{
    private static readonly float[] Xs = new float[48], Ys = new float[48];
    private readonly AvQuadBuffer buffer;
    private readonly float height;
    public WingInk(AvQuadBuffer b, float h) { buffer = b; height = h; }
    public void Line(float x0, float y0, float x1, float y1, float w, Color c) => AvStrokes.Line(buffer, x0, height - y0, x1, height - y1, w, c.ToRgba());
    public void Rect(float x, float y, float w, float h, Color c) => AvStrokes.Fill(buffer, x, height - y - h, w, h, c.ToRgba());

    public void Poly(float[] xs, float[] ys, int n, bool closed, float w, Color c)
    { n = Mathf.Min(n, Xs.Length); for (int i = 0; i < n; i++) { Xs[i] = xs[i]; Ys[i] = height - ys[i]; } AvStrokes.Polyline(buffer, Xs, Ys, n, closed, w, c.ToRgba()); }

    public void Diamond(float cx, float cy, float r, float w, Color c) => AvStrokes.Diamond(buffer, cx, height - cy, r, w, c.ToRgba());

    public void Rank(float cx, float cy, float size, WingRank rank, Color c)
    {
        int stripes = rank == WingRank.Rookie ? 1 : rank == WingRank.Wingman ? 2 : 3;
        float half = size * 0.5f, drop = size * 0.28f, pitch = Mathf.Max(2.2f, size * 0.24f), top = cy - ((stripes - 1) * pitch) * 0.5f;
        for (int i = 0; i < stripes; i++) { float y = top + i * pitch; Line(cx - half, y + drop, cx, y, 1.3f, c); Line(cx, y, cx + half, y + drop, 1.3f, c); }
        if (rank == WingRank.Ace) Line(cx - half * 0.7f, top - pitch * 0.9f, cx + half * 0.7f, top - pitch * 0.9f, 1.3f, c);
        if (rank == WingRank.Legend) Diamond(cx, top - pitch * 1.1f, size * 0.16f, 1.2f, c);
    }

    public void Insignia(float x, float y, float w, float h, Color edge, Color accent)
    {
        Xs[0] = x; Xs[1] = x + w; Xs[2] = x + w; Xs[3] = x + w * 0.5f; Xs[4] = x;
        Ys[0] = height - y; Ys[1] = height - y; Ys[2] = height - (y + h * 0.58f); Ys[3] = height - (y + h); Ys[4] = height - (y + h * 0.58f);
        AvStrokes.Polyline(buffer, Xs, Ys, 5, true, 1.4f, edge.ToRgba());
        float cx = x + w * 0.5f;
        Line(x + w * 0.2f, y + h * 0.62f, cx, y + h * 0.38f, 1.6f, accent); Line(cx, y + h * 0.38f, x + w * 0.8f, y + h * 0.62f, 1.6f, accent);
        Line(x + w * 0.2f, y + h * 0.76f, cx, y + h * 0.52f, 1.6f, accent); Line(cx, y + h * 0.52f, x + w * 0.8f, y + h * 0.76f, 1.6f, accent);
        Diamond(cx, y + h * 0.2f, w * 0.12f, 1.2f, accent);
    }

    public void Clip(float x, float y, Color c)
    {
        Xs[0] = x; Xs[1] = x; Xs[2] = x + 9f; Xs[3] = x + 9f; Xs[4] = x + 3f; Xs[5] = x + 3f; Xs[6] = x + 6f;
        Ys[0] = height - (y + 14f); Ys[1] = height - (y + 2f); Ys[2] = height - (y + 2f); Ys[3] = height - (y + 18f);
        Ys[4] = height - (y + 18f); Ys[5] = height - (y + 6f); Ys[6] = height - (y + 6f);
        AvStrokes.Polyline(buffer, Xs, Ys, 7, false, 1.2f, c.ToRgba());
    }
    public void Ribbon(float x, float y, float w, float h, Color field, Color stripe) { Rect(x, y, w, h, field); Rect(x + w * 0.3f, y, w * 0.12f, h, stripe); Rect(x + w * 0.58f, y, w * 0.12f, h, stripe); }
    public float Barcode(float x, float y, float h, int[] widths, int n, float unit, Color c) { float cx = x; for (int i = 0; i < n; i++) { Rect(cx, y, widths[i] * unit, h, c); cx += (widths[i] + 1) * unit; } return cx - x; }
    public static TextMeshProUGUI Label(RectTransform parent, string name, AvTextRole role, TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft, string text = "")
    {
        TextMeshProUGUI t = AvText.Make(parent, name, role, text, align);
        AvText.Fit(t, false); t.overflowMode = TextOverflowModes.Ellipsis;
        return t;
    }
}

internal sealed class WingInsigniaImage
{
    private readonly Image image;
    public WingInsigniaImage(RectTransform parent) { image = AvLay.Solid(parent, "Insignia", Color.white); image.preserveAspect = true; image.enabled = false; }
    public void Place(float x, float y, float w, float h) { RectTransform t = image.rectTransform; AvLay.Place(t, x, y, w, h); t.pivot = new Vector2(0.5f, 0.5f); t.anchoredPosition = new Vector2(x + w * 0.5f, -(y + h * 0.5f)); }
    public bool Show() { Sprite sprite = SquadronInsignia.Instance?.Current; if (image.sprite != sprite) image.sprite = sprite; image.enabled = sprite != null; return sprite != null; }
}

internal sealed class WingSquadronHead : AvPart
{
    private const float InsigniaW = 34f, InsigniaH = 40f, MinH = 46f;
    private readonly AvVector art; private readonly WingInsigniaImage mark; private readonly TMP_Text title, counts; private readonly Image rule;

    public WingSquadronHead(RectTransform parent)
    {
        Rect = AvLay.Child(parent, "SquadronHead"); art = AvVector.Create(Rect, "Insignia", 48); mark = new WingInsigniaImage(Rect);
        title = WingInk.Label(Rect, "Title", AvTextRole.Head, text: SquadronWords.SquadronTitle);
        counts = AvText.Make(Rect, "Counts", AvTextRole.ProseSmall, "", TextAlignmentOptions.TopLeft, true);
        rule = AvLay.Solid(Rect, "Rule", Color.clear); Restyle();
    }

    public void SetCounts(string line) { if (string.Equals(counts.text, line, StringComparison.Ordinal)) return; AvBind.Text(counts, line); Changed(); }
    private float TextW(float w) => w - InsigniaW - 12f;
    public override float Measure(float width) => Mathf.Max(MinH, 22f + AvText.Height(counts, TextW(width)) + 4f);

    public override void Place(AvSlot s)
    {
        base.Place(s); AvBind.Place(title.rectTransform, InsigniaW + 12f, 0f, TextW(s.W), 22f);
        AvBind.Place(counts.rectTransform, InsigniaW + 12f, 22f, TextW(s.W), Mathf.Max(16f, AvText.Height(counts, TextW(s.W))));
        AvBind.Place(rule.rectTransform, 0f, s.H - 1f, s.W, 1f); mark.Place(1f, 2f, InsigniaW, InsigniaH); Draw(s.H);
    }

    private void Draw(float h) { art.Buffer.Clear(); if (!mark.Show()) new WingInk(art.Buffer, h).Insignia(1f, 2f, InsigniaW, InsigniaH, AvStyleHost.FuiColor("frame", AvTheme.Frame), WmcState.Color("warn")); art.Commit(); }
    public override void Restyle() { AvBind.Color(title, AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary)); AvBind.Color(counts, AvInk.Dim); AvBind.Color(rule, AvStyleHost.FuiColor("hairline", AvTheme.Hairline).WithAlpha(0.6f)); }
}

internal sealed class FileFace
{
    public string Tab = "", Callsign = "", Name = "", RankLine = "", Stats = "", Radio = "", Stamp = "", Rail = "inert", RibbonHelp = "";
    public WingRank Rank; public float Xp; public bool Dim; public readonly RibbonId[] Rack = new RibbonId[Ribbons.Max]; public int RibbonCount;
}

internal sealed class WingFileTop : AvPart
{
    public const float H = 164f;
    private const float PortraitW = 72f, PortraitH = 96f, TextX = 84f, StampW = 104f, StampH = 24f, TabH = 16f;
    private static readonly string[] LadderLetters = { "R", "W", "V", "A", "L" };
    private readonly Image portrait, ribbonHit; private readonly AvGaugeGraphic xpBar; private readonly AvFrame portraitBox; private readonly Image[] ticks = new Image[4];
    private readonly AvVector art; private readonly TMP_Text tab, callsign, name, rankLine, stats, radio, ribbonCaption; private readonly TMP_Text[] letters = new TMP_Text[5];
    private readonly WingBadge stamp; private readonly FileFace face = new FileFace();
    private WingPilot shown; private int look = int.MinValue, faction = int.MinValue; private bool portraitSet; private float width = 300f;

    public WingFileTop(RectTransform parent)
    {
        Rect = AvLay.Child(parent, "FileTop"); tab = WingInk.Label(Rect, "Tab", AvTextRole.Micro);
        portraitBox = AvFrame.Add(Rect, "PortraitBox", default(AvChamfer)); portraitBox.Radius = 0f; portraitBox.Stroke = 0f; portrait = AvLay.Solid(Rect, "Portrait", Color.white); portrait.preserveAspect = true;
        art = AvVector.Create(Rect, "Art", 160); callsign = WingInk.Label(Rect, "Callsign", AvTextRole.Head); name = WingInk.Label(Rect, "Name", AvTextRole.ProseSmall);
        rankLine = WingInk.Label(Rect, "RankLine", AvTextRole.ProseSmall); xpBar = SqdTone.MakeSegments(Rect, "XpBar", 10, 1.5f);
        for (int i = 0; i < ticks.Length; i++) ticks[i] = AvLay.Solid(Rect, "Tick" + i, Color.clear);
        for (int i = 0; i < letters.Length; i++) letters[i] = WingInk.Label(Rect, "Rank" + i, AvTextRole.Micro, TextAlignmentOptions.MidlineLeft, LadderLetters[i]);
        stats = WingInk.Label(Rect, "Stats", AvTextRole.DataSmall); radio = WingInk.Label(Rect, "Radio", AvTextRole.ProseSmall);
        ribbonCaption = WingInk.Label(Rect, "RibbonCaption", AvTextRole.Micro, TextAlignmentOptions.MidlineLeft);
        ribbonHit = AvLay.Solid(Rect, "RibbonHit", Color.clear); ribbonHit.raycastTarget = true; AvHelpTip.Attach(ribbonHit.gameObject, "");
        stamp = new WingBadge(Rect, 6f, true); Restyle();
    }

    public void SetPilot(WingPilot pilot)
    {
        int currentFaction = pilot != null && pilot.PortraitFaction >= 0 ? pilot.PortraitFaction : PortraitFactions.Local;
        if (portraitSet && ReferenceEquals(pilot, shown) && look == WingPilotRoster.LookVersion && faction == currentFaction) return;
        portraitSet = true; shown = pilot; look = WingPilotRoster.LookVersion; faction = currentFaction;
        portrait.sprite = PilotPortrait.For(pilot); portrait.enabled = portrait.sprite != null; AvBind.Color(portrait, pilot != null ? Color.white : Color.white.WithAlpha(0.3f));
    }

    public void Show(FileFace f)
    {
        face.Tab = f.Tab; face.Callsign = f.Callsign; face.Name = f.Name; face.RankLine = f.RankLine; face.Stats = f.Stats; face.Radio = f.Radio;
        face.Stamp = f.Stamp; face.Rail = f.Rail; face.RibbonHelp = f.RibbonHelp; face.Rank = f.Rank; face.Xp = f.Xp; face.Dim = f.Dim; face.RibbonCount = f.RibbonCount;
        Array.Copy(f.Rack, face.Rack, f.Rack.Length);
        AvBind.Text(tab, f.Tab); AvBind.Text(callsign, f.Callsign); AvBind.Text(name, f.Name); AvBind.Text(rankLine, f.RankLine); AvBind.Text(stats, f.Stats); AvBind.Text(radio, f.Radio);
        AvBind.Text(ribbonCaption, f.RibbonCount > 0 ? AvNum.Fixed(f.RibbonCount, 0) + (f.RibbonCount == 1 ? " RIBBON" : " RIBBONS") : "NO RIBBONS");
        AvHelpTip.Attach(ribbonHit.gameObject, f.RibbonHelp); stamp.Set(f.Stamp, f.Rail); stamp.SetShown(f.Stamp != WmcText.Unknown);
        Restyle(); Draw();
    }

    public override float Measure(float w) => H;

    public override void Place(AvSlot s)
    {
        base.Place(s); width = s.W; float rightW = s.W - TextX;
        AvBind.Place(tab.rectTransform, 0f, 0f, s.W, TabH); AvBind.Place(portraitBox.rectTransform, 0f, 22f, PortraitW, PortraitH); AvBind.Place(portrait.rectTransform, 1f, 23f, PortraitW - 2f, PortraitH - 2f);
        AvBind.Place(callsign.rectTransform, TextX, 20f, rightW - StampW - 8f, 20f); AvBind.Place(name.rectTransform, TextX, 40f, rightW - StampW - 8f, 16f);
        stamp.Place(s.W - StampW, 24f, StampW, StampH); AvBind.Place(rankLine.rectTransform, TextX + 22f, 58f, rightW - 22f, 16f); AvBind.Place(xpBar.rectTransform, TextX, 80f, rightW, 6f);
        for (int i = 0; i < ticks.Length; i++) AvBind.Place(ticks[i].rectTransform, TextX + rightW * PilotXp.Tick(i + 1), 78f, 1f, 10f);
        float cell = rightW / letters.Length;
        for (int i = 0; i < letters.Length; i++) AvBind.Place(letters[i].rectTransform, TextX + i * cell + 18f, 90f, cell - 18f, 16f);
        AvBind.Place(stats.rectTransform, TextX, 108f, rightW, 16f); AvBind.Place(radio.rectTransform, TextX, 124f, rightW, 16f);
        AvBind.Place(ribbonCaption.rectTransform, 0f, 124f, TextX - 6f, 16f); AvBind.Place(ribbonHit.rectTransform, 0f, 142f, s.W, H - 142f);
        Draw();
    }

    private void Draw()
    {
        AvQuadBuffer b = art.Buffer; b.Clear(); var ink = new WingInk(b, H);
        ink.Clip(PortraitW - 22f, 14f, AvStyleHost.FuiColor("ink-dim", AvTheme.Disabled)); float rightW = width - TextX;
        ink.Rank(TextX + 9f, 66f, 14f, face.Rank, WingRankColor.Of(face.Rank)); float cell = rightW / letters.Length;
        for (int i = 0; i < letters.Length; i++) ink.Rank(TextX + i * cell + 8f, 97f, 12f, (WingRank)i, i == (int)face.Rank ? WingRankColor.Of((WingRank)i) : AvInk.Dim);
        float x = TextX;
        for (int i = 0; i < face.RibbonCount; i++) { RibbonArt(face.Rack[i], out Color field, out Color stripe); ink.Ribbon(x, 146f, 24f, 11f, field, stripe); x += 27f; }
        if (face.RibbonCount == 0) ink.Rect(TextX, 151f, 24f, 1f, AvStyleHost.FuiColor("hairline", AvTheme.Hairline));
        art.Commit();
    }

    private static void RibbonArt(RibbonId id, out Color field, out Color stripe)
    {
        Color danger = WmcState.Color("danger"), info = WmcState.Color("info"), warn = WmcState.Color("warn"), live = WmcState.Color("live"), ink = AvInk.Ink, dark = AvStyleHost.FuiColor("surface-inert", AvTheme.SurfaceInert);
        switch (id)
        {
            case RibbonId.Kills5: field = danger; stripe = ink; break;
            case RibbonId.Kills10: field = danger; stripe = warn; break;
            case RibbonId.Sorties5: field = info; stripe = dark; break;
            case RibbonId.Sorties20: field = info; stripe = warn; break;
            case RibbonId.Wingman: field = live; stripe = ink; break;
            case RibbonId.Veteran: field = warn; stripe = dark; break;
            case RibbonId.Ace: field = live; stripe = warn; break;
            default: field = warn; stripe = danger; break;
        }
    }

    public override void Restyle()
    {
        AvBind.Color(tab, WmcState.Color("info"));
        portraitBox.SetBracket(3.5f, AvStyleHost.FuiColor("picked", AvTheme.Picked).WithAlpha(0.55f));
        portraitBox.Paint(AvStyleHost.FuiColor("inert", AvTheme.SurfaceInert), Color.clear);
        AvBind.Color(callsign, AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary)); AvBind.Color(name, AvInk.Dim); AvBind.Color(rankLine, AvInk.Dim); AvBind.Color(stats, AvInk.Ink); AvBind.Color(radio, AvInk.Dim); AvBind.Color(ribbonCaption, AvInk.Dim);
        SqdTone.SetBar(xpBar, float.IsNaN(face.Xp) ? 0f : face.Xp, face.Dim ? AvInk.Dim : AvStyleHost.FuiColor("friendly", AvTheme.Friendly), AvStyleHost.FuiColor("surface-inert", AvTheme.SurfaceInert));
        Color hairline = AvStyleHost.FuiColor("hairline", AvTheme.Hairline); foreach (Image t in ticks) AvBind.Color(t, hairline);
        for (int i = 0; i < letters.Length; i++) AvBind.Color(letters[i], i == (int)face.Rank ? WingRankColor.Of((WingRank)i) : AvInk.Dim);
        stamp.Restyle();
    }
}

internal sealed class IdCardFace { public string Callsign = "", Name = "", RankWord = "", Radio = "", Number = "", Bio = ""; public WingRank Rank; public Sprite Portrait; }

internal sealed class WingIdCard : AvPart
{
    private const float PadX = 10f, PortraitW = 72f, PortraitH = 96f, HeadH = 40f, FieldsX = 96f, KeyW = 62f, RowH = 16f, Pitch = 20f, InsigniaW = 28f, InsigniaH = 32f;
    private static readonly string[] Keys = { "CALLSIGN", "NAME", "RANK", "RADIO" };
    private readonly AvFrame frame, portraitBox; private readonly Image portrait; private readonly AvVector art; private readonly WingInsigniaImage mark;
    private readonly TMP_Text title, subtitle, number, bio; private readonly TMP_Text[] key = new TMP_Text[4], value = new TMP_Text[4];
    private readonly IdCardFace face = new IdCardFace(); private readonly int[] bars = new int[PersonnelFile.Bars]; private float width = 300f;

    public WingIdCard(RectTransform parent)
    {
        Rect = AvLay.Child(parent, "IdCard"); frame = AvFrame.Add(Rect, "Frame", default(AvChamfer)); frame.Radius = 0f; frame.Stroke = 0f; frame.Bracket = 0f; AvLay.Fill(frame.rectTransform);
        art = AvVector.Create(Rect, "Art", 200); mark = new WingInsigniaImage(Rect);
        title = WingInk.Label(Rect, "Title", AvTextRole.Label, text: SquadronWords.SquadronTitle);
        subtitle = WingInk.Label(Rect, "Subtitle", AvTextRole.Micro, text: "AIRCREW IDENTIFICATION · NOT TRANSFERABLE");
        number = WingInk.Label(Rect, "Number", AvTextRole.DataSmall, TextAlignmentOptions.MidlineRight);
        portraitBox = AvFrame.Add(Rect, "PortraitBox", default(AvChamfer)); portraitBox.Radius = 0f; portraitBox.Stroke = 0f; portrait = AvLay.Solid(Rect, "Portrait", Color.white); portrait.preserveAspect = true;
        for (int i = 0; i < 4; i++) { key[i] = WingInk.Label(Rect, "Key" + Keys[i], AvTextRole.Micro, text: Keys[i]); value[i] = WingInk.Label(Rect, "Value" + Keys[i], AvTextRole.Label); }
        bio = AvText.Make(Rect, "Bio", AvTextRole.ProseSmall, "", TextAlignmentOptions.TopLeft, true); Restyle();
    }

    public void Show(IdCardFace f)
    {
        bool bioMoved = !string.Equals(bio.text, f.Bio, StringComparison.Ordinal);
        face.Callsign = f.Callsign; face.Name = f.Name; face.Rank = f.Rank; face.RankWord = f.RankWord; face.Radio = f.Radio; face.Number = f.Number; face.Bio = f.Bio; face.Portrait = f.Portrait;
        AvBind.Text(number, f.Number); AvBind.Text(value[0], f.Callsign.Length > 0 ? "\"" + f.Callsign + "\"" : WmcText.Unknown);
        AvBind.Text(value[1], f.Name.Length > 0 ? f.Name.ToUpperInvariant() : WmcText.Unknown);
        AvBind.Text(value[2], f.RankWord); AvBind.Text(value[3], f.Radio); AvBind.Text(bio, f.Bio);
        portrait.sprite = f.Portrait; portrait.enabled = f.Portrait != null;
        PersonnelFile.Pattern(f.Callsign, f.Name, bars); Draw(); if (bioMoved) Changed();
    }

    private float BioW(float w) => w - 2f * PadX;
    private float BioHeight(float w) => bio.text.Length == 0 ? 0f : AvText.Height(bio, BioW(w)) + 4f;
    public override float Measure(float w) => HeadH + PortraitH + 16f + BioHeight(w) + 6f;

    public override void Place(AvSlot s)
    {
        base.Place(s); width = s.W;
        AvBind.Place(title.rectTransform, PadX + 40f, 6f, s.W - PadX - 40f - 96f, 16f); AvBind.Place(subtitle.rectTransform, PadX + 40f, 22f, s.W - PadX - 40f - 10f, 16f);
        AvBind.Place(number.rectTransform, s.W - PadX - 90f, 6f, 90f, 16f); mark.Place(PadX, 4f, InsigniaW, InsigniaH);
        float py = HeadH + 4f; AvBind.Place(portraitBox.rectTransform, PadX, py, PortraitW, PortraitH); AvBind.Place(portrait.rectTransform, PadX + 1f, py + 1f, PortraitW - 2f, PortraitH - 2f);
        float vw = s.W - FieldsX - PadX - KeyW;
        for (int i = 0; i < 4; i++) { float y = py + i * Pitch; AvBind.Place(key[i].rectTransform, FieldsX, y, KeyW, RowH); float dx = i == 2 ? 22f : 0f; AvBind.Place(value[i].rectTransform, FieldsX + KeyW + dx, y, vw - dx, RowH); }
        float by = py + PortraitH + 6f; AvBind.Place(bio.rectTransform, PadX, by, BioW(s.W), BioHeight(s.W) > 0f ? BioHeight(s.W) - 4f : 0f); Draw();
    }

    private void Draw()
    {
        AvQuadBuffer b = art.Buffer; b.Clear(); float h = Measure(width); var ink = new WingInk(b, h);
        if (!mark.Show()) ink.Insignia(PadX, 4f, InsigniaW, InsigniaH, AvStyleHost.FuiColor("frame", AvTheme.Frame), WmcState.Color("warn"));
        ink.Rect(PadX, HeadH - 2f, width - 2f * PadX, 1f, AvStyleHost.FuiColor("hairline", AvTheme.Hairline));
        float py = HeadH + 4f; ink.Rank(FieldsX + KeyW + 8f, py + 2 * Pitch + RowH * 0.5f, 14f, face.Rank, WingRankColor.Of(face.Rank));
        ink.Barcode(FieldsX, py + 4 * Pitch + 2f, 12f, bars, bars.Length, 1.6f, AvInk.Dim); art.Commit();
    }

    public override void Restyle()
    {
        Color picked = AvStyleHost.FuiColor("picked", AvTheme.Picked);
        frame.SetBracket(4f, picked.WithAlpha(0.55f));
        frame.SetLeftBar(2.5f, picked);
        frame.Paint(AvStyleHost.FuiColor("surface", AvTheme.Surface), Color.clear);
        Color carbonTint = Color.Lerp(new Color(0.76f, 0.85f, 0.94f, 1f), AvStyleHost.FuiColor("select", AvTheme.RailInfo), 0.35f).WithAlpha(0.08f);
        AvTextures.AttachBacking(Rect, "TexHeaderCarbon", AvTextures.HeaderCarbon, carbonTint, 42f, new Vector2(1.1f, 1f));
        frame.rectTransform.SetAsFirstSibling();
        portraitBox.SetBracket(3.5f, picked.WithAlpha(0.45f));
        portraitBox.Paint(AvStyleHost.FuiColor("inert", AvTheme.SurfaceInert), Color.clear);
        AvBind.Color(title, AvInk.Ink);
        Color dim = AvInk.Dim; AvBind.Color(subtitle, dim); AvBind.Color(number, dim); AvBind.Color(bio, dim);
        for (int i = 0; i < 4; i++) { AvBind.Color(key[i], dim); AvBind.Color(value[i], AvInk.Ink); }
        Draw();
    }
}

internal sealed class WingBadge
{
    private readonly RectTransform root; private readonly Image wash; private readonly AvFrame edge, inner; private readonly TMP_Text text;
    private readonly bool stampStyle;
    private string word, rail = "inert";

    public WingBadge(RectTransform parent, float degrees = 0f, bool innerBorder = false)
    {
        stampStyle = innerBorder;
        root = AvLay.Child(parent, innerBorder ? "Stamp" : "Badge");
        wash = AvLay.Solid(root, "Wash", Color.clear); AvLay.Fill(wash.rectTransform);
        edge = AvFrame.Add(root, "Edge", default(AvChamfer)); edge.Fill = false; AvLay.Fill(edge.rectTransform);
        if (innerBorder) { inner = AvFrame.Add(root, "Inner", default(AvChamfer)); inner.Fill = false; AvLay.Fill(inner.rectTransform, 3f); }
        text = WingInk.Label(root, "Word", innerBorder ? AvTextRole.Label : AvTextRole.Micro, TextAlignmentOptions.Center);
        AvLay.Fill(text.rectTransform, innerBorder ? 4f : 2f);
        if (degrees != 0f) root.localRotation = Quaternion.Euler(0f, 0f, degrees);
        Paint();
    }

    public void Place(float x, float y, float w, float h)
    {
        AvLay.Place(root, x, y, w, h);
        if (stampStyle) { root.pivot = new Vector2(0.5f, 0.5f); root.anchoredPosition = new Vector2(x + w * 0.5f, -(y + h * 0.5f)); }
    }

    public void Set(string newWord, string railClass) { if (string.Equals(newWord, word, StringComparison.Ordinal) && string.Equals(railClass, rail, StringComparison.Ordinal)) return; word = newWord; rail = railClass ?? "inert"; AvBind.Text(text, newWord); Paint(); }
    public void SetShown(bool on) => AvBind.Active(root, on);
    public void Restyle() => Paint();

    private void Paint()
    {
        Color c = WmcState.Color(rail); AvBind.Color(text, c); AvBind.Color(wash, c.WithAlpha(stampStyle ? 0.1f : 0.08f));
        edge.Paint(Color.clear, c.WithAlpha(stampStyle ? 0.9f : 0.7f));
        if (inner != null) inner.Paint(Color.clear, c.WithAlpha(0.45f));
    }
}

internal static class WingRankColor
{
    public static Color Of(WingRank r) => r == WingRank.Legend ? WmcState.Color("warn") : r == WingRank.Ace ? WmcState.Color("live") : r == WingRank.Veteran ? WmcState.Color("info") : r == WingRank.Wingman ? AvInk.Ink : AvInk.Dim;
}

internal sealed class WingPilotRow : AvPart
{
    public const float H = 28f; private const float PadX = 8f, TagW = 118f;
    private readonly AvRowChrome chrome; private readonly AvVector insignia; private readonly TMP_Text callsign, name, kills, sorties; private readonly WingBadge state;
    private bool hover, selected; private string railClass = "inert"; private WingRank rank; private float height = H;
    public WingPilot Pilot;

    public WingPilotRow(RectTransform parent, int index, Action<int> click)
    {
        Rect = AvLay.Child(parent, "PilotRow" + index); chrome = new AvRowChrome(Rect); chrome.Frame.Stroke = 0f; chrome.Frame.Bracket = 0f;
        AvHit hit = AvHit.On(chrome.Frame); hit.Hover = h => { hover = h; Restyle(); }; hit.Click = e => { if (e.button == PointerEventData.InputButton.Left) click(index); };
        AvHelpTip.Attach(chrome.Frame.gameObject, SquadronWords.RowTip); insignia = AvVector.Create(Rect, "Rank", 16);
        callsign = WingInk.Label(Rect, "Callsign", AvTextRole.Label); name = WingInk.Label(Rect, "Name", AvTextRole.ProseSmall);
        kills = WingInk.Label(Rect, "Kills", AvTextRole.DataSmall, TextAlignmentOptions.MidlineRight); sorties = WingInk.Label(Rect, "Sorties", AvTextRole.DataSmall, TextAlignmentOptions.MidlineRight);
        state = new WingBadge(Rect); Restyle();
    }

    public void SetIdentity(WingRank r, string callsignText, string nameText, int killCount, int sortieCount)
    { rank = r; AvBind.Text(callsign, callsignText); AvBind.Text(name, nameText); AvBind.Text(kills, AvNum.Fixed(killCount, 0)); AvBind.Text(sorties, AvNum.Fixed(sortieCount, 0)); DrawRank(); }

    public void SetState(string word, string railClassName) { state.Set(word, railClassName); if (railClass != railClassName) { railClass = railClassName; Restyle(); } }
    public void SetSelected(bool on) { if (selected != on) { selected = on; Restyle(); } }
    public override float Measure(float width) => H;

    public override void Place(AvSlot s)
    {
        base.Place(s); height = s.H; chrome.Place(s.H, railWidth: 3f);
        AvBind.Place(callsign.rectTransform, PadX + 30f, 0f, 108f, s.H); AvBind.Place(name.rectTransform, PadX + 142f, 0f, 118f, s.H);
        AvBind.Place(kills.rectTransform, PadX + 262f, 0f, 24f, s.H); AvBind.Place(sorties.rectTransform, PadX + 290f, 0f, 24f, s.H);
        state.Place(s.W - TagW - 6f, (s.H - 18f) * 0.5f, TagW, 18f); DrawRank();
    }

    private void DrawRank() { insignia.Buffer.Clear(); new WingInk(insignia.Buffer, height).Rank(PadX + 12f, height * 0.5f, 16f, rank, WingRankColor.Of(rank)); insignia.Commit(); }

    public override void Restyle()
    {
        Color s2 = AvStyleHost.FuiColor("surface", AvTheme.Surface), s3 = AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised);
        Color pickedColor = AvTheme.Picked;
        chrome.Frame.SetBracket(selected ? 3.5f : 0f, selected ? pickedColor.WithAlpha(0.75f) : Color.clear);
        chrome.PaintCustom(selected ? s3 : hover ? s2 : Color.clear, Color.clear, selected ? pickedColor : Color.clear);
        AvBind.Color(callsign, AvInk.Ink);
        AvBind.Color(name, AvInk.Dim); AvBind.Color(sorties, AvInk.Dim); AvBind.Color(kills, AvInk.Ink); state.Restyle(); DrawRank();
    }
}

internal sealed class WingPilotList : AvPart
{
    private const float Gap = 2f, HeadH = 16f, PadX = 8f;
    private readonly WingPilotRow[] rows; private readonly AvRow empty; private readonly TMP_Text[] heads = new TMP_Text[5];
    private int shown; private bool none;

    public WingPilotList(RectTransform parent, int perPage, Action<int> click)
    {
        Rect = AvLay.Child(parent, "PilotList"); string[] labels = { "CALLSIGN", "NAME", "K", "SRT", "STATUS" };
        for (int i = 0; i < heads.Length; i++) heads[i] = WingInk.Label(Rect, "Head" + labels[i], AvTextRole.Micro, i == 2 || i == 3 ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft, labels[i]);
        rows = new WingPilotRow[perPage]; for (int i = 0; i < perPage; i++) { rows[i] = new WingPilotRow(Rect, i, click); rows[i].Rect.gameObject.SetActive(false); }
        empty = new AvRow(Rect); empty.Set("", "", "", AvState.Inert); empty.Rect.gameObject.SetActive(false); Restyle();
    }

    public int Count => rows.Length;
    public WingPilotRow this[int i] => rows[i];

    public bool Show(int n, bool emptyCard, string text)
    {
        bool changed = n != shown || emptyCard != none; shown = emptyCard ? 0 : Mathf.Clamp(n, 0, rows.Length); none = emptyCard;
        for (int i = 0; i < rows.Length; i++) { bool on = i < shown; AvBind.Active(rows[i].Rect, on); if (!on) rows[i].Pilot = null; }
        foreach (TMP_Text h in heads) AvBind.Active(h, !none);
        AvBind.Active(empty.Rect, none);
        if (none) empty.Set(text, "", "", AvState.Inert); return changed;
    }

    public override float Measure(float width) => none ? empty.Measure(width) : Mathf.Max(0f, HeadH + shown * (WingPilotRow.H + Gap) - Gap);

    public override void Place(AvSlot s)
    {
        base.Place(s); if (none) { empty.Place(new AvSlot(0f, 0f, s.W, s.H)); return; }
        AvLay.Place(heads[0].rectTransform, PadX + 30f, 0f, 108f, HeadH); AvLay.Place(heads[1].rectTransform, PadX + 142f, 0f, 118f, HeadH);
        AvLay.Place(heads[2].rectTransform, PadX + 262f, 0f, 24f, HeadH); AvLay.Place(heads[3].rectTransform, PadX + 290f, 0f, 24f, HeadH);
        AvLay.Place(heads[4].rectTransform, s.W - 118f - 6f, 0f, 118f, HeadH);
        for (int i = 0; i < shown; i++) rows[i].Place(new AvSlot(0f, HeadH + i * (WingPilotRow.H + Gap), s.W, WingPilotRow.H));
    }

    public override void Restyle() { foreach (TMP_Text h in heads) h.color = AvInk.Dim; foreach (WingPilotRow r in rows) r.Restyle(); empty.Restyle(); }
}

internal sealed class WingRosterFoot : AvPart
{
    private const float ArrowW = 36f, PagerW = 210f, RecruitW = 116f;
    private readonly AvControl prev, next; private readonly TMP_Text label; private int page = -1, pages = -1; private bool enabled = true; private string why;
    public readonly AvControl Recruit, Studio;

    public WingRosterFoot(RectTransform parent, Action<int> turn, Action recruit, Action studio)
    {
        Rect = AvLay.Child(parent, "RosterFoot");
        prev = AvControl.Make(Rect, new AvControl.Spec("", () => turn(-1), AvButtonStyle.Quiet, AvIcon.ChevronLeft));
        next = AvControl.Make(Rect, new AvControl.Spec("", () => turn(1), AvButtonStyle.Quiet, AvIcon.ChevronRight));
        label = AvText.Make(Rect, "Pages", AvTextRole.DataSmall, "", TextAlignmentOptions.Center);
        Recruit = AvControl.Make(Rect, new AvControl.Spec("RECRUIT", recruit, AvButtonStyle.Default, AvIcon.Plus));
        Studio = AvControl.Make(Rect, new AvControl.Spec("STUDIO", studio, AvButtonStyle.Quiet, AvIcon.Pencil));
        Recruit.Help = SquadronWords.RecruitTip; Studio.Help = SquadronWords.StudioTip; Set(0, 1); Restyle();
    }

    public void Set(int newPage, int newPages) { if (newPage == page && newPages == pages) return; page = newPage; pages = newPages; AvText.Set(label, Pages.Label(page, pages)); Apply(); }
    public void SetEnabled(bool on, string reason) { if (on == enabled && reason == why) return; enabled = on; why = reason; Apply(); }
    private void Apply() { prev.Interactable = enabled && page > 0; next.Interactable = enabled && page < pages - 1; prev.Help = enabled ? "Previous page" : why; next.Help = enabled ? "Next page" : why; }
    public override float Measure(float width) => AvGridTokens.Row;

    public override void Place(AvSlot s)
    {
        base.Place(s); AvLay.Place(prev.Rect, 0f, 0f, ArrowW, s.H); AvLay.Place(label.rectTransform, ArrowW + 2f, 0f, PagerW - 2f * ArrowW - 4f, s.H);
        AvLay.Place(next.Rect, PagerW - ArrowW, 0f, ArrowW, s.H); AvLay.Place(Recruit.Rect, PagerW + 6f, 0f, RecruitW, s.H);
        float sx = PagerW + 6f + RecruitW + AvGridTokens.Gap; AvLay.Place(Studio.Rect, sx, 0f, Mathf.Max(60f, s.W - sx), s.H);
    }

    public override void Restyle() { label.color = AvInk.Dim; prev.Restyle(); next.Restyle(); Recruit.Restyle(); Studio.Restyle(); }
}

internal sealed class WingPerkCard : AvPart
{
    private const float PadX = 8f, PadY = 6f, MinH = 46f, IconW = 20f;
    private readonly AvRowChrome chrome; private readonly TMP_Text badge, title, line, mark;
    private bool locked, off; private string railClass = "inert";

    public WingPerkCard(RectTransform parent, int index)
    {
        Rect = AvLay.Child(parent, "Perk" + index); chrome = new AvRowChrome(Rect); chrome.Frame.Radius = 0f; chrome.Frame.Stroke = 0f; chrome.Frame.Bracket = 0f;
        chrome.Frame.raycastTarget = true; AvHelpTip.Attach(chrome.Frame.gameObject, "");
        badge = AvIcons.Make(Rect, AvIcon.Lock, 14f, AvInk.Dim);
        title = WingInk.Label(Rect, "Title", AvTextRole.Label); line = AvText.Make(Rect, "Line", AvTextRole.Micro, "", TextAlignmentOptions.TopLeft, true);
        mark = WingInk.Label(Rect, "Mark", AvTextRole.Micro); Restyle();
    }

    public bool Set(PerkCard card, bool off)
    {
        bool grew = !string.Equals(line.text, card.Line, StringComparison.Ordinal); AvBind.Text(title, card.Title); AvBind.Text(line, PerkCards.Badge(card.Line, 46));
        AvBind.Text(mark, off && card.Owned ? "PROGRESSION OFF" : ""); AvIcons.Set(badge, card.Locked ? AvIcon.Lock : AvIcon.Star, 14f);
        locked = card.Locked; this.off = off; railClass = card.Locked ? "inert" : off ? "warn" : "live";
        AvHelpTip.Attach(chrome.Frame.gameObject, card.Tip); Restyle(); return grew;
    }

    private float TextW(float width) => width - PadX - IconW - 6f;

    public override float Measure(float width) =>
        Mathf.Max(MinH, PadY + 16f + (line.text.Length > 0 ? AvText.Height(line, TextW(width)) + 1f : 0f) + (mark.text.Length > 0 ? 16f : 0f) + PadY);

    public override void Place(AvSlot s)
    {
        base.Place(s); float w = TextW(s.W), y = PadY - 2f; chrome.Place(s.H, railWidth: 3f);
        AvBind.Place(badge.rectTransform, PadX, PadY - 1f, 16f, 16f); AvBind.Place(title.rectTransform, PadX + IconW, y, w, 16f); y += 16f;
        if (line.text.Length > 0) { float lh = AvText.Height(line, w); AvBind.Place(line.rectTransform, PadX + IconW, y, w, lh); y += lh + 1f; }
        AvBind.Place(mark.rectTransform, PadX + IconW, y, w, 16f);
    }

    public override void Restyle()
    {
        Color railColor = WmcState.Color(railClass);
        chrome.Frame.SetBracket(3.5f, railColor.WithAlpha(0.45f));
        chrome.PaintCustom(AvStyleHost.FuiColor("surface", AvTheme.Surface), Color.clear, railColor);
        AvBind.Color(badge, locked ? AvInk.Dim : off ? WmcState.Color("warn") : WmcState.Color("live"));
        AvBind.Color(title, locked ? AvInk.Dim : AvInk.Ink); AvBind.Color(line, AvInk.Dim); AvBind.Color(mark, WmcState.Color("warn"));
    }
}

internal sealed class WingAssignLine : AvPart
{
    private const float PadX = 8f, KeyW = 70f, MinH = 30f;
    private readonly AvFrame frame; private readonly Image rail, icon; private readonly TMP_Text key, name, slot; private string railClass = "inert";

    public WingAssignLine(RectTransform parent)
    {
        Rect = AvLay.Child(parent, "AssignLine"); frame = AvFrame.Add(Rect, "Frame", default(AvChamfer)); frame.Radius = 0f; frame.Stroke = 0f; frame.Bracket = 0f; AvLay.Fill(frame.rectTransform);
        rail = AvLay.Solid(Rect, "Rail", Color.clear);
        icon = AvLay.Solid(Rect, "Icon", Color.white); icon.preserveAspect = true; icon.enabled = false;
        key = WingInk.Label(Rect, "Key", AvTextRole.Micro, text: "ASSIGNED"); name = WingInk.Label(Rect, "Name", AvTextRole.Label);
        slot = AvText.Make(Rect, "Slot", AvTextRole.ProseSmall, "", TextAlignmentOptions.TopLeft, true); Restyle();
    }

    public bool SetText(string nameText, string slotText) { bool grew = !string.Equals(slot.text, slotText, StringComparison.Ordinal); AvBind.Text(name, nameText); AvBind.Text(slot, slotText); return grew; }
    public void SetRail(string railClassName) { if (railClass != railClassName) { railClass = railClassName; AvBind.Color(rail, WmcState.Color(railClass)); } }
    public void SetIcon(Sprite sprite) { icon.sprite = sprite; icon.enabled = sprite != null; }
    private float TextW(float width) => width - PadX - KeyW - 6f;
    public override float Measure(float width) => Mathf.Max(MinH, 6f + 15f + AvText.Height(slot, TextW(width)) + 6f);

    public override void Place(AvSlot s)
    {
        base.Place(s); float w = TextW(s.W); AvBind.Place(rail.rectTransform, 0f, 0f, 3f, s.H);
        AvBind.Place(key.rectTransform, PadX, 5f, KeyW, 16f); AvBind.Place(icon.rectTransform, PadX, 20f, 22f, 22f);
        AvBind.Place(name.rectTransform, PadX + KeyW, 4f, w, 16f); AvBind.Place(slot.rectTransform, PadX + KeyW, 20f, w, AvText.Height(slot, w));
    }

    public override void Restyle()
    {
        Color railColor = WmcState.Color(railClass);
        frame.SetBracket(3.5f, railColor.WithAlpha(0.50f));
        frame.Paint(AvStyleHost.FuiColor("surface", AvTheme.Surface), Color.clear); AvBind.Color(rail, railColor); AvBind.Color(key, WmcState.Color("info")); AvBind.Color(name, AvInk.Ink); AvBind.Color(slot, AvInk.Dim);
    }
}
