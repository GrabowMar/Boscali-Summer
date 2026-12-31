using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Support.Domain;
using BoscaliSummer.Features.Support.Runtime;
using NuclearOption.MissionEditorScripts;
using UnityEngine;

namespace BoscaliSummer.Features.Support.Presentation;

/// <summary>
/// OPS from the cockpit on one key. A tap shows the best mission for the selected target, the markpoint or the tracked
/// contract, the next tap the one after it, and holding the key sends what is shown. The radio offers the same missions.
/// </summary>
internal sealed class OpsCallKey : MonoBehaviour, ISceneService
{
    // An offer lasts longer than its line on the HUD, so holding the key always sends what is still written there.
    private const float HoldSeconds = 0.6f, OfferSeconds = 9f, RadioSeconds = 25f;

    private struct Aim
    {
        public OpsAim Kind;
        public float X, Z;
        public int UnitId;
        public string Name;
    }

    private readonly List<OpsQuote> quotes = new List<OpsQuote>(5), radioQuotes = new List<OpsQuote>(5);
    private ConfigEntry<KeyCode> key;
    private KeyCode cachedKey;
    private Aim aim, radioAim;
    private OpsQuote radioQuote;
    private int shown;
    private float downAt = float.NaN, offerUntil, radioUntil;
    private bool opened, radioArmed;
    private string radioLabel;

    public void Configure(ConfigEntry<KeyCode> callKey)
    {
        if (key != null) key.SettingChanged -= OnKeyChanged;
        key = callKey;
        cachedKey = key != null ? key.Value : KeyCode.None;
        if (key != null) key.SettingChanged += OnKeyChanged;
    }

    private void OnKeyChanged(object sender, EventArgs e) => cachedKey = key != null ? key.Value : KeyCode.None;

    private void OnDestroy()
    {
        if (key != null) key.SettingChanged -= OnKeyChanged;
    }

    internal ISupportFrontPort CreatePort() => new SupportFrontPortAdapter(this);

    private sealed class SupportFrontPortAdapter : ISupportFrontPort
    {
        private readonly OpsCallKey owner;

        public SupportFrontPortAdapter(OpsCallKey owner) => this.owner = owner;

        public int PerkCount => owner != null ? owner.RadioCount() : 0;
        public string PerkLabel(int index) => owner != null ? owner.radioLabel : null;
        public bool PerkArmed(int index) => owner != null && owner.radioArmed;
        public int PerkCooldown(int index) => 0;
        public bool PerkPress(int index) => owner != null && owner.RadioPress();
    }

    public void ResetForScene()
    {
        downAt = float.NaN;
        offerUntil = radioUntil = 0f;
        radioArmed = false;
    }

    internal void TickInput()
    {
        KeyCode code = cachedKey;
        if (code == KeyCode.None) return;
        if (Input.GetKeyDown(code)) Press();
        else if (float.IsNaN(downAt)) return;
        else if (!Input.GetKey(code)) Release();
        else if (Time.unscaledTime - downAt >= HoldSeconds) Send();
    }

    private void Press()
    {
        if (GameplayUI.GameIsPaused || InputFieldChecker.InsideInputField || MapTool.Typing()) return;
        if (OpsService.Active == null || !WarState.Available || !MissionProfile.AllowsModule("support") || !TryAircraft(out Aircraft me)) return;
        if (!TryTarget(me, out Aim at) && !TryPlace(out at))
        {
            Report("OPS · SELECT A SURFACE TARGET, A MARKPOINT OR A CONTRACT", AvUiCue.Caution);
            return;
        }
        // Another target starts over at its best mission. The same one keeps what is on the screen.
        opened = Time.unscaledTime > offerUntil || at.Kind != aim.Kind || at.UnitId != aim.UnitId ||
            at.UnitId == 0 && (at.X != aim.X || at.Z != aim.Z);
        aim = at;
        OpsService.Active.Quote(OpsCall.Missions(aim.Kind), aim.X, aim.Z, quotes);
        if (quotes.Count == 0) return;
        if (opened) shown = OpsCall.Next(quotes, -1);
        downAt = Time.unscaledTime;
        Show();
    }

    private void Release()
    {
        downAt = float.NaN;
        if (opened) return;
        int next = OpsCall.Next(quotes, shown);
        if (next == shown) return;
        shown = next;
        Show();
    }

    private void Show()
    {
        if ((uint)shown >= (uint)quotes.Count) return;
        offerUntil = Time.unscaledTime + OfferSeconds;
        OpsQuote q = quotes[shown];
        // The key, the mission and its price first: the game's own line is cut after 27 characters.
        Report(q.Ready
            ? "HOLD " + cachedKey.ToString().ToUpperInvariant() + " · " + q.Label + " · " + OpsEconomy.FormatOp(q.Cost) + " · " + aim.Name.ToUpperInvariant()
            : "OPS · " + q.Label + " · " + q.Reason.ToUpperInvariant(), q.Ready ? AvUiCue.Navigate : AvUiCue.Caution);
    }

    private void Send()
    {
        downAt = float.NaN;
        offerUntil = 0f;
        if ((uint)shown < (uint)quotes.Count && quotes[shown].Ready) Send(aim, quotes[shown]);
    }

    private static bool Send(in Aim at, in OpsQuote quote)
    {
        if (OpsService.Active == null) return false;
        WarOpsResult result = OpsService.Active.RequestAction(WarState.LocalSide, quote.Action, 0, 0, at.UnitId, at.X, at.Z, 0);
        Report("OPS · " + (result.Accepted ? quote.Label + (GameAccess.IsServer() ? " CALLED" : " REQUESTED") : result.CausalSentence.ToUpperInvariant()),
            result.Accepted ? AvUiCue.Confirm : AvUiCue.Caution);
        return result.Accepted;
    }

    private static void Report(string text, AvUiCue cue)
    {
        OpsService.Answer(cue == AvUiCue.Caution ? HudTone.Caution : HudTone.Info, text);
        AvUiSound.Play(cue);
    }

    // ---------------------------------------------------------------- aim

    private static bool TryAircraft(out Aircraft me) =>
        GameManager.GetLocalAircraft(out me) && me != null && !me.disabled && me.NetworkHQ != null;

    /// <summary>The newest selected enemy on the ground or at sea, where the side's picture has it.</summary>
    private static bool TryTarget(Aircraft me, out Aim at)
    {
        at = default;
        List<Unit> targets = me.weaponManager != null ? me.weaponManager.GetTargetList() : null;
        for (int i = 0; targets != null && i < targets.Count; i++)
        {
            Unit u = targets[i];
            if (u == null || u.disabled || u is Aircraft || u is Missile || u is PilotDismounted ||
                u.NetworkHQ == null || u.NetworkHQ == me.NetworkHQ || !me.NetworkHQ.TryGetKnownPosition(u, out GlobalPosition p)) continue;
            at = new Aim
            {
                Kind = KindOf(u),
                X = p.x, Z = p.z, UnitId = (int)u.persistentID.Id, Name = string.IsNullOrEmpty(u.unitName) ? "TARGET" : u.unitName,
            };
            return true;
        }
        return false;
    }

    private static OpsAim KindOf(Unit u)
    {
        VehicleType? type = u.definition is VehicleDefinition d ? d.vehicleType : (VehicleType?)null;
        bool radar = u.radar != null || type == VehicleType.R_SAM || type == VehicleType.RDR;
        if (u is Ship) return radar ? OpsAim.RadarShip : OpsAim.Ship;
        if (radar) return OpsAim.Radar;
        return type == VehicleType.IR_SAM || type == VehicleType.AAA ? OpsAim.AirDefence : u is Building ? OpsAim.Structure : OpsAim.Vehicle;
    }

    private static bool TryPlace(out Aim at)
    {
        at = default;
        if (CockpitState.Markpoint.Active)
        {
            GlobalPosition p = CockpitState.Markpoint.GlobalPos;
            at = new Aim { X = p.x, Z = p.z, Name = CockpitState.Markpoint.Label };
            return true;
        }
        IReadOnlyList<SecondaryObjectiveView> all = SecondaryObjectivesState.Objectives;
        for (int i = 0; i < all.Count; i++)
        {
            SecondaryObjectiveView o = all[i];
            // Escort and air cover contracts mark friends.
            if (o == null || o.Id != SecondaryObjectivesState.SelectedForHud || !o.IsActive || !o.HasMarker ||
                o.Tasking == null || o.Tasking.Family != ObjectiveFamily.Strike && o.Tasking.Family != ObjectiveFamily.Electronic) continue;
            at = new Aim { X = o.X, Z = o.Z, Name = string.IsNullOrEmpty(o.Target) ? "CONTRACT" : o.Target };
            return true;
        }
        return false;
    }

    // ---------------------------------------------------------------- radio offer

    /// <summary>One mission or none. It holds still long enough to be offered, armed and released, whatever is selected meanwhile.</summary>
    private int RadioCount()
    {
        if (Time.unscaledTime < radioUntil) return 1;
        radioArmed = false;
        if (OpsService.Active == null || !TryAircraft(out Aircraft me) || !TryTarget(me, out Aim at)) return 0;
        OpsService.Active.Quote(OpsCall.Missions(at.Kind), at.X, at.Z, radioQuotes);
        int best = OpsCall.Next(radioQuotes, -1);
        if ((uint)best >= (uint)radioQuotes.Count || !radioQuotes[best].Ready) return 0;
        radioAim = at;
        radioQuote = radioQuotes[best];
        radioLabel = radioQuote.Label + " on " + at.Name;
        radioUntil = Time.unscaledTime + RadioSeconds;
        return 1;
    }

    /// <summary>Arms the offer, then releases it. True when the host took it; a client hears that from the host.</summary>
    private bool RadioPress()
    {
        if (Time.unscaledTime >= radioUntil) return false;
        radioUntil = Time.unscaledTime + RadioSeconds;
        radioArmed = !radioArmed;
        if (radioArmed) return false;
        radioUntil = 0f;
        return Send(radioAim, radioQuote) && GameAccess.IsServer();
    }
}
