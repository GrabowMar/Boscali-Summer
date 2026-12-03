using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Flight.Limits;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Configuration;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Formation;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Domain.Personnel;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Presentation;
using BoscaliSummer.Features.Wing.Runtime.Personnel;

namespace BoscaliSummer.Features.Wing.Runtime
{
    internal sealed partial class WingService : IWingService
    {
        private const float TerrainInterval = 0.24f;
        public static float Clearance = 60f, NoFbwReleaseSeconds = 1f, MinClearance = 25f;

        public static WingService Instance { get; private set; }

        public string Name => "Wing";
        public readonly List<WingMember> Members = new List<WingMember>(FormationCatalog.MaxSlots);
        public WingEventRing Events { get; private set; } = new WingEventRing();
        public FormationSelection Selection { get; private set; }
        public FormationWing Wing { get; private set; }

        public Unit LeaderUnit { get; private set; }

        public Aircraft Leader => LeaderUnit as Aircraft;

        public Aircraft Player { get; private set; }
        public Unit Anchor { get; private set; }
        public bool Escorting { get; private set; }
        public static string RotaryDefaultShape = "staggered-trail";
        public float MissionTime => missionTime;
        public double LastFrameAiMs { get; private set; }
        public double AiMsMax { get; private set; }
        public event Action RosterChanged;

        private readonly WingMemberInput[] inputs = new WingMemberInput[FormationCatalog.MaxSlots];
        private readonly CollisionBody[] others = new CollisionBody[FormationCatalog.MaxSlots];
        private readonly FormationWing[] wings = new FormationWing[ElementRoster.MaxElements];
        private readonly WingPlanner[] planners = new WingPlanner[ElementRoster.MaxElements];

        public ElementRoster Roster { get; private set; } = new ElementRoster();

        public ElementSettings Settings { get; } = new ElementSettings();
        private readonly AircraftSensor leaderSensor = new AircraftSensor();
        private TerrainFloor floor = new TerrainFloor();
        private double frameTime = double.NaN;
        private bool frameReady;
        private float missionTime, terrainElapsed;
        private int nextMemberId;
        private AirframeClass leaderClass;
        private long eventsLogged, aiTicks;

        public WingService() => Instance = this;

        internal void ReleaseInstance() { if (Instance == this) Instance = null; }

        public static int MaxMembers => WingSettings.Instance.MaxWingmen.Value;

        public void Activate()
        {
            Members.Clear();
            stepFaulted.Clear();
            failedFrames = 0;
            WingAcks.Feed.Clear();
            ResetElements();
            FieldRegistry.Clear();

            WingPilotRoster.StartMission(WingSavedPilots.Load().Records);
            WingLedger.Reset();
            WingRequisition.Reset();
            WingLoadoutCatalog.Reset();
            Planner.Reset();
            WingTakeover.Reset();
            WingAdoption.Reset();
            ResetCombat();
            LoadDoctrine();
            StandingShots = 0;
            flyingPlayer = null;
            Events = new WingEventRing();
            floor = new TerrainFloor();
            LeaderUnit = null;
            Player = null;
            Anchor = null;
            Escorting = false;
            leaderClass = AirframeClass.FixedWing;
            frameTime = double.NaN;
            frameReady = plannerWas = false;
            missionTime = traceClock = terrainElapsed = 0f;
            eventsLogged = aiTicks = 0;
            nextMemberId = nextVoice = 0;
            LastFrameAiMs = AiMsMax = 0.0;
            LaunchField = null;
            afterburner = true;
            leaderSensor.Restart();

            if (WingData.Formations.Count == 0)
            {
                WingLog.Logger.LogError("[Wing] no valid formations loaded; the wing is disabled this mission");
                Selection = null;
                Wing = null;
                return;
            }
            Selection = new FormationSelection(WingData.Formations, WingSettings.Instance.DefaultFormation.Value)
            {
                Spacing = WingSettings.Instance.DefaultSpacing.Value,
            };
            Wing = new FormationWing(Selection.Current, Selection.SpacingMetres);
            RosterChanged?.Invoke();
        }

        public void Deactivate()
        {
            frameReady = false;
            ReleaseOwnedMembers();
            WingSavedPilots.Tally();
            WingTakeover.Reset();
            WingSquad.Reset();
            flyingPlayer = null;
            Members.Clear();
            Planner.Reset();
            Wing = null;
            Selection = null;
            ResetElements();
            FieldRegistry.Clear();
            LeaderUnit = null;
            Player = null;
            Anchor = null;
            Escorting = false;
            RosterChanged?.Invoke();
        }

        public void Tick(float dt)
        {
            LastFrameAiMs = aiTicks * 1000.0 / Stopwatch.Frequency;
            aiTicks = 0;
            if (Members.Count > 0)
            {
                if (LastFrameAiMs > AiMsMax) AiMsMax = LastFrameAiMs;
            }
            LogEvents();

            try { WingTakeover.Tick(); } catch (Exception e) { StepFailed(WingStep.Takeover, e); }
            try { WingSearchAndRescue.Tick(); } catch (Exception e) { StepFailed(WingStep.Rescue, e); }
        }

        private enum WingStep { Landing, NativePilot, Radar, Condition, Takeover, Rescue, Formation, Sensor }
        private readonly HashSet<WingStep> stepFaulted = new HashSet<WingStep>();

        private void StepFailed(WingStep step, Exception e)
        {
            if (stepFaulted.Add(step)) WingLog.Logger.LogError($"[Wing] tick step {(int)step} failed ({step}): {e}");
            else WingLog.Verbose($"[Wing] tick step {(int)step} failed again ({step}): {e.Message}");
        }

        public void FixedTick(float dt) => PreparePhysicsStep(Time.fixedTimeAsDouble, dt);

        public bool Adopt(Aircraft a) => AdoptMember(a, null) != null;

        public bool AdoptAir(Aircraft a, WingPilot pilot) => AdoptMember(a, null, pilot) != null;

        private WingMember AdoptMember(Aircraft a, Func<WingMember, GroundPilot> ground, WingPilot pilot = null)
        {
            Pilot gamePilot = AircraftReadout.PrimaryPilot(a);
            if (Wing == null || Members.Count >= MaxMembers || !WingMember.CanControlPilot(a, gamePilot) ||
                gamePilot.currentState == null || a.persistentID.NotValid) return null;
            if (ProfileReader.IsVtol(a))
            {
                WingToast.Show("VTOL aircraft cannot fly formation (the game gives them no AI to take over)");
                return null;
            }
            // A parked unit with no HQ has no native AI to resume on handback.
            if (NativeCombatState(gamePilot) == null) return null;
            foreach (WingMember existing in Members)
                if (existing.AircraftId == a.persistentID || ReferenceEquals(existing.Aircraft, a)) return null;

            PilotBaseState original = gamePilot.currentState;
            bool wasLanding = NativeLandingBridge.Landing(gamePilot);
            Airbase originalField = wasLanding ? NativeLandingBridge.Field(gamePilot) : null;
            var m = new WingMember(a, Members.Count, AirframeProfiles.For(a, WingLog.Logger))
            {
                Id = nextMemberId++, Seat = Members.Count, Voice = nextVoice++,
            };
            m.State = new WingFlightState(this, m);
            try
            {
                m.Ground = ground?.Invoke(m);
                m.Flew = m.Ground == null;
                m.Brain.AfterburnerAllowed = afterburner;
                gamePilot.SwitchState(m.State);
                if (!ReferenceEquals(gamePilot.currentState, m.State))
                {
                    m.State.Detach();
                    m.Ground?.Leave();
                    return null;
                }
                FlyAs(m, WingPilotRoster.Assign(a, pilot));
                Roster.Add(m.AircraftId.Id);
                Members.Add(m);
                Events.Seat(m.Seat, m.AircraftId.Id);
                AssignSlots();
                if (wasLanding)
                {
                    NativeLandingBridge.Deregister(originalField, a);
                    NativeLandingBridge.LeavePad(gamePilot, a);
                }
            }
            catch (Exception ex)
            {
                m.Released = true;
                m.State.Detach();
                Members.Remove(m);
                Roster.Remove(m.AircraftId.Id);
                Events.Seat(m.Seat, 0);
                WingPilotRoster.Retire(m.AircraftId, true);
                m.Ground?.Leave();
                if (m.CanControl && ReferenceEquals(gamePilot.currentState, m.State)) gamePilot.SwitchState(original);
                WingLog.Logger.LogError($"[Wing] could not adopt aircraft {m.AircraftId}: {ex}");
                return null;
            }
            WingLog.Logger.LogInfo($"[Wing] #{m.Number} {a.definition.unitName} joined");
            RosterChanged?.Invoke();
            return m;
        }

        private static void FlyAs(WingMember m, WingPilot pilot)
        {
            if (pilot == null) return;
            float effect = WingSettings.Instance.PilotProgression.Value ? WingSettings.Instance.RankEffect.Value : 0f;
            PilotSkill.For(pilot.Rank, pilot.Perks, effect, out float precision, out float aggression);
            m.Brain.Precision = precision;
            m.Brain.Aggression = aggression;

            m.Perks = effect > 0f ? PerkEffects.For(pilot.Perks) : PerkEffects.None;
            m.Brain.Clearance = System.Math.Max(MinClearance, Clearance + m.Perks.ClearanceDelta);
            m.Brain.ReactionDelta = m.Perks.ReactionDelta;
            m.Brain.BreakRange = m.Perks.BreakRange;
            WingLog.Logger.LogInfo($"[Pilot] {pilot.Callsign} ({WingPilotRoster.RankName(pilot.Rank)}) flies #{m.Number}: " +
                                  $"precision {precision:0.00}, aggression {aggression:0.00}");
        }

        private static void RetirePilot(WingMember m)
        {
            bool home = m.Aircraft != null && m.Aircraft.unitState == Unit.UnitState.Returned;
            PilotFate fate = PilotFates.Of(home, m.Aircraft == null || m.Aircraft.disabled, m.Pilot == null,
                m.Pilot != null && m.Pilot.dead, Ejected(m));

            if (home && m.Flew) WingPilotRoster.NoteSortie(m.Aircraft);
            if (home) WingLedger.Returned(m.Aircraft);
            else WingLedger.Forget(m.AircraftId);
            WingPilotRoster.Retire(m.AircraftId, fate != PilotFate.Down);
        }

        public bool AdoptGround(Aircraft a, FieldTraffic field, WingPose spawn, int hangarIndex, int startNode, WingPilot pilot = null, Vec3[] taxiPrefix = null)
        {
            WingMember m = AdoptMember(a, n => new GroundPilot(n.Id, field, n.Profile.Class, spawn, hangarIndex, startNode, taxiPrefix), pilot);
            if (m == null) return false;
            if (m.Profile.Class == AirframeClass.FixedWing)
            {
                field.Departures.Expect(m.Id, LineupPlanner.Abreast(field.Runway.Width, m.Profile.SpanM));
            }
            else m.Ground.RoofOverhead = Physics.Raycast(a.transform.position + Vector3.up * 3f, Vector3.up, 30f);
            Events.Push(new WingEvent { Time = missionTime, Member = m.Seat, Kind = WingEventKind.GroundSpawned });
            Vec3 at = a.GlobalPosition().ToVec3();
            WingLog.Verbose($"[Ground] #{m.Number} adopted at ({at.X:0}, {at.Z:0}) y {at.Y:0.0}: " + StopDiagnostics(a));
            return true;
        }

        public void EjectionBlocked(Aircraft a)
        {
            foreach (WingMember m in Members)
                if (ReferenceEquals(m.Aircraft, a) && m.Recovery != null && m.Recovery.Phase == RecoveryPhase.Landing) m.EjectBlocked = true;
        }

        public bool TakenOver(WingMember m)
        {
            if (m == null || m.Released || !Members.Contains(m)) return false;

            ReleaseControl(m, null, returnGroundAircraft: false);
            if (Planner.Active) Order(WingTask.Form());
            m.Ground?.Leave();
            m.Recovery?.Leave();
            WingPilotRoster.Retire(m.AircraftId, true);
            WingLedger.Forget(m.AircraftId);
            WingLog.Logger.LogInfo($"[Wing] #{m.Number} taken over by the player");
            return true;
        }

        public bool CanRecruit(Aircraft a, out string reason)
        {
            reason = null;
            if (Wing == null) reason = "Wing Command is not ready";
            else if (!Flying(Player)) reason = "Not flying";
            else if (Members.Count + (SpawnService.Instance != null ? SpawnService.Instance.PendingTotal : 0) >= MaxMembers)
                reason = "the wing is full";
            else if (a == null || a.disabled) reason = "it is no longer available";
            else if (ReferenceEquals(a, Player) || a.Player != null) reason = "a player flies it";
            else if (Player.NetworkHQ == null || a.NetworkHQ != Player.NetworkHQ) reason = "it is not in your faction";
            else if (IsMember(a)) reason = "it is already in the wing";
            else if (!Flying(a)) reason = "it has no pilot to fly it";
            else if (a.radarAlt < RecruitMinHeight) reason = "it must be airborne";
            else if (!a.LocalSim) reason = "this host does not fly it";
            return reason == null;
        }

        public static float RecruitMinHeight = 10f;

        public WingMember Recruit(Aircraft a)
        {
            return AdoptMember(a, null);
        }

        public bool ProtectsFromEjection(Aircraft a)
        {
            foreach (WingMember m in Members)
                if (ReferenceEquals(m.Aircraft, a))
                    return EjectRules.Guarded(a.disabled, m.Released, m.OnGround, Landing(m));
            return false;
        }

        private static bool Landing(WingMember m) => m.Recovery != null && m.Recovery.Phase == RecoveryPhase.Landing;

        public string Eject(WingMember m)
        {
            Aircraft a = m.Aircraft;
            bool lost = a == null || a.disabled;
            var f = new EjectFacts
            {
                Host = !lost && a.IsServer && a.LocalSim, Released = m.Released, PlayerFlown = !lost && a.Player != null, Lost = lost,
                PilotDead = m.Pilot == null || m.Pilot.dead, Ejected = !lost && (a.HasEjected() || (m.Pilot != null && m.Pilot.ejected)),
                Supervised = m.OnGround, Phase = m.Ground != null ? m.Ground.Phase : GroundPhase.Done, Landing = Landing(m),
                SettledDown = m.Settle != null && m.Settle.Phase == SettlePhase.Down,

                RadarAlt = lost ? 0f : a.radarAlt, Speed = lost ? 0f : a.speed,
            };
            string why = EjectRules.Refusal(f);
            if (why != null) return why;

            m.HasPendingRecovery = false;
            a.StartEjectionSequence();
            if (!a.HasEjected()) return "the game refused";
            WingLog.Logger.LogInfo($"[Wing] #{m.Number} ejecting by order");
            return null;
        }

        public void Release(WingMember m, string why) => ReleaseControl(m, why, returnGroundAircraft: true);

        private static bool OwnsPilotState(WingMember m)
        {
            if (m.Pilot == null) return false;
            return ReferenceEquals(m.Pilot.currentState, m.State) ||
                (m.Recovery != null && m.Recovery.Phase == RecoveryPhase.Landing && NativeLandingBridge.Landing(m.Pilot)) ||
                (m.Engaged && InNativeCombat(m));
        }

        private void ReleaseControl(WingMember m, string why, bool returnGroundAircraft)
        {
            if (m.Released) return;
            bool controlled = m.CanControl && OwnsPilotState(m);
            m.Released = true;
            m.State.Detach();
            bool settledDown = m.Settle != null && m.Last.RadarAlt < 5f;
            bool onGround = settledDown || (m.Ground != null && m.Ground.DespawnOnRelease(m.Last));
            m.Settle = null;
            m.Job = null;
            if (!controlled) return;
            try
            {
                EndDefence(m);
                RestoreRadar(m);
                if (returnGroundAircraft && onGround && ReferenceEquals(m.Pilot.currentState, m.State))
                {
                    ControlWriter.Fly(m.Aircraft, new ControlOutput { Brake = 1f }, m.Profile.Class);
                    m.Aircraft.ReturnToInventory();
                    WingLog.Logger.LogInfo($"[Wing] #{m.Number} returned to the reserve from the field{(why != null ? ": " + why : "")}");
                    return;
                }
            }
            finally
            {
                m.State.HandBack(onGround);
            }
            if (why != null) WingLog.Logger.LogInfo($"[Wing] #{m.Number} released to the game's AI: {why}");
        }

        // A mission prompt can unload Wing while the simulated aircraft continue flying.
        private void ReleaseOwnedMembers()
        {
            foreach (WingMember m in Members)
            {
                try
                {
                    ReleaseControl(m, null, returnGroundAircraft: false);
                }
                catch (Exception ex) { WingLog.Logger.LogError($"[Wing] failed to hand back aircraft {m.AircraftId}: {ex}"); }
                try
                {
                    FreeReservations(m);
                    if (m.Aircraft != null && m.Aircraft.unitState == Unit.UnitState.Returned)
                        RetirePilot(m);
                    else
                    {
                        WingPilotRoster.Retire(m.AircraftId, true);
                        WingLedger.Forget(m.AircraftId);
                    }
                }
                catch (Exception ex) { WingLog.Logger.LogError($"[Wing] failed to retire aircraft {m.AircraftId}: {ex}"); }
            }
        }

        private void FreeReservations(WingMember m)
        {
            m.State.Detach();
            m.Ground?.Leave();
            m.Recovery?.Leave();
            Unlist(m);
            ReleasePad(m);
            claims.Release(m.AircraftId.Id);
        }

        public static PilotBaseState NativeCombatState(Pilot p) =>
            p.pilotType == Pilot.PilotType.Plane ? p.AICombatState
            : p.pilotType == Pilot.PilotType.Helo || p.pilotType == Pilot.PilotType.Tiltwing ? p.AIHeloCombatState
            : null;

        public void FormUp(TransitionReason reason = TransitionReason.Commanded)
        {
            if (Planner.Active) OrderElement(0, WingTask.Form(), reason);
            Disengage();
            TakeOff();
            for (int i = 0; i < Members.Count; i++) Members[i].Brain.FormUp(missionTime, Events);
        }

        public void NextShape()
        {
            Selection.NextShape();
            ApplySelection();
        }

        public void NextFamily()
        {
            Selection.NextFamily();
            ApplySelection();
        }

        public void SetSpacing(SpacingPreset preset)
        {
            Selection.Spacing = preset;
            ApplySelection();
        }

        public bool SetShape(string id)
        {
            if (Selection == null || !Selection.Select(id)) return false;
            ApplySelection();
            return true;
        }

        public bool SetShape(string id, int element)
        {
            if (element <= 0) return SetShape(id);
            FormationDefinition def = FormationCatalog.Find(WingData.Formations, id);
            if (def == null || Selection == null) return false;
            Settings.SetShape(element, id);
            WingOf(element)?.SetFormation(def, Selection.SpacingMetres);
            WingToast.Show($"Element {Roster.Name(element)}: {def.Name}");
            return true;
        }

        public FormationDefinition ShapeOf(int e)
        {
            if (Selection == null) return null;
            return e > 0 ? FormationCatalog.Find(WingData.Formations, Settings.ShapeOf(e, Selection.Current.Id)) ?? Selection.Current
                : Selection.Current;
        }

        public void SetEscort(Unit u)
        {
            if (Planner.Active) Order(WingTask.Form());
            if (u is Aircraft a && IsMember(a)) u = null;
            Anchor = u;
            Escorting = u != null;
            WingLog.Logger.LogInfo(u != null ? $"[Wing] escorting {u.unitName}" : "[Wing] escort ended; forming on the player");
            TrackLeader();
        }

        public Airbase LaunchField { get; private set; }

        public static List<Airbase> FriendlyFields(Aircraft from)
        {
            var fields = new List<Airbase>();
            if (from == null) return fields;
            foreach (Airbase a in FactionRegistry.airbaseLookup.Values)
            {
                if (a == null || a.disabled || a.runways == null) continue;
                if (a.CurrentHQ != null && a.CurrentHQ != from.NetworkHQ) continue;
                bool takeoff = false;
                foreach (Airbase.Runway r in a.runways)
                    if (r != null && r.Takeoff) takeoff = true;
                if (takeoff) fields.Add(a);
            }
            Vector3 at = from.transform.position;
            fields.Sort((x, y) => (x.transform.position - at).sqrMagnitude.CompareTo((y.transform.position - at).sqrMagnitude));
            return fields;
        }

        public Airbase FieldFor(Aircraft caller, AircraftDefinition type = null)
        {
            List<Airbase> fields = FriendlyFields(caller);
            if (LaunchField != null && fields.Contains(LaunchField)) return LaunchField;
            if (fields.Count == 0 || ProfileReader.ClassOf(type != null ? type : caller.definition) != AirframeClass.FixedWing) return fields.Count > 0 ? fields[0] : null;
            Airbase field = fields.Find(b => OnDeck(caller, b));
            if (field == null) field = fields.Find(b => !b.AttachedAirbase);
            return field != null ? field : fields[0];
        }

        public static bool OnDeck(Aircraft a, Airbase carrier)
        {
            if (a == null || carrier == null || !carrier.AttachedAirbase) return false;
            float r = carrier.TryGetAttachedUnit(out Unit ship) && ship != null ? ship.maxRadius : DeckRadius;
            Vector3 d = a.transform.position - carrier.transform.position;
            return d.y < DeckHeight && d.x * d.x + d.z * d.z < r * r;
        }

        public static float DeckRadius = 150f, DeckHeight = 60f;

        public Airbase NextField(Aircraft caller)
        {
            List<Airbase> fields = FriendlyFields(caller);
            if (fields.Count == 0) return LaunchField = null;
            int i = LaunchField != null ? fields.IndexOf(LaunchField) : -1;
            return LaunchField = fields[(i + 1) % fields.Count];
        }

        public static float GroundAnchorRadiusMax = 20f;

        private float AnchorRadius(AnchorKind kind)
        {
            float r = Alive(LeaderUnit) ? LeaderUnit.maxRadius : 8f;
            return kind == AnchorKind.Ground ? System.Math.Min(r, GroundAnchorRadiusMax) : r;
        }

        public Aircraft GroundAircraftOn(FieldTraffic field)
        {
            foreach (WingMember m in Members)
                if (!m.Released && m.OnGround && m.Ground.Field == field && m.Aircraft != null && !m.Aircraft.disabled) return m.Aircraft;
            return null;
        }

        private bool afterburner = true;
        private int nextVoice;

        public void SetAfterburner(bool allowed)
        {
            afterburner = allowed;
            foreach (WingMember m in Members) m.Brain.AfterburnerAllowed = allowed;
        }

        public bool AfterburnerAllowed => afterburner;

        public void SetStack(float metres)
        {
            if (Wing != null) Wing.Solver.StackOffset = metres;
            for (int e = 1; e < ElementRoster.MaxElements; e++)
                if (wings[e] != null) wings[e].Solver.StackOffset = metres;
        }

        public float Stack => Wing != null ? Wing.Solver.StackOffset : 0f;

        public WingMember MemberOf(Aircraft a)
        {
            for (int i = 0; i < Members.Count; i++)
                if (ReferenceEquals(Members[i].Aircraft, a)) return Members[i];
            return null;
        }

        public bool IsMember(Aircraft a)
        {
            for (int i = 0; i < Members.Count; i++)
                if (ReferenceEquals(Members[i].Aircraft, a)) return true;
            return false;
        }

        public void Dismiss()
        {
            for (int i = 0; i < Members.Count; i++) Release(Members[i], "dismissed");
        }

        private void ApplySelection()
        {
            Wing.SetFormation(Selection.Current, Selection.SpacingMetres);
            for (int e = 1; e < ElementRoster.MaxElements; e++) wings[e]?.SetFormation(ShapeOf(e), Selection.SpacingMetres);
            WingToast.Show($"Formation: {Selection.Current.Name} · {Selection.Spacing} ({Selection.SpacingMetres:0} m)");
        }

        private static bool Flying(Aircraft a)
        {
            Pilot pilot = AircraftReadout.PrimaryPilot(a);
            return a != null && !a.disabled && pilot != null && !pilot.dead && !pilot.ejected;
        }

        private static bool Alive(Unit u) => u is Aircraft a ? Flying(a) : u != null && !u.disabled;

        private void TrackLeader()
        {
            Player = GameManager.GetLocalAircraft(out Aircraft local) ? local : null;
            WatchPlayerLoss();
            if ((object)Anchor != null && !Alive(Anchor))
            {
                WingLog.Logger.LogInfo(Escorting ? "[Wing] the escortee is gone; forming on the player" : "[Wing] the anchor is gone; forming on the player");
                if (Escorting)
                {
                    WingToast.Show("Escort lost; forming on you");
                    Events.Push(new WingEvent { Time = missionTime, Member = -1, Kind = WingEventKind.AnchorLost });
                }
                Anchor = null;
                Escorting = false;
            }
            Unit before = LeaderUnit;
            LeaderUnit = Anchor != null ? Anchor : Player;
            if (!ReferenceEquals(before, LeaderUnit))
            {
                leaderSensor.Restart();
                if (!Planner.Active) Wing?.ResetLeader();
                leaderClass = LeaderUnit is Aircraft a ? ProfileReader.ClassOf(a) : AirframeClass.FixedWing;
            }
            UpdateUse();
        }

        private Aircraft flyingPlayer;
        private GlobalPosition flyingPlayerAt;

        private void WatchPlayerLoss()
        {
            if (Flying(Player))
            {
                flyingPlayer = Player;
                flyingPlayerAt = Player.GlobalPosition();
                return;
            }
            if ((object)flyingPlayer == null) return;
            Aircraft lost = flyingPlayer;
            flyingPlayer = null;
            if (lost != null && lost.unitState == Unit.UnitState.Returned) return;
            if (WingTakeover.Active) return;
            if (WingTakeover.Begin(this, lost, flyingPlayerAt)) WingLog.Logger.LogInfo("[Wing] player aircraft lost; offering the wing's aircraft");
            else WingTakeover.FinishSuppressedDefeat();
        }

        private void UpdateUse()
        {
            if (Selection == null) return;
            FormationUse wanted = Escorting ? FormationUse.Escort
                : leaderClass == AirframeClass.Rotary ? FormationUse.Rotary : FormationUse.Jet;
            if (wanted == Selection.Use) return;
            string fallback = wanted == FormationUse.Escort ? FormationSelection.EscortDefaultId(AnyRotaryMember())
                : wanted == FormationUse.Rotary ? RotaryDefaultShape : WingSettings.Instance.DefaultFormation.Value;
            Selection.SetUse(wanted, fallback);
            ApplySelection();
        }

        private bool AnyRotaryMember()
        {
            foreach (WingMember m in Members)
                if (m.Profile.Class == AirframeClass.Rotary) return true;
            return false;
        }

        private AnchorSample AnchorNow()
        {
            Unit u = LeaderUnit;
            return Alive(u) ? new AnchorSample { Pos = u.GlobalPosition().ToVec3(), Present = true } : default;
        }

        private AnchorSample SampleAnchor(float dt)
        {
            if (Planner.Active) return Planner.Sample();
            bool player = Anchor == null;
            Unit u = LeaderUnit;
            if (!Alive(u)) return new AnchorSample { Present = false, IsPlayer = player };
            if (u is Aircraft a)
            {
                AircraftState s = leaderSensor.Read(a, dt);
                return new AnchorSample
                {
                    Pos = s.Pos, Vel = s.Vel, BankDeg = s.BankDeg, Present = true, Airborne = a.radarAlt > 1f, IsPlayer = player,
                    Kind = player ? AnchorKind.Player : AnchorKind.Aircraft, CanHover = leaderClass != AirframeClass.FixedWing,
                    Fwd = s.Fwd,
                };
            }
            Rigidbody rb = u.rb;
            return new AnchorSample
            {
                Pos = u.GlobalPosition().ToVec3(), Vel = rb != null ? rb.velocity.ToVec3() : Vec3.Zero, Present = true,
                Kind = AnchorKind.Ground, Fwd = u.transform.forward.ToVec3(),
            };
        }

        private void Prune()
        {
            bool changed = false;
            for (int i = Members.Count - 1; i >= 0; i--)
            {
                WingMember m = Members[i];
                bool ours = m.CanControl && OwnsPilotState(m);
                if (!m.Released && m.Alive && ours) continue;
                FreeReservations(m);
                RetirePilot(m);

                Events.Push(new WingEvent
                {
                    Time = missionTime, Member = m.Seat, Kind = WingEventKind.MemberLost, Reason = LossOf(m), Element = (byte)ElementOf(m),
                    Id = m.AircraftId.Id,
                });
                Roster.Remove(m.AircraftId.Id);
                Settings.Members.Forget(m.AircraftId.Id);
                Members.RemoveAt(i);
                changed = true;
                WingLog.Logger.LogInfo($"[Wing] #{m.Number} left the wing: {LeaveReason(m, ours)}");
            }
            if (!changed) return;
            if (Members.Count == 0 && Wing != null)
            {
                FieldRegistry.ReleaseRunways();
                Wing.Solver.ResetStack();
                Wing.ResetLeader();
                Array.Clear(wings, 0, wings.Length);
                terrainElapsed = 0f;
            }
            for (int i = 0; i < Members.Count; i++)
            {
                Members[i].Seat = i;
                Events.Seat(i, Members[i].AircraftId.Id);
            }
            CloseEmptyElements(TransitionReason.NoWing);
            RosterChanged?.Invoke();
        }

        private static TransitionReason LossOf(WingMember m)
        {
            Aircraft a = m.Aircraft;
            bool home = a != null && a.unitState == Unit.UnitState.Returned;
            return MemberLoss.Of(m.Released, home, a != null && a.disabled, m.Pilot != null && m.Pilot.dead, Ejected(m));
        }

        private static bool Ejected(WingMember m) =>
            (m.Pilot != null && m.Pilot.ejected) || (m.Aircraft != null && m.Aircraft.HasEjected());

        private static string LeaveReason(WingMember m, bool ours)
        {
            if (m.Released) return "released";
            if (m.Aircraft == null) return "aircraft gone";
            if (m.Aircraft.disabled) return $"aircraft disabled ({m.Aircraft.unitState})";
            if (m.Pilot == null) return "no pilot";
            if (m.Pilot.dead) return "pilot dead";
            if (Ejected(m)) return "pilot ejected";
            return ours ? "unknown" : $"pilot state now {(m.Pilot.currentState != null ? m.Pilot.currentState.GetType().Name : "none")}";
        }

        private void Probe(in AnchorSample anchor, float dt)
        {
            bool any = false;
            float raw = 0f;
            if (anchor.Present)
            {
                raw = TerrainProbe.LookAhead(anchor.Pos, anchor.Vel);

                if (Planner.Active) raw = Math.Max(raw, TerrainProbe.LookAheadFar(anchor.Pos, anchor.Vel));
                any = true;
            }
            for (int i = 0; i < Members.Count; i++)
            {
                WingMember m = Members[i];
                if (m.Released || m.SampledAt != frameTime) continue;
                float own = TerrainProbe.LookAhead(m.Last.Pos, m.Last.Vel, out float near);
                m.NearFloorY = near;
                m.OwnFloor.Update(own, dt);
                raw = Math.Max(raw, own);
                any = true;
            }
            if (any) floor.Update(raw, dt);
        }

    }

    internal enum PilotFate : byte { Home, Released, Down }

    internal static class PilotFates
    {
        public static PilotFate Of(bool home, bool aircraftDisabled, bool pilotMissing, bool dead, bool ejected) =>
            home ? PilotFate.Home
            : !aircraftDisabled && !pilotMissing && !dead && !ejected ? PilotFate.Released
            : PilotFate.Down;
    }
}
