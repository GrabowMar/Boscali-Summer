using System;
using System.Globalization;
using Cysharp.Threading.Tasks;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation.MapUi;

namespace BoscaliSummer.Features.Command.Runtime;

internal sealed class StrViewHub : MonoBehaviour, ISceneService, IStrHub
{
    private const float TickSeconds = 0.25f, ReplanWindowSeconds = 4f, NoticeSeconds = 6f;

    private CommandSettings settings;
    private StrUiState ui;
    private StrFeeds feeds;
    private float nextTick;
    private string lastFaction = "";
    private string lastSortieAnswer = "";

    internal static StrViewHub Active { get; private set; }

    public StrViewModel Current { get; private set; } = new StrViewModel();
    public int Revision => Current.Revision;

    public StrUiState Ui => ui;

    public bool CanStartMapPick()
    {
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        return DynamicMap.mapMaximized && map != null && map.mapBackground != null &&
            !MapUiPointer.OverControls() && MapUiPointer.Contains(map.mapBackground.rectTransform, Input.mousePosition);
    }

    public bool TryFinishMapPick(bool primary, out float worldX, out float worldZ)
    {
        worldX = worldZ = 0f;
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (!DynamicMap.mapMaximized || map == null || map.mapBackground == null || MapUiPointer.OverControls() ||
            (primary && MfdMapInteractions.BlockIconClick()) || !map.TryGetCursorCoordinates(out GlobalPosition point)) return false;
        worldX = point.x;
        worldZ = point.z;
        return true;
    }

    internal StrOrdinals Platforms { get; } = new StrOrdinals("P");
    internal StrOrdinals SortieNumbers { get; } = new StrOrdinals("S");

    internal float WaitingSince = -1f, NextSlowAt;
    internal int KnownAirDefence = -1;
    internal readonly StrPostIn[] PostBuffer = new StrPostIn[StrViewModel.MaxPosts];
    internal readonly StrOfficerIn[] OfficerBuffer = new StrOfficerIn[2 * StrViewModel.MaxOfficers];
    internal AirDefenceRing[] Rings;

    internal readonly StrConvoyIn[] ConvoyBuffer = new StrConvoyIn[StrViewModel.MaxConvoys];
    internal readonly float[] ConvoyReadyAt = new float[StrViewModel.MaxConvoys];
    internal int ConvoyCount;
    internal float DonateReadyAt = float.NaN;
    private const float DonateCooldownSeconds = 60f;
    private int supplyCursor, supplyEpoch;

    public StrViewHub()
    {
        ForgetSupply();
    }

    private void ForgetSupply()
    {
        supplyEpoch++;
        supplyCursor = ConvoyCount = 0;
        DonateReadyAt = float.NaN;
        for (int i = 0; i < ConvoyReadyAt.Length; i++) { ConvoyReadyAt[i] = float.NaN; ConvoyBuffer[i] = default; }
    }

    internal void AskSupply(Player player, int count)
    {
        int slot = supplyCursor++ % (count + 1);
        AskSupplyAsync(player, slot < count ? slot : -1, supplyEpoch).Forget();
    }

    private async UniTaskVoid AskSupplyAsync(Player player, int slot, int epoch)
    {
        float left;
        try { left = slot < 0 ? await player.CmdGetDelayContribute() : await player.CmdGetDelaySpawnConvoy((byte)slot); }
        catch (Exception ex) { ModLog.WarnOnce("Command.AskSupply", ex); return; }
        if (this == null || epoch != supplyEpoch || !float.IsFinite(left)) return;
        float at = Time.unscaledTime + Mathf.Max(0f, left);
        if (slot < 0) DonateReadyAt = at;
        else ConvoyReadyAt[slot] = at;
    }

    internal void NoteBought(int index, float coolDown)
    {
        if (index >= 0 && index < ConvoyReadyAt.Length) ConvoyReadyAt[index] = Time.unscaledTime + Mathf.Max(0f, coolDown);
    }

    internal void NoteDonated() => DonateReadyAt = Time.unscaledTime + DonateCooldownSeconds;

    internal void Configure(CommandSettings commandSettings)
    {
        settings = commandSettings;
        LayersFromSettings();
    }

    private void OnEnable() => Active = this;

    private void OnDisable()
    {
        ResetForScene();
        if (Active == this) Active = null;
    }

    private void OnDestroy() => OnDisable();

    public void ResetForScene()
    {
        Platforms.Reset();
        SortieNumbers.Reset();
        Current = new StrViewModel();
        ui = default;
        LayersFromSettings();
        feeds = default;
        WaitingSince = -1f; NextSlowAt = 0f; KnownAirDefence = -1;
        ForgetSupply();
        nextTick = 0f; lastFaction = ""; lastSortieAnswer = "";
    }

    private void LayersFromSettings()
    {
        ui.ShowFronts = settings == null || settings.StrOverlayFronts.Value;
        ui.ShowOperation = settings == null || settings.StrOverlayOperation.Value;
        ui.ShowSorties = settings == null || settings.StrOverlaySorties.Value;
    }

    private void Update()
    {
        if (!MissionProfile.AllowsModule("strategic-command")) return;
        if (!DynamicMap.mapMaximized || Time.unscaledTime < nextTick) return;
        nextTick = Time.unscaledTime + TickSeconds;
        TickNow();
    }

    internal void TickNow()
    {
        if (settings != null && !MissionProfile.AllowsModule("strategic-command")) return;
        float now = Time.unscaledTime;
        StrFeedsReader.Read(ref feeds, this, now);
        NoteFaction(feeds.FactionCode);

        StrViewBuilder.Build(Current, in feeds, in ui, Platforms, SortieNumbers, now);
        if (!Current.SelectionVanished) return;

        ui.Selected = Current.SelectedId;
        ui.Hover = Current.HoverId;
        StrViewBuilder.Build(Current, in feeds, in ui, Platforms, SortieNumbers, now);
    }

    private void NoteFaction(string faction)
    {
        if (string.IsNullOrEmpty(faction)) return;
        if (lastFaction.Length > 0 && !string.Equals(lastFaction, faction, StringComparison.Ordinal))
        {
            Platforms.Reset();
            SortieNumbers.Reset();
            ui.Selected = ui.Hover = StrItemId.None;
        }
        lastFaction = faction;
    }

    internal void NoteSortieAnswer(string answer, float now)
    {
        if (string.IsNullOrEmpty(answer) || string.Equals(answer, lastSortieAnswer, StringComparison.Ordinal)) return;
        lastSortieAnswer = answer;
        ui.Notice = answer;
        ui.NoticeUntil = now + NoticeSeconds;
    }

    public void Select(StrItemId id, bool focusMap)
    {
        ui.Selected = id;
        if (focusMap && StrAnchors.TryGet(Current, id, out float x, out float z)) MapFocus.To(x, z, true);
        TickNow();
    }

    public void Hover(StrItemId id)
    {
        ui.Hover = id;
        TickNow();
    }

    public void Unhover(StrItemId id)
    {
        if (ui.Hover != id) return;
        ui.Hover = StrItemId.None;
        TickNow();
    }

    public void ClearSelection()
    {
        ui.Selected = StrItemId.None;
        TickNow();
    }

    public StrAct Run(StrActionKind kind, StrItemId id, int arg = 0)
    {
        if (settings != null && !MissionProfile.AllowsModule("strategic-command"))
            return new StrAct(StrWhy.Forbidden, "STR IS SWITCHED OFF FOR THIS MISSION");
        StrAct act = RunAction(kind, id, arg, Time.unscaledTime);
        TickNow();
        return act;
    }

    public void SetLayer(StrLayers layer, bool on)
    {
        if ((layer & StrLayers.Fronts) != 0) { ui.ShowFronts = on; if (settings != null) settings.StrOverlayFronts.Value = on; }
        if ((layer & StrLayers.Operation) != 0) { ui.ShowOperation = on; if (settings != null) settings.StrOverlayOperation.Value = on; }
        if ((layer & StrLayers.Sorties) != 0) { ui.ShowSorties = on; if (settings != null) settings.StrOverlaySorties.Value = on; }
        TickNow();
    }

    private StrAct RunAction(StrActionKind kind, StrItemId id, int arg, float now)
    {
        StrAct gate = StrGate.Check(Current, kind, id, arg);
        if (!gate.Allowed)
        {
            if (kind == StrActionKind.Replan) ui.ReplanArmedUntil = 0f;
            return gate;
        }

        switch (kind)
        {
            case StrActionKind.Pick:
            {
                StrProposalRow p = StrGate.Proposal(Current, id);
                return TheaterState.War != null && TheaterState.War.RequestPick(p.ProposalId, p.Revision)
                    ? Sent("ORDER SENT")
                    : Declined();
            }
            case StrActionKind.Replan:
            {
                if (!float.IsFinite(now)) return Declined();
                if (!(now < ui.ReplanArmedUntil))
                {
                    ui.ReplanArmedUntil = now + ReplanWindowSeconds;
                    return new StrAct(StrWhy.None, "PRESS AGAIN TO CALL OFF");
                }
                ui.ReplanArmedUntil = 0f;
                return TheaterState.War != null && TheaterState.War.RequestCancel(Current.Effort.OperationId, Current.Effort.Revision)
                    ? Sent("OPERATION CALLED OFF")
                    : Declined();
            }
            case StrActionKind.Posture:
                if (arg < 0 || arg > (int)TheaterWarPosture.Bold) return new StrAct(StrWhy.NoBoard, "NOT A POSTURE");
                return TheaterState.War != null && TheaterState.War.RequestPosture((TheaterWarPosture)arg)
                    ? Sent("ORDER SENT")
                    : Declined();
            case StrActionKind.Accept:
                if (SecondaryObjectivesState.Available) SecondaryObjectivesState.RequestAccept(StrGate.Sortie(Current, id).ContractId);
                return Noted(StrWhy.None, "ACCEPT SENT" + StrWords.Dot + "THE HOST ANSWERS NEXT", now, true);
            case StrActionKind.BuyConvoy:
            {
                string name = StrGate.SupplyRow(Current, arg).Name;
                return BuyConvoy(arg)
                    ? Noted(StrWhy.None, "BOUGHT " + name + StrWords.Dot + "A DEPOT DELIVERS IT", now, true)
                    : new StrAct(StrWhy.NoBoard, "THE PURCHASE WAS NOT SENT" + StrWords.Dot + "TRY AGAIN");
            }
            case StrActionKind.Donate:
            {
                float amount = Current.Supply.Funds * arg / 100f;
                return Donate(amount)
                    ? Noted(StrWhy.None, "GAVE " + Math.Floor(amount).ToString("N0", CultureInfo.InvariantCulture) + " TO FUNDS", now, true)
                    : new StrAct(StrWhy.NoBoard, "THE DONATION WAS NOT SENT" + StrWords.Dot + "TRY AGAIN");
            }
            default:
                return gate;
        }
    }

    private bool BuyConvoy(int index)
    {
        if (!GameManager.GetLocalPlayer<Player>(out Player player) || player == null || player.HQ == null || player.HQ.faction == null ||
            !player.HQ.faction.TryGetConvoyGroup(index, out Faction.ConvoyGroup group)) return false;
        player.CmdPurchaseConvoy(index);
        NoteBought(index, group.coolDown);
        return true;
    }

    private bool Donate(float amount)
    {
        if (!(amount > 0f) || float.IsInfinity(amount) || !GameManager.GetLocalPlayer<Player>(out Player player) || player == null || player.HQ == null) return false;
        player.CmdDonateFactionFunds(Math.Min(amount, player.Allocation));
        NoteDonated();
        return true;
    }

    private static StrAct Sent(string text) => new StrAct(StrWhy.None, text, true);

    private static StrAct Declined() => new StrAct(StrWhy.NoBoard, "THE STAFF DID NOT TAKE THE ORDER" + StrWords.Dot + "TRY AGAIN");

    private StrAct Noted(StrWhy why, string text, float now, bool sent)
    {
        ui.Notice = text;
        ui.NoticeUntil = now + NoticeSeconds;
        return new StrAct(why, text, sent);
    }
}
