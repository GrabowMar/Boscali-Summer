using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;

namespace BoscaliSummer.Features.Cockpit.Runtime;

/// <summary>Turns changes in the HUD's data into one line each: a lock, a launch, a hit, an empty rack.</summary>
internal sealed class BoardCalls
{
    public delegate void Speaker(ScopePage page, string channel, HudTone tone, string text, string detail);

    private const int Shots = ShotLedger.Capacity, Wingmen = 8;
    private const float WingHitHoldS = 8f;
    private static readonly char[] Scratch = new char[24];

    private readonly Speaker say;
    private readonly HashSet<int> missiles = new HashSet<int>(), defeated = new HashSet<int>(), gone = new HashSet<int>(), away = new HashSet<int>(), active = new HashSet<int>(), close = new HashSet<int>();
    private readonly Dictionary<int, float> lockSaid = new Dictionary<int, float>(8), spikeSaid = new Dictionary<int, float>(8);
    private readonly string[] cmLoaded = new string[HudCm.MaxStations];
    private readonly ShotState[] results = new ShotState[Shots];
    private readonly int[] wingNumber = new int[Wingmen];
    private readonly WingState[] wingState = new WingState[Wingmen];
    private readonly bool[] wingDamaged = new bool[Wingmen];
    private readonly float[] wingHitAt = new float[Wingmen];

    private float now;
    private AvUnits units;
    private bool systemsPrimed, wingPrimed, approachPrimed, dockPrimed, objectivePrimed;
    private DamageState damage;
    private bool bingo, joker, wingEngaged, announced, speedOff, pathOff, tooFast, offCentre, inEnvelope;
    private ArmsState arms;
    private float ackId = float.NaN;
    private ApproachStage stage;
    private DockPhase dockPhase;

    /// <summary>What to do about the nearest missile. The banner and the marked countermeasure both follow it, so they never disagree.</summary>
    public ThreatCue Cue { get; private set; }

    /// <summary>Seeker kinds whose countermeasure should go out now.</summary>
    public byte CallMask { get; private set; }

    /// <summary>True when that countermeasure is already the selected one.</summary>
    public bool CallReady { get; private set; }

    public BoardCalls(Speaker say) => this.say = say;

    public void Read(float time, AvUnits u, bool scopes)
    {
        now = time;
        units = u;
        Threats();
        Systems();
        if (!scopes) { Forget(); return; }
        OwnShots();
        Wing();
        Strikes();
        Approach();
        Dock();
        Objective();
    }

    /// <summary>True for a while after this wingman was hit.</summary>
    public bool WingHit(int member) => (uint)member < Wingmen && wingDamaged[member] && now - wingHitAt[member] < WingHitHoldS;

    private void Forget() => wingPrimed = approachPrimed = dockPrimed = objectivePrimed = announced = false;

    private void Threats()
    {
        Cue = ThreatCue.Clear;
        CallMask = 0;
        CallReady = false;
        if (!ScopeBus.TryRead(out ThreatScope d))
        {
            missiles.Clear(); defeated.Clear(); lockSaid.Clear(); spikeSaid.Clear();
            return;
        }

        gone.Clear();
        gone.UnionWith(missiles);
        bool recent = false, locked = false, spiked = false;
        for (int i = 0; i < d.MissileCount; i++)
        {
            ThreatMissile m = d.Missiles[i];
            recent |= !m.Live && m.DefeatedS < 2.4f;
            gone.Remove(m.Number);
            if (missiles.Add(m.Number) && m.Live)
            {
                string word = string.IsNullOrEmpty(m.Seeker) ? "MISSILE" : m.Seeker.ToUpperInvariant() + " MISSILE";
                string advice = m.Class == ThreatSeeker.Ir ? MfdStrings.Scope.Flares : m.Class == ThreatSeeker.Radar ? MfdStrings.Scope.BeamAndChaff : null;
                say(ScopePage.Threat, "missile", HudTone.Warning, word + " INBOUND" + (float.IsNaN(m.TtiS) ? "" : " " + (int)Math.Ceiling(m.TtiS) + "S"), advice);
            }
            if (!m.Live && defeated.Add(m.Number))
                say(ScopePage.Threat, "missile", HudTone.Info, "M" + m.Number + " DEFEATED", null);
        }
        foreach (int number in gone) { missiles.Remove(number); defeated.Remove(number); }

        for (int i = 0; i < d.EmitterCount; i++)
        {
            ThreatEmitter e = d.Emitters[i];
            locked |= e.Lock;
            spiked |= !e.Lock;
            if (!e.Held && New(e.Lock ? lockSaid : spikeSaid, e.Id, now - e.AgeS))
                say(ScopePage.Threat, "rwr", e.Lock ? HudTone.Warning : HudTone.Caution, (string.IsNullOrEmpty(e.Name) ? "RADAR" : e.Name) + (e.Lock ? " LOCK" : " SPIKE"), ThreatMath.RangeDetail(e.RangeM, units));
        }

        int near = ThreatMath.Nearest(d.Missiles, d.MissileCount);
        ThreatMissile first = near >= 0 ? d.Missiles[near] : default;
        Cue = ThreatMath.Cue(near >= 0, first, recent, locked, spiked);
        byte mask = Cue == ThreatCue.Flare ? HudCm.IrMask : Cue == ThreatCue.Chaff ? HudCm.RadarMask : (byte)0;
        for (int i = 0; mask != 0 && i < d.CmCount; i++)
        {
            if (d.Cm[i].Chargeable || d.Cm[i].Ammo <= 0 || (d.Cm[i].Mask & mask) == 0) continue;
            CallMask = mask;
            CallReady |= d.Cm[i].Selected;
        }
        // With none left only the turn helps, and only against radar.
        if (mask != 0 && CallMask == 0) Cue = first.Class == ThreatSeeker.Radar ? ThreatCue.Beam : ThreatCue.Inbound;
    }

    private static bool New(Dictionary<int, float> said, int id, float since)
    {
        if (said.TryGetValue(id, out float was) && Math.Abs(was - since) < 0.5f) return false;
        if (said.Count > 32) said.Clear();
        said[id] = since;
        return true;
    }

    private void OwnShots()
    {
        if (!ScopeBus.TryRead(out ShotScope d))
        {
            away.Clear(); active.Clear();
            Array.Clear(results, 0, results.Length);
            return;
        }
        for (int i = 0; i < d.MissileCount; i++)
        {
            ShotMissile m = d.Missiles[i];
            string target = (uint)m.Target < (uint)d.TargetCount ? d.Targets[m.Target].Name : null;
            if (away.Add(m.Id)) say(ScopePage.Shot, "shot", HudTone.Info, (m.Kind == ShotKind.Bomb ? "RELEASE " : "AWAY ") + m.Full, target);
            if (m.Pitbull && m.Arh && active.Add(m.Id) && m.PitbullS < 2f) say(ScopePage.Shot, "shot", HudTone.Info, "PITBULL. " + m.Short + " ACTIVE", target);
        }
        for (int k = 0; k < d.CellCount && k < results.Length; k++)
        {
            ShotCell c = d.Cells[k];
            if (c.AgeS < 1f && results[k] != c.State && (c.State == ShotState.Hit || c.State == ShotState.Defeated))
                say(ScopePage.Shot, "shot", c.State == ShotState.Hit ? HudTone.Info : HudTone.Caution, c.Name + (c.State == ShotState.Hit ? " HIT" : " DEFEATED"), null);
            results[k] = c.State;
        }
    }

    private void Systems()
    {
        if (!ScopeBus.TryRead(out SystemsScope d) || !d.Fuel.Valid) { systemsPrimed = false; return; }
        DamageState c = d.Damage;
        if (systemsPrimed)
        {
            string home = HudCalls.Home(d.Fuel.Field, d.Fuel.FieldM, units);
            if (Rose(DamageFlags.Fire)) say(ScopePage.Systems, "fire", HudTone.Warning, Side(c.Fire) + " TANK FIRE", null);
            if (c.EnginesOut > damage.EnginesOut) say(ScopePage.Systems, "dmg", HudTone.Warning, "ENGINE FLAMEOUT", c.Engines > 1 ? c.Engines - c.EnginesOut + " OF " + c.Engines + " RUNNING" : null);
            if (Rose(DamageFlags.FuelLeak)) say(ScopePage.Systems, "dmg", HudTone.Caution, Side(c.Leak) + " TANK FUEL LEAK", null);
            if (d.Fuel.Bingo && !bingo) say(ScopePage.Systems, "fuel", HudTone.Caution, HudCalls.WithMinutes("BINGO", d.Fuel.EnduranceS), home);
            else if (d.Fuel.Joker && !joker && !d.Fuel.Bingo) say(ScopePage.Systems, "fuel", HudTone.Caution, "JOKER " + SystemsMath.Percent(d.Fuel.Level) + "%", null);
            if (arms == ArmsState.Armed && d.Arms == ArmsState.Empty) say(ScopePage.Systems, "arms", HudTone.Caution, "WINCHESTER - WEAPONS EMPTY", home);
            for (int i = 0; i < d.CmCount && i < cmLoaded.Length; i++)
                if (cmLoaded[i] != null && cmLoaded[i] == d.Cm[i].Tag && d.Cm[i].Ammo <= 0) say(ScopePage.Systems, "cm", HudTone.Caution, HudCalls.CountermeasureOut(cmLoaded[i]), null);
        }
        damage = c;
        bingo = d.Fuel.Bingo;
        joker = d.Fuel.Joker;
        arms = d.Arms;
        for (int i = 0; i < cmLoaded.Length; i++) cmLoaded[i] = i < d.CmCount && !d.Cm[i].Chargeable && d.Cm[i].Ammo > 0 ? d.Cm[i].Tag : null;
        systemsPrimed = true;

        bool Rose(DamageFlags flag) => (c.Flags & flag) != 0 && (damage.Flags & flag) == 0;
    }

    private static string Side(byte mask) =>
        (mask & (byte)ZoneSide.Left) != 0 ? MfdStrings.Scope.Left : (mask & (byte)ZoneSide.Right) != 0 ? MfdStrings.Scope.Right : MfdStrings.Scope.Centre;

    private void Wing()
    {
        if (!ScopeBus.TryRead(out WingBoardScope d) || d.Count <= 0) { wingPrimed = false; Array.Clear(wingDamaged, 0, Wingmen); return; }
        int n = Math.Min(d.Count, Wingmen);
        for (int i = 0; i < n; i++)
        {
            WingBoardMember m = d.Members[i];
            string who = m.Name ?? MfdStrings.Scope.Wingman;
            bool same = wingPrimed && wingNumber[i] == m.Number;
            if (same && m.Damaged && !wingDamaged[i])
            {
                say(ScopePage.Wing, "wing", HudTone.Warning, who + " HIT", m.HasHull ? "HULL " + (int)Math.Round(m.Hull * 100f) + "%" : null);
                wingHitAt[i] = now;
            }
            if (same && wingState[i] != m.State)
                switch (m.State)
                {
                    case WingState.Defend: say(ScopePage.Wing, "wing", HudTone.Caution, who + " DEFENDING", ((m.HasThreat ? m.ThreatSeeker : null) ?? "MISSILE") + " INBOUND"); break;
                    case WingState.Winch: say(ScopePage.Wing, "wing", HudTone.Caution, who + " WINCHESTER", MfdStrings.Scope.NoAmmunition); break;
                    case WingState.Rtb: say(ScopePage.Wing, "wing", HudTone.Info, who + " RTB", m.HasField ? m.Field : null); break;
                    case WingState.Refit: say(ScopePage.Wing, "wing", HudTone.Info, who + " REFIT", m.HasField ? m.Field : null); break;
                }
            wingDamaged[i] = m.Damaged;
            wingNumber[i] = m.Number;
            wingState[i] = m.State;
        }
        for (int i = n; i < Wingmen; i++) wingNumber[i] = 0;
        if (d.Engaged && !wingEngaged && wingPrimed) say(ScopePage.Wing, "wing", HudTone.Info, "ENGAGING", d.Shape);
        wingEngaged = d.Engaged;
        if (d.AckCount > 0)
        {
            WingBoardAck a = d.Acks[0];
            if (!float.IsNaN(ackId) && a.Id != ackId && a.AgeS < 3f) say(ScopePage.Wing, "wing", a.Accepted ? HudTone.Info : HudTone.Caution, (a.Who ?? "WING") + " " + a.Text, null);
            ackId = a.Id;
        }
        wingPrimed = true;
    }

    private void Strikes()
    {
        if (!ScopeBus.TryRead(out StrikeScope d)) { close.Clear(); return; }
        for (int i = 0; i < d.TrackCount; i++)
        {
            StrikeTrack t = d.Tracks[i];
            if (!StrikeMath.InFlight(t)) close.Remove(t.Id); // the same guns may fire again
            else if (StrikeMath.Close(t) && t.Eta <= 15f && close.Add(t.Id))
                say(ScopePage.Strike, "ops", HudTone.Warning, "DANGER CLOSE. " + OpsScopeWords.Short(t.Kind) + " IMPACT T-" + (int)Math.Ceiling(t.Eta) + "S", ScopeStr.Distance("", t.RangeM, units, 12).ToString());
        }
    }

    private void Approach()
    {
        if (!ScopeBus.TryRead(out ApproachScope d)) { approachPrimed = announced = false; return; }
        bool fastSlow = d.Stage != ApproachStage.Rollout && d.HasTarget && ApproachMath.SpeedCaution(d.SpeedMps - d.TargetMps);
        bool slope = d.HasIls && ApproachMath.GsCaution(d.GsDeg), off = d.Stage <= ApproachStage.Glide && (slope || (d.HasIls && ApproachMath.LocCaution(d.LocDeg)));
        if (approachPrimed)
        {
            if (!announced && d.Autoland)
            {
                announced = true;
                say(ScopePage.Approach, "ils", HudTone.Info, MfdStrings.Hud.Autoland(d.Pad ? d.Field ?? MfdStrings.Hud.Pad : d.Runway ?? d.Field ?? MfdStrings.Hud.Runway), null);
            }
            if (d.Autoland && d.Stage != stage)
                switch (d.Stage)
                {
                    case ApproachStage.Glide:
                        string distance = new string(Scratch, 0, AvUnitTable.DistanceReading(Scratch, 0, d.DistanceM, units)).ToUpperInvariant();
                        say(ScopePage.Approach, "ils", HudTone.Info, d.Pad ? MfdStrings.Hud.PadDescent : MfdStrings.Hud.Glide, distance + (d.Pad ? MfdStrings.Hud.ToPad : MfdStrings.Hud.ToThreshold));
                        break;
                    case ApproachStage.Flare: say(ScopePage.Approach, "ils", HudTone.Info, d.Pad ? MfdStrings.Hud.Touchdown : MfdStrings.Hud.Flare, null); break;
                    case ApproachStage.Rollout: say(ScopePage.Approach, "land", HudTone.Info, MfdStrings.Hud.TouchdownRollout, MfdStrings.Hud.BrakesAuto); break;
                }
            if (fastSlow && !speedOff && d.Autoland)
            {
                float dv = d.SpeedMps - d.TargetMps;
                say(ScopePage.Approach, "spd", HudTone.Caution, (dv > 0f ? MfdStrings.Hud.FastPlus : MfdStrings.Hud.SlowMinus) + (int)Math.Round(Math.Abs(AvUnitTable.Speed(dv, units))) + ScopeStr.SpeedUnitSp(units),
                    dv <= 0f ? MfdStrings.Hud.AddPower : d.Airbrake ? MfdStrings.Hud.AirbrakeOut : MfdStrings.Hud.ReducePower);
            }
            if (off && !pathOff)
                say(ScopePage.Approach, "ils", HudTone.Caution, slope ? (d.GsDeg > 0f ? MfdStrings.Hud.GsHigh : MfdStrings.Hud.GsLow) : d.LocDeg < 0f ? MfdStrings.Hud.LocLeft : MfdStrings.Hud.LocRight, null);
        }
        speedOff = approachPrimed && fastSlow;
        pathOff = approachPrimed && off;
        stage = d.Stage;
        approachPrimed = true;
    }

    private void Dock()
    {
        if (!ScopeBus.TryRead(out DockScope d)) { dockPrimed = false; return; }
        bool fast = DockMath.TooFast(d), edge = d.Phase < DockPhase.Engage && (DockMath.NearEdge(d) || DockMath.OffCentre(d));
        if (dockPrimed)
        {
            if (d.Phase == DockPhase.Engage && dockPhase < DockPhase.Engage) say(ScopePage.Dock, "skywell", HudTone.Info, d.ServiceZone ? MfdStrings.Hud.ServiceZoneHold : MfdStrings.Hud.EngagedHoldBrake, null);
            if (fast && !tooFast) say(ScopePage.Dock, "skywell", HudTone.Caution, MfdStrings.Hud.DockClosureAft(DockMath.Closure(d.ClosureMps, units), DockMath.ClosureUnit(units)), MfdStrings.Hud.DockMaxSpeed(DockMath.Closure(d.MaxClosingMps, units)));
            if (edge && !offCentre)
                say(ScopePage.Dock, "skywell", HudTone.Caution, (d.ServiceZone ? MfdStrings.Hud.ServiceZonePrefix : MfdStrings.Hud.NearFunnelEdgePrefix) + (d.RelX < 0f ? MfdStrings.Hud.RightPrefix : MfdStrings.Hud.LeftPrefix) +
                    (int)Math.Round(AvUnitTable.Altitude(Math.Abs(d.RelX), units)) + (units == AvUnits.Imperial ? MfdStrings.Scope.FeetSuffix : MfdStrings.Scope.MetersSuffix), null);
        }
        tooFast = dockPrimed && fast;
        offCentre = dockPrimed && edge;
        dockPhase = d.Phase;
        dockPrimed = true;
    }

    private void Objective()
    {
        if (!ScopeBus.TryRead(out ObjectiveScope d) || d.Id == 0) { objectivePrimed = false; return; }
        int nearest = -1;
        SamExposure first = default;
        for (int i = 0; i < d.RingCount; i++)
        {
            SamExposure e = ObjectiveMath.Expose(d.Rings[i], d.OwnX, d.OwnZ, d.OwnAgl);
            if (e.Inside && (nearest < 0 || e.DistanceM < first.DistanceM)) { nearest = i; first = e; }
        }
        if (nearest >= 0 && !inEnvelope && objectivePrimed)
        {
            bool radar = ObjectiveMath.Radar(d.Rings[nearest]);
            say(ScopePage.Objective, radar ? "sam" : "gun", HudTone.Caution, MfdStrings.Hud.EnvelopeWarning(ObjectiveMath.Kind(d.Rings[nearest].Kind), ScopeStr.Distance("", first.DistanceM, units, 12).ToString()),
                radar && first.MaskM > 0f ? MfdStrings.Hud.BelowMasked((int)Math.Ceiling(AvUnitTable.Altitude(first.MaskM, units)), units == AvUnits.Imperial) : null);
        }
        inEnvelope = nearest >= 0;
        objectivePrimed = true;
    }
}
