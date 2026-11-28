using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using UnityEngine;
using BoscaliSummer.Core.Flight.Control;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Flight.Guidance;
using BoscaliSummer.Core.Flight.Limits;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Configuration;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Chatter;
using BoscaliSummer.Features.Wing.Domain.Combat;
using BoscaliSummer.Features.Wing.Domain.Diagnostics;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Flight;
using BoscaliSummer.Features.Wing.Domain.Formation;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Domain.Personnel;
using BoscaliSummer.Features.Wing.Domain.Plans;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;
using BoscaliSummer.Features.Wing.Presentation;
using BoscaliSummer.Features.Wing.Presentation.Wmc;
using BoscaliSummer.Features.Wing.Runtime.Personnel;

namespace BoscaliSummer.Features.Wing.Runtime
{
    internal sealed partial class WingService : IWingService
    {
        public const int ProbeTicks = 12;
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
        private float frameTime = float.NaN, missionTime;
        private int probeTick, nextMemberId;
        private AirframeClass leaderClass;
        private long eventsLogged, aiTicks;

        public WingService() => Instance = this;

        internal void ReleaseInstance() { if (Instance == this) Instance = null; }

        public static int MaxMembers => WingSettings.Instance.MaxWingmen.Value;

        public void Activate()
        {
            Members.Clear();
            Array.Clear(stepFaulted, 0, stepFaulted.Length);
            ResetStation();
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
            frameTime = float.NaN;
            missionTime = 0f;
            eventsLogged = 0;
            AiMsMax = 0.0;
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
            WingSavedPilots.Tally();
            WingTakeover.Reset();
            WingSquad.Reset();
            flyingPlayer = null;
            Members.Clear();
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

            try { WingTakeover.Tick(); } catch (Exception e) { StepFailed(7, e); }
            try { WingSearchAndRescue.Tick(); } catch (Exception e) { StepFailed(8, e); }
        }

        private readonly bool[] stepFaulted = new bool[10];

        private void StepFailed(int step, Exception e)
        {
            if (stepFaulted[step]) WingLog.Verbose($"[Wing] tick step {step} failed again: {e.Message}");
            else WingLog.Logger.LogError($"[Wing] tick step {step} failed (the others go on): {e}");
            stepFaulted[step] = true;
        }

        public void FixedTick(float dt)
        {
            missionTime += dt;

            try { TrackLeader(); } catch (Exception e) { StepFailed(0, e); }
            try { StepPlanner(dt); } catch (Exception e) { StepFailed(1, e); }
            try { SuperviseLandings(); } catch (Exception e) { StepFailed(2, e); }
            try { SuperviseCombat(dt); } catch (Exception e) { StepFailed(3, e); }
            try { DisciplineRadars(dt); } catch (Exception e) { StepFailed(4, e); }
            try { SampleMembers(dt); } catch (Exception e) { StepFailed(5, e); }
            try { Prune(); } catch (Exception e) { StepFailed(6, e); }
            if (WingSettings.Instance.DevTools.Value && (traceClock += dt) >= GroundTraceSeconds)
            {
                traceClock = 0f;
                TraceGround();
            }
            if (++probeTick >= ProbeTicks)
            {
                probeTick = 0;
                Probe(ProbeTicks * dt);
            }
        }

        public bool Adopt(Aircraft a) => AdoptMember(a, null) != null;

        public bool AdoptAir(Aircraft a, WingPilot pilot) => AdoptMember(a, null, pilot) != null;

        private WingMember AdoptMember(Aircraft a, Func<WingMember, GroundPilot> ground, WingPilot pilot = null)
        {
            if (Wing == null || a == null || a.pilots == null || a.pilots.Length == 0 || Members.Count >= MaxMembers) return null;
            if (ProfileReader.IsVtol(a))
            {
                WingToast.Show("VTOL aircraft cannot fly formation (the game gives them no AI to take over)");
                return null;
            }
            var m = new WingMember(a, Members.Count, AirframeProfiles.For(a, WingLog.Logger)) { Id = nextMemberId++, Seat = Members.Count };
            Roster.Add(a.persistentID.Id);

            FlyAs(m, WingPilotRoster.Assign(a, pilot));
            m.State = new WingFlightState(m);
            if (ground != null) m.Ground = ground(m);
            m.Flew = m.Ground == null;
            m.Brain.AfterburnerAllowed = afterburner;
            m.Voice = nextVoice++;
            Members.Add(m);
            Events.Seat(m.Seat, a.persistentID.Id);
            AssignSlots();
            m.Pilot.SwitchState(m.State);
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
            if ((object)m.Aircraft == null) return;
            bool home = m.Aircraft != null && m.Aircraft.unitState == Unit.UnitState.Returned;
            PilotFate fate = PilotFates.Of(home, m.Aircraft == null || m.Aircraft.disabled, m.Pilot == null,
                m.Pilot != null && m.Pilot.dead, Ejected(m));

            if (home && m.Flew) WingPilotRoster.NoteSortie(m.Aircraft);
            if (home) WingLedger.Returned(m.Aircraft);
            else WingLedger.Forget(m.Aircraft);
            WingPilotRoster.Retire(m.Aircraft.persistentID, fate != PilotFate.Down);
        }

        public static float GearUpHeight = 20f;

        public static float SensorGapSeconds = 0.1f;

        public void StepMember(WingMember m)
        {
            if (Wing == null || m.Released) return;
            long start = Stopwatch.GetTimestamp();
            float dt = Time.fixedDeltaTime;
            try
            {
                try { FrameFor(Time.fixedTime, dt); } catch (Exception e) { StepFailed(9, e); }
                WingFrame frame = FrameOf(m);

                bool framed = frame != null && m.Brain.Slot < frame.Count;
                if (framed && (m.Recovery != null || m.ReserveNow) && StepRecovery(m, frame, dt)) return;
                if (m.OnGround)
                {
                    StepGround(m, dt);
                    return;
                }
                if (!framed) return;
                if (StepSettle(m, frame, dt)) return;
                m.NoFbwSeconds = m.Last.FbwActive ? 0f : m.NoFbwSeconds + dt;
                if (m.NoFbwSeconds >= NoFbwReleaseSeconds)
                {
                    Release(m, "no fly-by-wire (too slow or on the ground)");
                    return;
                }
                if (m.Recovery == null && !m.HasPendingRecovery) CheckBingo(m, dt);
                SenseThreat(m);
                ControlOutput o = m.Brain.Step(frame, m.Last, m.Profile, missionTime, dt, Events);
                ControlWriter.Fly(m.Aircraft, o, m.Profile.Class);
                Trigger(m.Aircraft, m.Brain.Mind.Current == BehaviourId.Defend && m.Brain.LastDefence.Countermeasures);
                FireFromSlot(m, dt);
            }
            catch (Exception e)
            {
                if (m.OnGround)
                {
                    ControlWriter.Fly(m.Aircraft, new ControlOutput { Brake = 1f }, m.Profile.Class);
                    if (!m.Faults.Record(missionTime))
                    {
                        WingLog.Verbose($"[Wing] #{m.Number} ground step failed: {e.Message}");
                        return;
                    }
                    WingLog.Logger.LogError($"[Wing] #{m.Number} failed three times in 10 s on the ground; releasing it: {e}");
                    Release(m, null);
                    return;
                }
                if (m.Faults.Record(missionTime))
                {
                    WingLog.Logger.LogError($"[Wing] #{m.Number} failed three times in 10 s; handing it to the game's AI: {e}");
                    Release(m, null);
                }
                else WingLog.Verbose($"[Wing] #{m.Number} step failed: {e.Message}");
            }
            finally
            {
                aiTicks += Stopwatch.GetTimestamp() - start;
            }
        }

        private void StepGround(WingMember m, float dt)
        {
            m.NoFbwSeconds = 0f;

            WingFrame f = FrameOf(m);
            int slot = m.Brain.Slot;
            if (f != null && slot >= 0 && slot < f.Count)
                m.Ground.SetAir(new LimitContext
                {
                    FloorY = f.HasNearFloor[slot] ? f.NearFloorY[slot] : f.FloorY, NearFloorY = f.NearFloorY[slot], CollisionBias = f.Bias[slot],
                });
            ControlOutput o = m.Ground.Step(m.Last, m.Profile, m.Brain.Pipeline, missionTime, dt, Events, m.Seat);
            m.GroundOutput = o;
            ControlWriter.Fly(m.Aircraft, o, m.Profile.Class);
            LogLongStop(m);
            TraceRoll(m);
            if (m.Ground.TakeRelocation(out WingPose to)) SafeRelocate.Move(m.Aircraft, to);
            if (m.Ground.Phase == GroundPhase.Aborted)
            {
                Release(m, "could not take off");
                return;
            }
            if (m.Recovery != null)
            {
                StepRecoveryGround(m);
                if (m.Released) return;
            }
            bool climbing = m.Ground.Phase == GroundPhase.ClimbOut || m.Ground.Done;
            if (climbing && m.Last.RadarAlt > GearUpHeight && m.Aircraft.gearState != LandingGear.GearState.LockedRetracted)
                m.Aircraft.SetGear(false);
            if (!m.Ground.Done) return;
            m.Brain.Track(m.Last, o, m.Profile);
            m.Brain.FormUp(missionTime, Events);
            WingLog.Logger.LogInfo($"[Wing] #{m.Number} airborne from the field; rejoining");
            AirborneAfterGround(m);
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

            if (Planner.Active) Order(WingTask.Form());
            m.Released = true;
            m.Ground?.Leave();
            m.Recovery?.Leave();
            if (m.Aircraft != null)
            {
                WingPilotRoster.Retire(m.Aircraft.persistentID, true);
                WingLedger.Forget(m.Aircraft);
            }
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
            Pilot p = AircraftReadout.PrimaryPilot(a);
            if (NativeLandingBridge.Landing(p))
            {
                NativeLandingBridge.Deregister(NativeLandingBridge.Field(p), a);
                NativeLandingBridge.LeavePad(p, a);
            }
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

        public void Release(WingMember m, string why)
        {
            if (m.Released) return;
            m.Released = true;

            bool settledDown = m.Settle != null && m.Last.RadarAlt < 5f;
            m.Settle = null;
            m.Job = null;
            EndDefence(m);
            ReleasePad(m);
            bool despawn = settledDown || (m.Ground != null && m.Ground.DespawnOnRelease(m.Last));
            m.Ground?.Leave();
            if (despawn && m.Aircraft != null && !m.Aircraft.disabled)
            {
                ControlWriter.Fly(m.Aircraft, new ControlOutput { Brake = 1f }, m.Profile.Class);
                m.Aircraft.ReturnToInventory();
                WingLog.Logger.LogInfo($"[Wing] #{m.Number} returned to the reserve from the field{(why != null ? ": " + why : "")}");
                return;
            }
            if (why != null) WingLog.Logger.LogInfo($"[Wing] #{m.Number} released to the game's AI: {why}");
            Pilot p = m.Pilot;
            PilotBaseState combat = p != null ? NativeCombatState(p) : null;
            if (combat != null && !p.dead && ReferenceEquals(p.currentState, m.State)) p.SwitchState(combat);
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

        public void SetAnchor(Aircraft a)
        {
            if (Planner.Active) Order(WingTask.Form());
            Anchor = a;
            Escorting = false;
            WingLog.Logger.LogInfo(a != null
                ? $"[Wing] forming on {a.definition.unitName} '{a.unitName}'"
                : "[Wing] forming on the player");
            TrackLeader();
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

        private static Airbase[] fieldCache;
        private static float fieldCacheAt;

        internal static Airbase[] AllFields()
        {
            bool stale = fieldCache == null || fieldCache.Length == 0 || UnityEngine.Time.realtimeSinceStartup - fieldCacheAt > 30f;
            if (!stale) foreach (Airbase a in fieldCache) if (a == null) { stale = true; break; }
            if (stale)
            {
                fieldCache = UnityEngine.Object.FindObjectsOfType<Airbase>();
                fieldCacheAt = UnityEngine.Time.realtimeSinceStartup;
            }
            return fieldCache;
        }

        public static List<Airbase> FriendlyFields(Aircraft from)
        {
            var fields = new List<Airbase>();
            if (from == null) return fields;
            foreach (Airbase a in AllFields())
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
            if (fields.Count == 0 || ProfileReader.ClassOf(type ?? caller.definition) != AirframeClass.FixedWing) return fields.Count > 0 ? fields[0] : null;
            return fields.Find(b => OnDeck(caller, b)) ?? fields.Find(b => !b.AttachedAirbase) ?? fields[0];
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

        private void FrameFor(float time, float dt)
        {
            if (time == frameTime) return;

            if (!float.IsNaN(frameTime) && time - frameTime > SensorGapSeconds)
            {
                leaderSensor.Restart();
                foreach (WingMember x in Members) x.Sensor.Restart();

                Wing?.ResetLeader();
                for (int e = 1; e < ElementRoster.MaxElements; e++) wings[e]?.ResetLeader();
            }
            frameTime = time;

            Settings.ForgetEmpty(Roster);
            for (int e = 1; e < ElementRoster.MaxElements; e++)
            {
                WingPlanner p = planners[e];
                if (!Roster.InUse(e))
                {
                    if (p != null && (p.Active || p.Lead != null))
                    {
                        p.Reset();
                        wings[e]?.SetFormation(Selection.Current, Selection.SpacingMetres);
                    }
                    continue;
                }
                if (p == null || !p.Active) MergeElement(e);
            }
            FieldRegistry.Step(dt, this);
            foreach (WingMember m in Members)
                if (!m.Released && (object)m.Aircraft != null && m.Aircraft != null) m.Last = m.Sensor.Read(m.Aircraft, dt);
            AnchorSample leader = SampleAnchor(dt);
            for (int e = 0; e < ElementRoster.MaxElements; e++)
            {
                if (!Roster.InUse(e)) continue;
                FormationWing wing = WingOf(e);
                if (wing == null) continue;

                wing.SetFormation(wing.Frame.Definition, Selection.SpacingMetres * WingDoctrineRules.SpacingScale(DoctrineOf(e).Interval));
                int n = 0, o = 0;
                foreach (WingMember m in Members)
                {
                    if (ElementOf(m) == e)
                    {
                        m.Brain.Slot = n;
                        m.Brain.Seat = m.Seat;
                        inputs[n++] = Input(m);
                    }
                    else if (o < others.Length)
                        others[o++] = new CollisionBody
                        {
                            Pos = m.Last.Pos, Vel = m.Last.Vel, Radius = m.Profile.MaxRadius, Rank = CollisionRank(m), Ignored = m.OnGround,
                        };
                }

                if (e > 0)
                    wing.Update(PlannerOf(e).Sample(), true, PlayerBody(), inputs, n, others, o, floor.Value, Clearance,
                        AnchorRadius(AnchorKind.Aircraft), dt);
                else if (Planner.Active)
                {
                    AnchorSample player = PlayerBody();
                    wing.Update(leader, true, player, inputs, n, others, o, floor.Value, Clearance, AnchorRadius(leader.Kind), dt);
                }
                else
                {
                    wing.Update(leader, false, default, inputs, n, others, o, floor.Value, Clearance, AnchorRadius(leader.Kind), dt);
                }
            }
        }

        private WingMemberInput Input(WingMember m) => new WingMemberInput
        {
            State = m.Last,
            Capability = new MemberCapability
            {
                MaxSpeed = m.Profile.Class == AirframeClass.Rotary ? m.Profile.CruiseSpeed
                    : m.Brain.AfterburnerAllowed && m.Profile.HasAfterburner ? m.Profile.MaxSpeed : m.Profile.MilSpeed,
                MinSpeed = m.Profile.MinimumSpeed(1f),
            },
            Radius = m.Profile.MaxRadius,
            NearFloorY = m.NearFloorY,
            HasNearFloor = !float.IsNaN(m.NearFloorY),
            OwnFloorY = m.OwnFloor.Value,
            HasOwnFloor = !float.IsNaN(m.OwnFloor.Value),
            Role = m.Brain.Roles.Current,
            Id = m.Id,
            Grounded = m.OnGround,
            Away = m.Engaged || m.Recovery != null || m.Settle != null
                || m.Brain.Mind.Current == BehaviourId.Defend || m.Brain.Mind.Current == BehaviourId.React,
            Rank = CollisionRank(m),
        };

        private static int CollisionRank(WingMember m) => m.Engaged || Landing(m) ? -1 : m.Seat + 1;

        public WingFrame FrameOf(WingMember m) => WingOf(ElementOf(m))?.Frame ?? Wing?.Frame;

        public int ElementOf(WingMember m) => (object)m.Aircraft != null ? Roster.ElementOf(m.Aircraft.persistentID.Id) : 0;

        public WingPlanner PlannerOf(int e) => e == 0 ? Planner : planners[e] ?? (planners[e] = new WingPlanner(e));

        private FormationWing WingOf(int e)
        {
            if (e == 0) return Wing;
            if (wings[e] == null && Selection != null)
            {
                wings[e] = new FormationWing(ShapeOf(e), Selection.SpacingMetres);
                wings[e].Solver.StackOffset = Wing != null ? Wing.Solver.StackOffset : 0f;
            }
            return wings[e];
        }

        private void AssignSlots()
        {
            for (int e = 0; e < ElementRoster.MaxElements; e++)
            {
                int k = 0;
                foreach (WingMember m in Members)
                {
                    if (ElementOf(m) != e) continue;
                    m.Brain.Slot = k++;
                    m.Brain.Seat = m.Seat;
                }
            }
        }

        public void MergeElement(int e, TransitionReason reason = TransitionReason.Commanded)
        {
            if (e <= 0) return;

            PlannerOf(e).Apply(WingTask.Form(), Snapshot(e), missionTime, Events, reason);
            Settings.Forget(e);
            wings[e]?.SetFormation(Selection.Current, Selection.SpacingMetres);
            Roster.Merge(e);
            AssignSlots();
            WingLog.Logger.LogInfo($"[Wing] element {ElementRoster.Letter(e)} rejoined A");
        }

        private void ResetElements()
        {
            Roster = new ElementRoster();
            Settings.Clear();
            for (int e = 1; e < ElementRoster.MaxElements; e++)
            {
                wings[e] = null;
                planners[e] = null;
            }
        }

        private static bool Flying(Aircraft a) =>
            a != null && !a.disabled && a.pilots != null && a.pilots.Length > 0 && !a.pilots[0].dead && !a.pilots[0].ejected;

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
                if ((object)before != null && (object)LeaderUnit != null && !Planner.Active) Wing?.ResetLeader();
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
                bool ours = ReferenceEquals(m.Pilot.currentState, m.State) ||
                            (m.Recovery != null && m.Recovery.Phase == RecoveryPhase.Landing && NativeLandingBridge.Landing(m.Pilot)) ||
                            (m.Engaged && InNativeCombat(m));
                if (!m.Released && m.Alive && ours) continue;
                m.Ground?.Leave();
                m.Recovery?.Leave();
                RestoreRadar(m);
                Unlist(m);
                ReleasePad(m);
                RetirePilot(m);

                Events.Push(new WingEvent
                {
                    Time = missionTime, Member = m.Seat, Kind = WingEventKind.MemberLost, Reason = LossOf(m), Element = (byte)ElementOf(m),
                    Id = (object)m.Aircraft != null ? m.Aircraft.persistentID.Id : 0u,
                });
                if ((object)m.Aircraft != null)
                {
                    Roster.Remove(m.Aircraft.persistentID.Id);
                    Settings.Members.Forget(m.Aircraft.persistentID.Id);
                }
                Members.RemoveAt(i);
                changed = true;
                WingLog.Logger.LogInfo($"[Wing] #{m.Number} left the wing: {LeaveReason(m, ours)}");
            }
            if (!changed) return;

            if (Members.Count == 0 && Wing != null) Wing.Solver.ResetStack();
            for (int i = 0; i < Members.Count; i++)
            {
                Members[i].Seat = i;
                Events.Seat(i, (object)Members[i].Aircraft != null ? Members[i].Aircraft.persistentID.Id : 0u);
            }
            AssignSlots();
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

        public static float LongStopSeconds = 15f;

        private void TraceRoll(WingMember m)
        {
            if (m.Ground.Phase != GroundPhase.Roll || missionTime < m.RollTraceAt) return;
            m.RollTraceAt = missionTime + 1f;
            m.Ground.RunwayError(m.Last.Pos, m.Last.Fwd, out float heading, out float lateral);
            var inputs = m.Aircraft.GetInputs();
            WingLog.Verbose($"[Ground] roll t={missionTime:0.0} #{m.Number} v {m.Last.Speed:0.0} heading {heading:0.0} off centreline {lateral:0.0} m, " +
                                  $"yaw {inputs.yaw:0.00} pitch {inputs.pitch:0.00} throttle {m.Last.Throttle:0.00} brake {inputs.brake:0.00}, " +
                                  $"radar {m.Last.RadarAlt:0.0}, bank {m.Last.BankDeg:0.0}, yaw rate {m.Last.R * 57.2958f:0.0} deg/s");
        }

        private void LogLongStop(WingMember m)
        {
            GroundPhase phase = m.Ground.Phase;
            bool taxiing = phase == GroundPhase.TaxiOut || phase == GroundPhase.HoldShort || phase == GroundPhase.TaxiIn ||
                phase == GroundPhase.LineUp || phase == GroundPhase.Roll;
            if (!taxiing || m.Last.Speed > 0.5f)
            {
                m.StoppedSince = float.NaN;
                m.StopLogged = false;
                return;
            }
            if (float.IsNaN(m.StoppedSince)) m.StoppedSince = missionTime;
            if (m.StopLogged || missionTime - m.StoppedSince < LongStopSeconds) return;
            m.StopLogged = true;
            WingLog.Verbose($"[Ground] #{m.Number} stopped {LongStopSeconds:0} s in {phase} at ({m.Last.Pos.X:0}, {m.Last.Pos.Z:0}): " +
                                  $"{m.Ground.Stop}{(m.Ground.StopWho >= 0 ? " (member " + NumberOf(m.Ground.StopWho) + ")" : "")}; " +
                                  $"command {m.Ground.LastCommand.Speed:0.0} m/s{(m.Ground.LastCommand.Stop ? " stop" : "")} curvature {m.Ground.LastCommand.Curvature:0.000}/m, " +
                                  $"yaw {m.Aircraft.GetInputs().yaw:0.00}, " +
                                  $"{m.Ground.StopDistance:0} m to the stop, throttle {m.Last.Throttle:0.00}, brake {m.Aircraft.GetInputs().brake:0.00}, " +
                                  $"radar {m.Last.RadarAlt:0.0}, pitch {m.Last.PitchDeg:0.0}, bank {m.Last.BankDeg:0.0}, gear {m.Aircraft.gearState}; " +
                                  StopDiagnostics(m.Aircraft));
        }

        private static string StopDiagnostics(Aircraft a)
        {
            float thrust = 0f, max = 0f, rpm = -1f, thrustN = 0f, maxN = 0f;
            int n = 0;

            if (a.engineStates != null) foreach (IEngine e in a.engineStates)
            {
                if (e == null) continue;
                if (e is IPowerSource ps) { thrust += ps.GetPower(); max += ps.GetMaxPower(); }
                thrustN += e.GetThrust(); maxN += e.GetMaxThrust();

                if (rpm < 0f) rpm = e.GetRPMRatio();
                n++;
            }
            string etype = "none";
            if (a.engineStates != null) foreach (IEngine e in a.engineStates) { if (e != null) { etype = e.GetType().Name; break; } }
            float fuel = 0f, cap = 0f; int tanks = 0;
            if (a.GetFuelTanks() != null) foreach (FuelTank t in a.GetFuelTanks()) { if (t == null) continue; tanks++; fuel += t.fuelMass; cap += t.GetCapacity(); }
            int gears = 0, gearsOff = 0;
            if (a.partLookup != null) foreach (UnitPart part in a.partLookup)
            {
                if (part == null) continue;
                LandingGear lg = part.GetComponentInChildren<LandingGear>();
                if (lg == null) continue;
                gears++;
                if (!lg.enabled) gearsOff++;
            }
            Rigidbody rb = a.rb;
            Pilot p = AircraftReadout.PrimaryPilot(a);
            ControlInputs i = a.GetInputs();
            return $"engines {n} power {thrust:0} of {max:0} rpm {rpm:0.00}; body kinematic {(rb != null && rb.isKinematic)} sleeping {(rb != null && rb.IsSleeping())} " +
                   $"v {(rb != null ? rb.velocity.magnitude : -1f):0.00} m/s mass {(rb != null ? rb.mass : -1f):0}; state {(p != null ? p.GetCurrentState() : "none")}; " +
                   $"inputs {i} etype {etype} fuel {fuel:0}/{cap:0} tanks {tanks} ign {a.Ignition} thr {thrustN:0}/{maxN:0}N gears {gears}({gearsOff} off)";
        }

        public static float GroundTraceSeconds = 10f;
        private float traceClock;
        private readonly HashSet<FieldTraffic> traced = new HashSet<FieldTraffic>();

        private void TraceGround()
        {
            traced.Clear();
            foreach (WingMember m in Members)
            {
                if (m.Released) continue;
                if (!m.OnGround)
                {
                    RecoveryPilot r = m.Recovery;
                    if (r != null && (r.Phase == RecoveryPhase.Approach || r.Phase == RecoveryPhase.Landing))
                    {
                        Vec3 pos = m.Aircraft.GlobalPosition().ToVec3();
                        Vec3 point = r.ApproachPoint(m.Last);
                        WingLog.Logger.LogInfo($"[Recovery] trace t={missionTime:0} #{m.Number} {r.Phase} to {r.Field.Field.Name}: " +
                                              $"{(point - pos).Horizontal.Length:0} m from the approach point, alt {pos.Y:0} " +
                                              $"(point {point.Y:0}), radar {m.Aircraft.radarAlt:0}, v {m.Aircraft.speed:0}, holding {r.Holding}, " +
                                              $"tries {r.FailedLandings}, state {m.Pilot?.currentState?.GetType().Name ?? "none"} " +
                                              $"{NativeLandingBridge.Mode(m.Pilot)}");
                    }
                    else if (r == null && m.Profile.Class != AirframeClass.FixedWing && (object)m.Aircraft != null)

                        WingLog.Logger.LogInfo($"[Wing] rotor trace t={missionTime:0} #{m.Number} {m.Brain.Mind.Current} alt {m.Last.Pos.Y:0} radar " +
                                              $"{m.Last.RadarAlt:0} vy {m.Last.Vel.Y:0.0} tas {m.Last.Tas:0} rpm {m.Last.RotorRpm:0.000} collective " +
                                              $"{m.Aircraft.GetInputs().throttle:0.00}{Vertical(m)}");
                    continue;
                }
                GroundPilot g = m.Ground;
                WingLog.Logger.LogInfo($"[Ground] trace t={missionTime:0} #{m.Number} id {m.Id} {g.Phase} stop={g.Stop}" +
                                      $"{(g.StopWho >= 0 ? " (" + NumberOf(g.StopWho) + ")" : "")} at ({m.Last.Pos.X:0}, {m.Last.Pos.Z:0}) " +
                                      $"v {m.Last.Speed:0.0} alt {m.Last.RadarAlt:0.0} throttle {m.GroundOutput.Throttle:0.00} brake {m.GroundOutput.Brake:0.0}" +
                                      (m.Profile.Class != AirframeClass.FixedWing
                                          ? $" rpm {m.Last.RotorRpm:0.00} roof {g.RoofOverhead} exited {g.ExitedHangar}{Vertical(m)}" : ""));
                if (traced.Add(g.Field)) WingLog.Logger.LogInfo($"[Ground] trace {g.Field.Field.Name}: {g.Field.Describe()}");
            }
        }

        private static string Vertical(WingMember m)
        {
            RotaryController c = m.Brain.Pipeline is TiltwingPipeline tw ? tw.Rotary.Controller
                : m.Brain.Pipeline is RotaryPipeline rp ? rp.Controller : null;
            string mode = m.Brain.Pipeline is TiltwingPipeline t ? " " + t.Mode.ToString().ToLowerInvariant() : "";
            string tilt = "";
            TiltWingController nacelles = m.Profile.Class == AirframeClass.Tiltwing ? m.Aircraft.GetComponentInChildren<TiltWingController>() : null;
            if (nacelles != null) tilt = $" nacelles {nacelles.GetWingAngle():0.00} of {nacelles.GetLowerAngleLimit():0.00}..{nacelles.GetUpperAngleLimit():0.00}";
            return c == null ? mode + tilt : $"{mode} trim {c.Trim:0.00} hover {m.Profile.HoverCollective:0.00} ceiling {c.CollectiveCeiling:0.00}{tilt}";
        }

        private string NumberOf(int id)
        {
            foreach (WingMember x in Members)
                if (x.Id == id) return "#" + x.Number;
            return "id " + id;
        }

        private void Probe(float dt)
        {
            bool any = false;
            float raw = 0f;
            if (Planner.Active || Alive(LeaderUnit))
            {
                AnchorSample l = SampleAnchor(0f);
                raw = TerrainProbe.LookAhead(l.Pos, l.Vel);

                if (Planner.Active) raw = Math.Max(raw, TerrainProbe.LookAheadFar(l.Pos, l.Vel));
                any = true;
            }
            for (int i = 0; i < Members.Count; i++)
            {
                WingMember m = Members[i];
                if (!m.Alive) continue;
                float own = TerrainProbe.LookAhead(m.Last.Pos, m.Last.Vel, out float near);
                m.NearFloorY = near;
                m.OwnFloor.Update(own, dt);
                raw = Math.Max(raw, own);
                any = true;
            }
            if (any) floor.Update(raw, dt);
        }

        private void LogEvents()
        {
            long fresh = Math.Min(Events.Total - eventsLogged, Events.Count);
            for (int i = Events.Count - (int)fresh; i < Events.Count; i++)
            {
                WingEvent e = Events[i];
                if (e.Kind >= WingEventKind.TaskStarted && e.Kind <= WingEventKind.WaypointReached)
                {
                    string task = string.Format(CultureInfo.InvariantCulture, "[Wing] t={0:0.0} task {1} {2} ({3})", e.Time, e.Task, e.Kind, e.Reason);
                    if (e.Kind == WingEventKind.TaskFailed) WingLog.Logger.LogInfo(task);
                    else WingLog.Verbose(task);
                    continue;
                }
                bool notable = e.Kind == WingEventKind.MemberLost || e.Kind == WingEventKind.DepartureAborted || e.Kind == WingEventKind.LandingFailed;
                if (notable || WingSettings.Instance.VerboseLogging.Value)
                    WingLog.Logger.LogInfo(string.Format(CultureInfo.InvariantCulture, "[Wing] t={0:0.0} #{1} {2} {3}->{4} ({5})",
                        e.Time, e.Member + 2, e.Kind, e.From, e.To, e.Reason));
            }
            eventsLogged = Events.Total;
        }
    }
}
