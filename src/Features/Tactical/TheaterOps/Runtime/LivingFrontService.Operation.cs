using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.TheaterOps.Domain;

namespace BoscaliSummer.Features.TheaterOps.Runtime
{
    internal sealed partial class LivingFrontService
    {
        private bool SteeringAvailable => GroundFrontService.Active != null && GroundFrontService.Active.SteeringAvailable;
        private readonly GroundMark[] markBuffer = new GroundMark[ForcesBuilder.MaxMarks];

        private GroundReason RawGroundReason(FactionHQ hq) => GroundFrontService.Active != null ? GroundFrontService.Active.ReasonFor(hq) : GroundReason.Unknown;

        private void Debounce(FactionWar war)
        {
            GroundReason raw = RawGroundReason(war.HQ);
            if (raw == war.GroundPending) war.GroundShown = raw;
            war.GroundPending = raw;
        }

        private void Maintain(FactionWar war, float now)
        {
            if (now < war.FirstDealAt) return;
            vetoWar = war; vetoNow = now;
            war.Vetoes.Prune(now);
            LivingWarRules.Choose(war.Reads, war.Posture, new WarCapability(SteeringAvailable), isVetoed, ranked, out war.Tally, DefenceAgainst(war));

            int urgent = LivingWarRules.UrgentDefence(ranked, war.Deck, war.Active?.Key);
            string dropped = urgent >= 0 && war.Deck.Count >= DeckRules.Slots ? DeckRules.DropWeakest(war.Deck) : null;
            offers.Clear();
            if (urgent >= 0 && war.Deck.Count < DeckRules.Slots) offers.Add(new DeckOffer(ranked[urgent].Front.Key, ranked[urgent].Kind, ranked[urgent].Score));
            for (int i = 0; i < ranked.Count; i++)
                if (i != urgent && ranked[i].Front.Key != dropped) offers.Add(new DeckOffer(ranked[i].Front.Key, ranked[i].Kind, ranked[i].Score));
            DeckRules.Maintain(war.Deck, offers, war.Active?.Key, ref war.NextId, ref war.Revision);
            if (war.Deck.Count > 0 && war.FirstDeckAt < 0f) war.FirstDeckAt = now;
            if (war.Active != null || war.Deck.Count == 0) war.DeadlineArmed = false;
            else if (!war.DeadlineArmed)
            {
                war.DeadlineArmed = true;
                war.OfferDeadline = now + (HasHuman(war.HQ) ? LivingWarRules.StaffPickHumanSeconds : LivingWarRules.StaffPickAiSeconds);
            }
        }

        private void StaffPick(FactionWar war, float now)
        {
            if (war.Active != null || !war.DeadlineArmed || now < war.OfferDeadline || war.Deck.Count == 0) return;
            DeckCard card = war.Deck[Math.Max(0, DeckRules.Recommended(war.Deck))];
            PickCard(war, card.Id, card.Revision, default, true, true, now);
        }

        internal IntentReply ApplyIntent(FactionHQ hq, byte kind, int id, int revision, byte posture, IntentActor actor) =>
            ApplyOrder(hq, (war, now) => Apply(war, kind, id, revision, posture, actor, now));

        internal IntentReply ApplyDirectedOffensive(FactionHQ hq, float sx, float sz, float ox, float oz, IntentActor actor) =>
            ApplyOrder(hq, (war, now) => StartDirectedOffensive(war, sx, sz, ox, oz, actor, now));

        private IntentReply ApplyOrder(FactionHQ hq, Func<FactionWar, float, IntentReply> apply)
        {
            if (!Authoritative || MissionOver || hq == null || hq.faction == null || !wars.TryGetValue(hq.faction.factionName, out FactionWar war) ||
                war.HQ == null || !war.Faults.Healthy) return new IntentReply(TheaterCommandCode.NotAllowed);
            float now = Time.timeSinceLevelLoad;
            var reply = new IntentReply(TheaterCommandCode.Invalid);
            if (!Guard.Run(war.Faults, now, () =>
            {
                reply = apply(war, now);
                if (reply.Code == TheaterCommandCode.Accepted) Publish(war, now);
            }, LogFault, "command"))
                reply = new IntentReply(TheaterCommandCode.Invalid);
            return reply;
        }

        private IntentReply Apply(FactionWar war, byte kind, int id, int revision, byte posture, in IntentActor actor, float now)
        {
            switch (kind)
            {
                case 0: return PickCard(war, id, revision, actor, false, false, now);
                case 1: return CallOff(war, id, revision, actor, now);
                case 2: return SetPosture(war, posture, now);
                default: return new IntentReply(TheaterCommandCode.Invalid);
            }
        }

        private IntentReply PickCard(FactionWar war, int id, int revision, in IntentActor actor, bool byStaff, bool collected, float now)
        {
            DeckCard card = null;
            for (int i = 0; i < war.Deck.Count; i++)
                if (war.Deck[i].Id == id && war.Deck[i].Revision == revision) card = war.Deck[i];
            if (card == null) return new IntentReply(TheaterCommandCode.StaleChoice);
            Operation live = war.Active;
            if (live != null)
            {
                TheaterCommandCode? locked = PickLock.Check(live.PickedByStaff, now, live.LockUntil, live.PickedById, actor.Id, out float left);
                if (locked.HasValue) return new IntentReply(locked.Value, live.PickedBy, Mathf.Min(left, LivingWarRules.PickLockSeconds));
            }
            if (!collected) Collect(war, now);
            int at = -1;
            for (int i = 0; i < war.Reads.Count; i++) if (war.Reads[i].Key == card.Key) at = i;
            if (at < 0) return new IntentReply(TheaterCommandCode.StaleChoice);
            WarFrontRead read = war.Reads[at];
            vetoWar = war; vetoNow = now;
            float score = LivingWarRules.Evaluate(read, war.Posture, new WarCapability(SteeringAvailable), isVetoed(read), out TheaterOpKind kind, out _, DefenceAgainst(war));
            if (!(score > 0f) || kind != card.Kind) return new IntentReply(TheaterCommandCode.StaleChoice);

            if (live != null)
            {
                if (byStaff && !live.PickedByStaff) war.StaffOverrides++;
                EndOperation(war, TheaterOutcome.Redirected, TheaterWhy.None, now, "");
                war.Redirects++;
            }
            float hold = 0f;
            bool hasHold = Territory != null && Territory.TryGetHoldStrength(war.HQ.GetInstanceID(), read.X, read.Z, out hold);
            TheaterCarrier carrier = CarrierOf(read);
            string placeId = null;
            for (int i = 0; i < war.Candidates.Count; i++) if (war.Candidates[i].Key == read.Key) placeId = war.Candidates[i].PlaceId;
            war.Active = new Operation
            {
                Id = card.Id, Revision = ++war.Revision, Key = read.Key, Name = read.Name, PlaceId = placeId, Kind = kind, Source = read.Source,
                Carrier = carrier, CarrierBased = carrier == TheaterCarrier.Ground, InitialGround = read.ReachFriendlyGround,
                X = read.X, Z = read.Z, OriginX = read.X, OriginZ = read.Z, Started = now, InitialHold = hold, HoldNow = hold, HasHold = hasHold,
                PhaseSince = now, PickedByStaff = byStaff, PickedById = actor.Id, PickedBy = actor.Callsign,
                LockUntil = byStaff ? 0f : now + LivingWarRules.PickLockSeconds,
            };
            war.DeadlineArmed = false;
            if (byStaff) { war.StaffPicks++; war.StaffPickedAt = now; } else war.PilotPicks++;
            if (priority != null) priority.SetDirectedFix(war.HQ, read.Key, read.Name, read.X, read.Z);
            DirectNaval(war);
            string line = (byStaff ? "STAFF SELECTED " : "SELECTED ") + TheaterWords.Kind(kind) + " " + read.Name;
            war.Log.Add(line);
            Plugin.Logger?.LogInfo("Living Front " + war.HQ.faction.factionName + " " + line + (byStaff ? "" : " (" + actor.Callsign + ")"));
            Maintain(war, now);
            return new IntentReply(TheaterCommandCode.Accepted, "", byStaff ? 0f : LivingWarRules.PickLockSeconds);
        }

        private IntentReply StartDirectedOffensive(FactionWar war, float sx, float sz, float ox, float oz, in IntentActor actor, float now)
        {
            if (!DrawnPlan.Valid(sx, sz, ox, oz)) return new IntentReply(TheaterCommandCode.Invalid, "DRAW 1.5 TO 30 KM");
            Operation live = war.Active;
            if (live != null)
            {
                TheaterCommandCode? locked = PickLock.Check(live.PickedByStaff, now, live.LockUntil, live.PickedById, actor.Id, out float left);
                if (locked.HasValue) return new IntentReply(locked.Value, live.PickedBy, Mathf.Min(left, LivingWarRules.PickLockSeconds));
            }
            Collect(war, now);
            int at = -1;
            float best = DrawnPlan.SnapMetres * DrawnPlan.SnapMetres;
            for (int i = 0; i < war.Reads.Count; i++)
            {
                if (!war.Reads[i].Live) continue;
                float d = Scalar.Distance2DSquared(sx, sz, war.Reads[i].X, war.Reads[i].Z);
                if (d < best) { best = d; at = i; }
            }
            if (at < 0) return new IntentReply(TheaterCommandCode.StaleChoice, "START ON A FRONT");
            WarFrontRead read = war.Reads[at];
            float hold = 0f;
            bool hasHold = Territory != null && Territory.TryGetHoldStrength(war.HQ.GetInstanceID(), ox, oz, out hold);
            TheaterOpKind kind = DrawnPlan.KindAt(hasHold, hold);

            if (live != null)
            {
                EndOperation(war, TheaterOutcome.Redirected, TheaterWhy.None, now, "");
                war.Redirects++;
            }
            TheaterCarrier carrier = CarrierOf(read);
            string placeId = null;
            for (int i = 0; i < war.Candidates.Count; i++) if (war.Candidates[i].Key == read.Key) placeId = war.Candidates[i].PlaceId;
            war.Active = new Operation
            {
                Id = war.NextId++, Revision = ++war.Revision, Key = read.Key, Name = read.Name, PlaceId = placeId, Kind = kind, Source = read.Source,
                Carrier = carrier, CarrierBased = carrier == TheaterCarrier.Ground, InitialGround = read.ReachFriendlyGround, Drawn = true,
                X = ox, Z = oz, OriginX = sx, OriginZ = sz, Started = now, InitialHold = hold, HoldNow = hold, HasHold = hasHold,
                PhaseSince = now, PickedById = actor.Id, PickedBy = actor.Callsign, LockUntil = now + LivingWarRules.PickLockSeconds,
            };
            war.DeadlineArmed = false;
            war.PilotPicks++;
            if (priority != null) priority.SetDirectedFix(war.HQ, read.Key, read.Name, ox, oz);
            DirectNaval(war);
            string line = "DRAWN " + TheaterWords.Kind(kind) + " " + read.Name;
            war.Log.Add(line);
            Plugin.Logger?.LogInfo("Living Front " + war.HQ.faction.factionName + " " + line + " (" + actor.Callsign + ")");
            Maintain(war, now);
            return new IntentReply(TheaterCommandCode.Accepted, "", LivingWarRules.PickLockSeconds);
        }

        private IntentReply CallOff(FactionWar war, int id, int revision, in IntentActor actor, float now)
        {
            Operation op = war.Active;
            if (op == null || op.Id != id || op.Revision != revision) return new IntentReply(TheaterCommandCode.NoOperation);
            TheaterCommandCode? locked = PickLock.Check(op.PickedByStaff, now, op.LockUntil, op.PickedById, actor.Id, out float left);
            if (locked.HasValue) return new IntentReply(locked.Value, op.PickedBy, Mathf.Min(left, LivingWarRules.PickLockSeconds));
            EndOperation(war, TheaterOutcome.CalledOff, TheaterWhy.None, now, actor.Callsign);

            Collect(war, now);
            Maintain(war, now);
            return new IntentReply(TheaterCommandCode.Accepted);
        }

        private IntentReply SetPosture(FactionWar war, byte posture, float now)
        {
            if (posture > (byte)TheaterWarPosture.Bold) return new IntentReply(TheaterCommandCode.Invalid);
            if (OutsideBand(war, posture, out string why)) return new IntentReply(TheaterCommandCode.NotAllowed, why);
            war.Posture = (TheaterWarPosture)posture;
            war.Log.Add("POSTURE " + war.Posture.ToString().ToUpperInvariant());
            Collect(war, now);
            Maintain(war, now);
            return new IntentReply(TheaterCommandCode.Accepted);
        }

        private TheaterCarrier CarrierOf(in WarFrontRead read) =>
            read.Carriers > 0 && SteeringAvailable ? TheaterCarrier.Ground : read.Friendly > 0 ? TheaterCarrier.AirNaval : TheaterCarrier.None;

        internal static IntentActor ActorOf(Player player)
        {
            if (player == null) return default;
            string name = "";
            try { name = PlaceNames.Clip(PlaceNames.StripTags(player.GetDisplayName(PlayerNameContext.ChatOrLeaderboard)), Networking.LivingFrontWire.MaximumCallsign); }
            catch (Exception) {  }
            return new IntentActor(PlayerIdentity.Of(player), name);
        }

        private void AdvanceOperation(FactionWar war, float now)
        {
            Operation op = war.Active;
            if (op == null) return;
            ReadHold(war);
            WarFrontRead read = default;
            bool found = false;
            for (int i = 0; i < war.Reads.Count; i++)
                if (war.Reads[i].Key == op.Key) { read = war.Reads[i]; found = true; break; }
            bool live = found && read.Live;
            if (live && !op.Drawn && Scalar.Distance2DSquared(op.X, op.Z, read.X, read.Z) >= LivingWarRules.FollowStep * LivingWarRules.FollowStep)
            {
                op.X = read.X; op.Z = read.Z;
                if (priority != null) priority.SetDirectedFix(war.HQ, op.Key, op.Name, op.X, op.Z);
            }

            bool objectiveSecured = false, objectiveClosed = false;
            if (op.Source == FrontSource.Objective)
            {
                Objective objective = ObjectiveBook.Find(op.Key);
                objectiveSecured = objective != null && objective.Status == ObjectiveStatus.Complete;
                objectiveClosed = objective == null || activeObjectives != null && !activeObjectives.Contains(objective);
            }
            int placeAt = op.Source == FrontSource.Base ? IndexOfPlace(war, op.PlaceId) : -1;
            bool lostDefense = op.Kind == TheaterOpKind.Defend &&
                (op.Source == FrontSource.Base ? placeAt < 0 || !war.Places[placeAt].Owned : op.Source == FrontSource.Sector && live && !read.Held);

            float gain = op.Gain.Update(live && OutcomeRules.GainHolds(op.HasHold, op.HoldNow, op.InitialHold), now);
            float loss = op.Loss.Update(live && OutcomeRules.LossHolds(op.HasHold, op.HoldNow, op.InitialHold), now);
            float clear = op.Clear.Update(live && read.Held && read.HostileNear == 0, now);
            float notLive = op.NotLive.Update(!live, now);

            GroundFrontService ground = GroundFrontService.Active;
            GroundOpReport report = default;
            bool haveReport = ground != null && ground.TryReport(war.HQ.faction.factionName, op.Key, out report) &&
                report.Reason != GroundReason.Pending && report.Reason != GroundReason.NotHost && report.Reason != GroundReason.Unknown;
            bool steering = haveReport && report.Steering;
            if (!haveReport) report = GroundOpReport.Unavailable(GroundReason.Unknown);
            int marks = steering ? ground.CopyMarks(war.HQ.faction.factionName, op.Key, markBuffer) : 0;
            op.Forces = ForcesBuilder.Of(report, markBuffer, marks);

            float noForces = op.NoForces.Update(steering && op.CarrierBased && report.Groups == 0 && (found && read.Carriers > 0 || report.Stalled > 0), now);
            TheaterPhase phase = OpPhaseRules.Derive(op.Kind, ForcesBuilder.PhaseOf(report, haveReport), out TheaterPhaseNote note);
            if (phase != op.Phase || note != op.PhaseNote)
            {
                op.Phase = phase; op.PhaseNote = note; op.PhaseSince = now;
                war.Log.Add(op.Name + " · " + TheaterWords.Phase(phase, note));
            }
            op.Progress = OpPhaseRules.Progress(op.Kind, op.Source, op.HasHold, op.HoldNow, op.InitialHold, clear, live && read.Observed);

            OpEnd end = OutcomeRules.Evaluate(new OutcomeInput
            {
                Kind = op.Kind, Source = op.Source, Found = found, Live = live, Steering = steering, HaveReport = haveReport, HasHold = op.HasHold,
                CarrierBased = op.CarrierBased, Held = read.Held, Observed = read.Observed,
                ObjectiveSecured = objectiveSecured, ObjectiveClosed = objectiveClosed, LostDefense = lostDefense,
                Elapsed = now - op.Started, HoldAtOrigin = op.HoldNow, InitialHold = op.InitialHold,
                GainSeconds = gain, LossSeconds = loss, ClearSeconds = clear, NoForcesSeconds = noForces, NotLiveSeconds = notLive,
                NearFriendly = read.NearFriendly, HostileNear = read.HostileNear, ReachFriendlyGround = read.ReachFriendlyGround,
                ReachFriendly = read.Friendly, InitialGround = op.InitialGround, Groups = steering ? report.Groups : 0,
            });
            if (end.Outcome != TheaterOutcome.None) EndOperation(war, end.Outcome, end.Why, now, "");
        }

        private void EndOperation(FactionWar war, TheaterOutcome outcome, TheaterWhy why, float now, string by)
        {
            Operation op = war.Active;
            if (op == null) return;
            Reward reward = OutcomeRewards.For(op.Kind, outcome, HasHuman(war.HQ));
            if (reward.Funds > 0 && war.PaidUntil.TryGetValue(op.Key, out float until) && now < until) reward = default;
            if (reward.Funds > 0 || reward.Morale > 0)
            {
                war.HQ.AddBonusFunds(reward.Funds);
                war.RewardPaidTotal += reward.Funds;
                if (war.PaidUntil.Count >= MaximumRemembered) PruneExpired(war.PaidUntil, now);
                war.PaidUntil[op.Key] = now + LivingWarRules.RewardCooldownSeconds;
                try { if (ModuleServices.TryGet(out IFactionMoraleView morale)) morale.Award(war.HQ.GetInstanceID(), reward.Morale); }
                catch (Exception error) { Plugin.Logger?.LogWarning("[TheaterOps] morale award failed: " + error.Message); }
            }
            war.LastResult = new TheaterResultView
            {
                OperationId = op.Id, Kind = op.Kind, Name = op.Name, Outcome = outcome, Why = why,
                Funds = Mathf.Clamp(reward.Funds, 0, 100000), Morale = Mathf.Clamp(reward.Morale, -10, 10),
            };
            war.LastResultAt = now;
            war.ResultFunds += war.LastResult.Funds;
            war.Log.Add(TheaterWords.Result(op.Kind, op.Name, outcome, reward.Funds, by));
            Plugin.Logger?.LogInfo("Living Front " + war.HQ.faction.factionName + " " + op.Name + " " + TheaterWords.Outcome(outcome) +
                (why == TheaterWhy.None ? "" : " (" + TheaterWords.Why(why) + ")"));
            if (outcome == TheaterOutcome.Secured || outcome == TheaterOutcome.Repulsed || outcome == TheaterOutcome.Stalled) Announce(war.HQ, TheaterWords.Announce(op.Name, outcome, reward.Funds));

            float vetoFor = outcome == TheaterOutcome.CalledOff ? LivingWarRules.CallOffVetoSeconds
                : outcome == TheaterOutcome.Redirected ? 0f : LivingWarRules.EndVetoSeconds;
            if (vetoFor > 0f)
            {
                war.Vetoes.Add(op.Key, op.X, op.Z, now + vetoFor);
                war.LastVetoUntil = Mathf.Max(war.LastVetoUntil, now + vetoFor);
            }
            ClearOperationDirective(war);
            if (naval != null) naval.ClearObjective(war.HQ, op.Key);
            war.Active = null;
            war.DeadlineArmed = false;
            war.Revision++;
        }

        private static void Announce(FactionHQ hq, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            try { if (NetworkSceneSingleton<MessageManager>.i != null) NetworkSceneSingleton<MessageManager>.i.RpcHQMessage(hq, text); }
            catch (Exception error) { Plugin.Logger?.LogWarning("[TheaterOps] operation message not delivered: " + error.Message); }
        }

        private static void PruneExpired(Dictionary<string, float> until, float now)
        {
            var spent = new List<string>(until.Count);
            foreach (KeyValuePair<string, float> pair in until) if (now >= pair.Value) spent.Add(pair.Key);
            for (int i = 0; i < spent.Count; i++) until.Remove(spent[i]);
        }
    }
}
