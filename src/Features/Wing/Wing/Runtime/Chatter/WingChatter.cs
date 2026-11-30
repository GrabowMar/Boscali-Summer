using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using BoscaliSummer.Core.Chatter;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Flight.Game;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Wing.Configuration;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Chatter;
using BoscaliSummer.Features.Wing.Domain.Combat;
using BoscaliSummer.Features.Wing.Domain.Flight;
using BoscaliSummer.Features.Wing.Domain.Personnel;
using BoscaliSummer.Features.Wing.Runtime.Personnel;

namespace BoscaliSummer.Features.Wing.Runtime.Chatter
{
    internal sealed class WingChatter : IWingService
    {
        private const float QuietAfterUrgent = 25f, AfterCombatSeconds = 180f, LossSeconds = 300f, AwacsCoverSeconds = 30f, EngageAskSeconds = 180f,
            OpsMinSeconds = 360f, OpsMaxSeconds = 540f, OpsRetrySeconds = 30f;

        // Read by FlightNets: while a wingman flies, the wing (not AWACS) makes the missile calls.
        private const string WingAirborne = "wingairborne";

        public static WingChatter Instance { get; private set; }

        public string Name => "Radio";
        public ContactWatch Contacts { get; } = new ContactWatch();

        private readonly Dictionary<int, ChatterSpeaker> speakers = new Dictionary<int, ChatterSpeaker>();
        private readonly List<ChatterSpeaker> free = new List<ChatterSpeaker>();
        private readonly ContactSample[] samples = new ContactSample[ContactWatch.Capacity];
        private readonly Unit[] units = new Unit[ContactWatch.Capacity];
        private readonly Vec3[] tracked = new Vec3[ContactWatch.Capacity];
        private readonly int[] report = new int[4];
        private static readonly int[] NoReport = Array.Empty<int>();

        private IChatter chatter;
        private ChatterDirector listening;
        private WingEventRing ring;
        private EventCursor cursor;
        private bool active;
        private float contactClock, nextExchange, lossAt = float.NegativeInfinity, combatAt = float.NegativeInfinity;
        private float lastEngageAsk = float.NegativeInfinity;
        private int asks;

        private string pendingKey, pendingEvent;
        private Aircraft sixFor;
        private MissileWarning sixWarning;

        public WingChatter()
        {
            Instance = this;
        }

        internal void ReleaseInstance() { if (Instance == this) Instance = null; }

        public void Activate()
        {
            active = true;
            WingPilotRoster.Killed -= OnKill;
            WingPilotRoster.Killed += OnKill;
            speakers.Clear();
            Contacts.Clear();
            pendingKey = null;
            ring = WingService.Instance?.Events;
            cursor.Seen = ring?.Total ?? 0;
            contactClock = 0f;
            lossAt = combatAt = lastEngageAsk = float.NegativeInfinity;
            sixFor = null;
            sixWarning = null;
            nextExchange = Time.time + UnityEngine.Random.Range(OpsMinSeconds, OpsMaxSeconds);
        }

        public void Deactivate()
        {
            active = false;
            WingPilotRoster.Killed -= OnKill;
            Listen(null);
            chatter?.Director.CancelExchange();
            chatter?.Director.Conditions.Remove(WingAirborne);
            sixFor = null;
            sixWarning = null;
            speakers.Clear();
            ring = null;
        }

        public void FixedTick(float dt) { }

        public void Tick(float dt)
        {
            WingService wing = WingService.Instance;
            if (wing == null || !Radio()) return;
            if (!ReferenceEquals(ring, wing.Events))
            {
                ring = wing.Events;
                cursor.Seen = 0;
            }
            float now = chatter.Now;
            while (cursor.Next(ring, out WingEvent e)) Publish(wing, e, now);
            if ((contactClock += dt) < 1f) return;
            contactClock = 0f;
            CallContacts(wing, now);
            AskSix(wing);
            TickTalk(wing, now);
        }

        private bool Radio()
        {
            // Looked up every time: the Chatter module may be rolled back and reinstalled mid-session.
            if (!ModuleServices.TryGet(out IChatter live)) { chatter = null; Listen(null); return false; }
            chatter = live;
            Listen(chatter.Director);
            return true;
        }

        private void Listen(ChatterDirector director)
        {
            if (ReferenceEquals(listening, director)) return;
            if (listening != null) listening.Aired -= OnAired;
            listening = director;
            if (listening != null) listening.Aired += OnAired;
        }

        private void OnAired(ChatterAired line)
        {
            if (pendingKey != null && line.Event == pendingEvent) pendingKey = null;
        }

        private bool Allows(ChatterChannel channel)
        {
            Func<ChatterChannel, bool> enabled = chatter.Director.ChannelEnabled;
            return enabled == null || enabled(channel);
        }

        private ChatterSpeaker SpeakerFor(WingMember m)
        {
            if (m == null) return null;
            if (!speakers.TryGetValue(m.Id, out ChatterSpeaker s))
            {
                WingMember member = m;
                speakers[m.Id] = s = new ChatterSpeaker("wing:" + m.Id.ToString(CultureInfo.InvariantCulture), ChatterNet.Wing, "#" + m.Number)
                {
                    CanTalk = () => active && member.Alive && !member.Released,
                };
            }
            WingPilot pilot = WingPilotRoster.Of(m);
            s.Callsign = pilot != null && !string.IsNullOrEmpty(pilot.Callsign) ? pilot.Callsign : "#" + m.Number.ToString(CultureInfo.InvariantCulture);
            s.Persona = ChatterPersonas.Key(pilot != null ? pilot.Persona : ChatterPersona.Veteran);
            string tag = pilot == null ? null : string.IsNullOrWhiteSpace(pilot.DialogueTag) ? pilot.Callsign : pilot.DialogueTag;
            s.Character = string.IsNullOrWhiteSpace(tag) ? null : tag.Trim().ToLowerInvariant();
            return s;
        }

        private static WingMember MemberOf(WingService wing, int seat)
        {
            WingMember first = null;
            foreach (WingMember m in wing.Members)
            {
                if (m.Released || !m.Alive) continue;
                if (m.Seat == seat) return m;
                if (first == null) first = m;
            }
            return first;
        }

        private bool Raise(WingMember m, string evt, string key = null, params (string, string)[] facts)
        {
            ChatterSpeaker s = SpeakerFor(m);
            if (s == null || chatter == null) return false;
            return chatter.Raise(evt, s, key ?? (WingCues.WingWide(evt) ? evt : null), facts);
        }

        private void Publish(WingService wing, in WingEvent e, float now)
        {
            if (e.Kind == WingEventKind.MemberLost) lossAt = now;
            string evt = EventOf(e);
            if (evt == null) return;
            WingMember speaker = MemberOf(wing, e.Member);
            if (speaker == null) return;
            // Launch chatter comes from the first wingman only; the rest roll out silently.
            if ((WingCues.Launch(evt) || evt == WingCues.Rolling || evt == WingCues.Airborne) && !ReferenceEquals(speaker, MemberOf(wing, int.MinValue))) return;
            bool said;
            if (evt == WingCues.Joker)
                said = Raise(speaker, evt, null, ("n", Math.Max(1, (int)Math.Ceiling(speaker.Bingo.SecondsToBingo / 60f)).ToString(CultureInfo.InvariantCulture)));

            else if (evt == WingCues.AirframeLost || evt == WingCues.Ejected)
                said = Raise(speaker, evt, evt + ":" + e.Member, ("n", (e.Member + 2).ToString(CultureInfo.InvariantCulture)));
            else if (evt == WingCues.Maneuvering) said = Raise(speaker, evt, null, ("detail", ManeuverWords(speaker.Brain.Reaction.Kind)));
            else said = Raise(speaker, evt);

            // The tower repeats a takeoff roll only when the wingman's own call did not go out.
            if (evt == WingCues.Rolling && !said) TowerCall(speaker, "tower.wingrolling");
            else if (evt == WingCues.Down) TowerCall(speaker, "tower.wingdown");
        }

        private void TowerCall(WingMember m, string evt)
        {
            if (chatter == null || m.Aircraft == null) return;
            ChatterSpeaker tower = chatter.NearTower(m.Aircraft.transform.position);
            if (tower != null) chatter.Raise(evt, tower, evt + ":" + m.Id.ToString(CultureInfo.InvariantCulture), ("who", SpeakerFor(m).Callsign));
        }

        private static string EventOf(in WingEvent e)
        {
            switch (e.Kind)
            {
                case WingEventKind.BehaviourChanged:

                    if (e.To == BehaviourId.React) return WingCues.Maneuvering;
                    if (e.From == BehaviourId.React && e.Reason == TransitionReason.ManeuverDone) return WingCues.ManeuverDone;
                    if (e.Reason == TransitionReason.MissileInbound) return WingCues.Panic;
                    if (e.Reason == TransitionReason.MissileClear) return WingCues.DefensiveClear;
                    return null;
                case WingEventKind.Engaged: return WingCues.Engaging;
                case WingEventKind.Disengaged:
                    switch (e.Reason)
                    {
                        case TransitionReason.Winchester:
                            return WingSettings.Instance.AfterWinchester.Value == WinchesterAction.Rejoin ? WingCues.OutOfAmmo : WingCues.Winchester;
                        case TransitionReason.Outnumbered: return WingCues.FallingBack;
                        case TransitionReason.Leash:
                        case TransitionReason.NoTarget:
                        case TransitionReason.Commanded: return WingCues.Rejoining;
                        default: return null;
                    }
                case WingEventKind.Joker: return WingCues.Joker;
                case WingEventKind.Bingo: return WingCues.Bingo;
                case WingEventKind.FallingBehind: return WingCues.FallingBehind;
                case WingEventKind.GcasActivated: return WingCues.PullUp;
                case WingEventKind.CollisionEmergency: return WingCues.BreakOff;

                case WingEventKind.AnchorLost: return WingCues.EscortLost;
                case WingEventKind.Taxiing: return WingCues.Taxiing;
                case WingEventKind.HoldingShort: return WingCues.HoldingShort;
                case WingEventKind.LiningUp: return WingCues.LiningUp;
                case WingEventKind.Rolling: return WingCues.Rolling;
                case WingEventKind.Airborne: return WingCues.Airborne;
                case WingEventKind.Landed: return WingCues.Down;
                case WingEventKind.LandingFailed: return WingCues.GoAround;
                case WingEventKind.TaskStarted: return WingCues.Copy;
                case WingEventKind.TaskCompleted: return WingCues.TaskDone;
                case WingEventKind.TaskFailed: return WingCues.Unable;
                case WingEventKind.MemberLost:
                    return e.Reason == TransitionReason.Killed ? WingCues.AirframeLost : e.Reason == TransitionReason.Ejected ? WingCues.Ejected : null;
                case WingEventKind.Damaged: return WingCues.Damaged;

                case WingEventKind.Winchester: return WingCues.OutOfAmmo;
                default: return null;
            }
        }

        private static string ManeuverWords(ReactionKind kind)
        {
            switch (kind)
            {
                case ReactionKind.BreakLeft: return "break left";
                case ReactionKind.BreakRight: return "break right";
                case ReactionKind.PullUp: return "pull up";
                case ReactionKind.Split: return "split";
                default: return "maneuver";
            }
        }

        public void Shot(WingMember m, bool air, bool infrared, bool antiRadar, string targetType)
        {
            if (active && Radio()) Raise(m, WingCues.Shot(air, infrared, antiRadar), null, ("target", targetType));
        }

        private void OnKill(Aircraft shooter, uint victimId, string victimType)
        {
            WingMember m = WingService.Instance?.MemberOf(shooter);
            if (!active || m == null || m.Released || !Radio()) return;
            Raise(m, WingCues.Splash, "splash:" + victimId.ToString(CultureInfo.InvariantCulture), ("target", victimType));
        }

        public bool BogeyDope(WingService w, out string answer)
        {
            WingMember speaker = null;
            foreach (WingMember m in w.Members)
                if (!m.Released && m.Alive && !m.OnGround) { speaker = m; break; }
            if (!active || !Radio())
            {
                answer = "No radio";
                return false;
            }

            ChatterSpeaker awacs = speaker == null ? chatter.Station(ChatterNet.Awacs, ChatterStations.Awacs) : null;

            string key = "bogeydope:" + (++asks).ToString(CultureInfo.InvariantCulture);
            if (w.NearestAirThreat(w.Player, out Vec3 pos, out Vec3 vel, out string type))
            {
                string bra = Bra.Format(w.Player.GlobalPosition().ToVec3(), pos, vel, PlayerSettings.unitSystem == PlayerSettings.UnitSystem.Imperial);
                answer = "Bogey dope, " + bra + ". " + type + ".";
                if (string.IsNullOrEmpty(type)) type = "bandit";
                return awacs != null ? chatter.Raise("awacs.bogeydope", awacs, key, ("bra", bra), ("type", type))
                    : Raise(speaker, WingCues.BogeyDope, key, ("bra", bra), ("type", type));
            }
            answer = "Picture clean.";
            return awacs != null ? chatter.Raise("awacs.clean", awacs, key) : Raise(speaker, WingCues.Clean, key);
        }

        private void CallContacts(WingService wing, float now)
        {
            WingConfig cfg = WingSettings.Instance;
            Contacts.Ground = wing.Planner.Active && wing.Planner.Current.Scout;
            if ((!cfg.ContactCalls.Value && !Contacts.Ground) || !Allows(ChatterChannel.Wing)) return;

            if (pendingKey != null && chatter.Director.Pending == 0 && !chatter.Director.Busy(now)) pendingKey = null;
            int n = wing.KnownContacts(Contacts, cfg.ContactCalls.Value, samples, units, tracked);

            int k = Contacts.Update(samples, n, now, pendingKey != null ? NoReport : report);
            bool awacs = Allows(ChatterChannel.Awacs);
            for (int i = 0; i < k; i++)
            {
                int at = report[i];
                ContactSample c = samples[at];
                string evt = c.Air ? WingCues.Bandit : WingCues.Contact;
                string key = evt + ":" + c.Id.ToString(CultureInfo.InvariantCulture);
                // AWACS just called this contact (same key): the wing does not repeat it (it still counts as called).
                if (c.Air && awacs && chatter.Director.AiredWithin(key, now, AwacsCoverSeconds)) continue;
                Unit u = units[at];
                WingMember speaker = NearestFlying(wing, tracked[at]);
                if (speaker == null) continue;
                Vec3 from = wing.Player != null ? wing.Player.GlobalPosition().ToVec3() : speaker.Last.Pos;
                Vec3 vel = u.rb != null ? u.rb.velocity.ToVec3() : Vec3.Zero;
                string bra = Bra.Format(from, tracked[at], vel, PlayerSettings.unitSystem == PlayerSettings.UnitSystem.Imperial);
                string type = u.definition != null ? u.definition.unitName : u.unitName;
                // A refused call stays called: no retry loop.
                if (!Raise(speaker, evt, key, ("bra", bra), ("type", string.IsNullOrEmpty(type) ? "unknown" : type))) continue;
                pendingKey = key;
                pendingEvent = evt;
                if (c.Air) AskEngage(wing, speaker, now);
            }
        }

        private void AskEngage(WingService wing, WingMember m, float now)
        {
            if (now - lastEngageAsk < EngageAskSeconds) return;
            foreach (WingMember w in wing.Members) if (w.Engaged && !w.Released && w.Alive) return;
            ChatterSpeaker s = SpeakerFor(m);
            if (chatter.Ask(s, "wingask.engage", "wingask.engage",
                () =>
                {
                    if (!ModuleServices.TryGet<IWingOrders>(out var orders) || orders.Members == 0) return;
                    // The wing's own wing.engaging call is the acknowledgement.
                    orders.Engage();
                },
                () => chatter.Raise("wingask.engageno", s)))
                lastEngageAsk = now;
        }

        private void AskSix(WingService wing)
        {
            Aircraft player = wing.Player;
            if (player == null || player.disabled) return;
            if (!ReferenceEquals(sixFor, player))
            {
                sixFor = player;
                sixWarning = player.GetComponent<MissileWarning>();
            }
            MissileWarning warning = sixWarning;
            if (warning == null || warning.knownMissiles == null || warning.knownMissiles.Count == 0) return;
            WingMember m = NearestFlying(wing, player.GlobalPosition().ToVec3());
            if (m == null) return;
            ChatterSpeaker s = SpeakerFor(m);
            chatter.Ask(s, "wingask.six", "wingask.six",
                () =>
                {
                    if (!ModuleServices.TryGet<IWingOrders>(out var orders) || orders.Members == 0) return;
                    orders.ClearMySix();
                    chatter.Raise("wingask.sixyes", s);
                },
                () => chatter.Raise("wingask.sixno", s));
        }

        private static WingMember NearestFlying(WingService wing, Vec3 at)
        {
            WingMember best = null;
            float bestD = float.MaxValue;
            foreach (WingMember m in wing.Members)
            {
                if (m.Released || !m.Alive || m.OnGround) continue;
                float d = (m.Last.Pos - at).SqrLength;
                if (d >= bestD) continue;
                bestD = d;
                best = m;
            }
            return best;
        }

        private static bool FreeToTalk(WingMember member) => member != null && !member.Released && member.Alive &&
            !member.OnGround && member.Settle == null && !member.Engaged &&
            member.ThreatMissile == null && member.Last.Speed > 35f && member.Last.RadarAlt > 150f &&
            Math.Abs(member.Last.BankDeg) < 35f && Math.Abs(member.Last.PitchDeg) < 20f && member.Last.Nz < 2f &&
            member.Brain.Mind.Current != BehaviourId.Defend && member.Brain.Mind.Current != BehaviourId.React;

        private void TickTalk(WingService wing, float now)
        {
            ChatterDirector director = chatter.Director;
            bool combat = false, recovery = false, airborne = false;
            free.Clear();
            foreach (WingMember m in wing.Members)
            {
                if (m.Released || !m.Alive) continue;
                if (!m.OnGround) airborne = true;
                if (m.Engaged || m.ThreatMissile != null || m.Brain.Mind.Current == BehaviourId.Defend || m.Brain.Mind.Current == BehaviourId.React) combat = true;
                if (!FreeToTalk(m)) continue;
                if (m.Recovery != null) recovery = true;
                free.Add(SpeakerFor(m));
            }
            if (combat) combatAt = now;
            Set(director, "aftercombat", !combat && now - combatAt < AfterCombatSeconds);
            Set(director, "loss", now - lossAt < LossSeconds);
            Set(director, "recovery", recovery);
            Set(director, WingAirborne, airborne);
            if (combat)
            {
                director.CancelExchange();
                nextExchange = Math.Max(nextExchange, now + QuietAfterUrgent);
                return;
            }
            if (director.ExchangeRunning || now < nextExchange || director.Density == ChatterDensity.Minimal) return;
            bool flying = wing.Player != null && !wing.Player.disabled && wing.Player.rb != null && wing.Player.rb.velocity.sqrMagnitude > 1225f;
            if (!flying || director.Busy(now) || director.Pending > 0 || now - director.LastUrgent < QuietAfterUrgent) return;
            // wing.ops exchanges (ops and fuel checks); StartExchange itself requires Level Full.
            nextExchange = now + (director.StartExchange(now, free) ? UnityEngine.Random.Range(OpsMinSeconds, OpsMaxSeconds) : OpsRetrySeconds);
        }

        private static void Set(ChatterDirector director, string condition, bool on)
        {
            if (on) director.Conditions.Add(condition); else director.Conditions.Remove(condition);
        }
    }

    internal struct EventCursor
    {
        public long Seen;

        public bool Next(WingEventRing ring, out WingEvent e)
        {
            e = default;
            long oldest = ring.Total - ring.Count;
            if (Seen < oldest) Seen = oldest;
            if (Seen >= ring.Total) return false;
            e = ring[(int)(Seen - oldest)];
            Seen++;
            return true;
        }
    }
}
