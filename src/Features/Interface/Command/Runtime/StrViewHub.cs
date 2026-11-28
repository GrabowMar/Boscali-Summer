using System;
using Cysharp.Threading.Tasks;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Command.Configuration;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation.MapUi;

namespace BoscaliSummer.Features.Command.Runtime
{
    internal sealed class StrViewHub : MonoBehaviour, ISceneService, IStrHub
    {
        private const float TickSeconds = 0.25f;

        private CommandSettings settings;
        private StrUiState ui;
        private StrFeeds feeds;
        private readonly StrVerbs verbs;
        private float nextTick;
        private string lastFaction = "";
        private string lastSortieAnswer = "";

        internal static StrViewHub Active { get; private set; }

        public StrViewModel Current { get; private set; } = new StrViewModel();
        public int Revision => Current.Revision;

        public StrUiState Ui => ui;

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
            verbs = new StrVerbs(this);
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
            catch (Exception) { return; }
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
            ui.NoticeUntil = now + StrActions.NoticeSeconds;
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
            StrAct act = StrActions.Run(kind, id, arg, Current, verbs, ref ui, Time.unscaledTime);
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
    }
}
