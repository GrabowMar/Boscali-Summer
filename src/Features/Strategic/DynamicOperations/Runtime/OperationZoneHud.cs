using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.DynamicOperations.Domain;
namespace BoscaliSummer.Features.DynamicOperations.Runtime
{
    internal sealed class OperationZoneHud : MonoBehaviour, ISceneService
    {
        private const string Owner = "dynamic-operations";
        private const string Channel = "contracts";

        private const string CardKey = "card0";
        private const float ContentSeconds = 0.25f;

        private OperationsManager manager;
        private IHudBoard board;
        private IHudLine line;
        private int shownId;
        private bool inside;
        private string phaseTitle = string.Empty;
        private readonly ContractCard[] cards = new ContractCard[OperationBoard.MaximumCards];
        private float nextContent;
        private bool wanted;
        private int announced;

        internal void Configure(OperationsManager owner)
        {
            manager = owner;
            Clear();
        }

        public void ResetForScene()
        {
            ReleaseLines();
            Clear();
            nextContent = 0f;
            wanted = false;
            announced = 0;
            VanillaHudStyle.Invalidate();
        }

        private void OnDestroy() => ResetForScene();

        private void Update()
        {
            if (manager == null)
            {
                if (wanted) ResetForScene();
                return;
            }
            if (Time.unscaledTime >= nextContent)
            {
                nextContent = Time.unscaledTime + ContentSeconds;
                Refresh();
            }
        }

        private void Refresh()
        {
            if (!GameManager.GetLocalAircraft(out Aircraft aircraft) || aircraft == null ||
                aircraft.disabled || aircraft.HasEjected())
            {
                ReleaseLines();
                wanted = false;
                return;
            }

            if (manager.IsFresh) AnnounceOffers();
            IReadOnlyList<SecondaryObjectiveView> views = manager.Objectives;
            int count = 0;
            if (manager.IsFresh && manager.SelectedForHud >= 0 && views != null)
                for (int i = 0; i < views.Count && count < cards.Length; i++)
                    if (ContractCard.TryRead(views[i], out ContractCard card)) cards[count++] = card;
            if (count == 0)
            {
                ReleaseLines();
                wanted = false;
                return;
            }

            if (!ModuleServices.TryGet(out board)) return;

            var self = aircraft.transform.position.ToGlobalPosition().AsVector3();
            wanted = ContractSelection.TryPick(cards, count, self.x, self.z, manager.SelectedForHud, out ContractCard picked, out float distance);
            if (!wanted)
            {
                if (line != null) line.Release();
                return;
            }
            bool isInside = picked.HasMarker && picked.Inside(distance);
            Watch(picked, isInside, distance);
            Write(picked, distance, isInside, VanillaHudStyle.Metric);
        }

        private void AnnounceOffers()
        {
            IReadOnlyList<SecondaryObjectiveView> offers = manager.Objectives;
            if (offers == null || !ModuleServices.TryGet(out IHudBoard hud)) return;
            int fresh = 0, highest = announced;
            string place = string.Empty;
            for (int i = 0; i < offers.Count; i++)
            {
                SecondaryObjectiveView offer = offers[i];
                if (offer.Id <= announced || !offer.IsOffered || offer.Link == null || !offer.Link.Tied) continue;
                fresh++;
                place = offer.Link.Place;
                if (offer.Id > highest) highest = offer.Id;
            }
            announced = highest;
            if (fresh > 0) hud.Notice("sorties", HudTone.Info, "SORTIES · " + place, fresh + " NEW · MIS > JOBS");
        }

        private void Write(in ContractCard card, float distance, bool isInside, bool metric)
        {
            line = board.Acquire(Owner, Channel, CardKey);
            if (line == null) return;

            if (!card.HasMarker)
            {
                line.Set(HudTone.Warning, card.TitleLine,
                    string.IsNullOrEmpty(card.Blocker) ? "CONTACT LOST" : card.Blocker, 0f);
                return;
            }

            string clock = OperationMarkerCopy.Clock(card.Seconds);
            string detail = string.IsNullOrEmpty(card.NextAction) ? OperationMarkerCopy.Distance(distance, metric) :
                (string.IsNullOrEmpty(card.PhaseTitle) ? "" : card.PhaseTitle + "  ·  ") + card.NextAction;
            if (!string.IsNullOrEmpty(clock)) detail += "  ·  " + clock;

            line.Set(
                card.Tone == MarkerTone.Caution ? HudTone.Caution : HudTone.Info,
                card.TitleLine, detail,
                OperationMarkerCopy.Bar(distance, card.Radius, isInside, card.Progress));
        }

        private void Watch(in ContractCard card, bool isInside, float distance)
        {
            if (shownId != card.Id)
            {
                shownId = card.Id;
                inside = isInside;
                phaseTitle = card.PhaseTitle;
                return;
            }

            HudTone tone = card.Tone == MarkerTone.Caution ? HudTone.Caution : HudTone.Info;
            if (phaseTitle != card.PhaseTitle)
            {
                phaseTitle = card.PhaseTitle;
                inside = isInside;
                if (!string.IsNullOrEmpty(card.PhaseTitle)) board.Notice(Channel, tone,
                    card.PhaseTitle + "  ·  " + card.TitleLine,
                    string.IsNullOrEmpty(card.Blocker) ? card.NextAction : card.Blocker);
                return;
            }
            if (isInside && !inside)
            {
                inside = true;
                board.Notice(Channel, tone, "ENTERING AREA  ·  " + card.TitleLine);
            }
            else if (!isInside && inside && card.Radius > 0f && distance > card.Radius * 1.1f)
            {
                inside = false;
                board.Notice(Channel, HudTone.Info, "LEAVING AREA  ·  " + card.TitleLine);
            }
        }

        private void ReleaseLines()
        {
            if (line == null) return;
            line.Release();
            line = null;
        }

        private void Clear()
        {
            shownId = 0;
            inside = false;
            phaseTitle = string.Empty;

        }
    }
}
