using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Runtime;

namespace BoscaliSummer.Features.Vanguard.Presentation
{
    internal sealed class RemoraHud : MonoBehaviour, ISceneService
    {
        private const string Owner = "vanguard.remora";
        private const string Channel = "vg.remora";
        private const string RemoraReadout = "vg.archer", MantaReadout = "vg.manta";
        private const float Interval = 0.25f;

        private readonly Dictionary<uint, RemoraView> seen = new Dictionary<uint, RemoraView>();
        private readonly List<uint> gone = new List<uint>();
        private IHudBoard board;
        private IHudLine remoraLine, mantaLine;
        private float next;

        private struct FlightSummary
        {
            public int Ready, Capacity, Flares, Jams;
            public RemoraPhase Phase;
        }

        public void ResetForScene()
        {
            seen.Clear();
            Drop();
        }

        private void Update()
        {
            if (Time.unscaledTime < next) return;
            next = Time.unscaledTime + Interval;
            Prune();
            if (board == null && !ModuleServices.TryGet(out board)) return;
            if (!GameManager.GetLocalAircraft(out Aircraft me) || me == null || me.disabled)
            {
                Drop();
                return;
            }
            FlightSummary remora = default, manta = default;
            foreach (RemoraView view in RemoraBoard.Views.Values)
            {
                if (view.Launcher != me.persistentID.Id) continue;
                bool big = RemoraBoard.IsManta(view.Drone);
                int left = big ? MantaRules.Left(view.Fired) : RemoraArcher.Left(view.Fired);
                ref FlightSummary summary = ref (big ? ref manta : ref remora);
                summary.Ready += left;
                summary.Capacity += big ? MantaRules.Rounds : RemoraArcher.Rounds;
                summary.Flares += view.Flares;
                summary.Jams += view.Jams;
                if (view.Phase > summary.Phase) summary.Phase = view.Phase;
                if (seen.TryGetValue(view.Drone, out RemoraView before))
                {
                    if (view.Jams < before.Jams) board.Notice(Channel, HudTone.Caution, "REMORA ECM BURST", view.Jams + " LEFT ON THIS DRONE");
                    if (view.Fired != before.Fired) board.Notice(Channel, HudTone.Info, big ? "MANTA AGM AWAY" : "ARCHER AWAY", left + " LEFT ON THIS DRONE");
                    if (view.Phase == RemoraPhase.Ram && before.Phase != RemoraPhase.Ram)
                        board.Notice(Channel, HudTone.Warning, big ? "MANTA GUIDED BOMB — INBOUND" : "REMORA RAMMING — INBOUND");
                }
                seen[view.Drone] = view;
            }
            SetLine(ref remoraLine, remora, false);
            SetLine(ref mantaLine, manta, true);
        }

        private void SetLine(ref IHudLine line, FlightSummary summary, bool manta)
        {
            if (summary.Capacity == 0)
            {
                line?.Release();
                line = null;
                return;
            }
            string readout = manta ? MantaReadout : RemoraReadout;
            VanguardHudFeeds.DeclareChannel(readout, manta ? "MANTA" : "ARCHER");
            line ??= VanguardHudFeeds.Acquire(board, Owner, readout, readout);
            HudTone tone = summary.Phase == RemoraPhase.Ram ? HudTone.Warning
                : summary.Phase == RemoraPhase.Engage ? HudTone.Caution : HudTone.Info;
            string rounds = summary.Ready + "/" + summary.Capacity;
            string status = summary.Phase == RemoraPhase.Ram ? (manta ? "BOMB INBOUND" : "RAM INBOUND")
                : summary.Phase == RemoraPhase.Engage ? (manta ? "STRIKE " : "ENGAGE ") + rounds
                : (manta ? "AGM " : "SCREEN ") + rounds;
            string detail = summary.Phase == RemoraPhase.Ram ? (manta ? "GROUND TARGET" : "AIR TARGET")
                : manta ? "FLARES " + summary.Flares
                : "ECM " + summary.Jams + " • FLR " + summary.Flares;
            line?.Set(tone, status, detail, summary.Ready / (float)summary.Capacity);
        }

        private void Prune()
        {
            gone.Clear();
            foreach (uint id in RemoraBoard.Views.Keys)
                if (!UnitRegistry.TryGetUnit(new PersistentID { Id = id }, out Unit unit) || unit == null || unit.disabled) gone.Add(id);
            foreach (uint id in gone)
            {
                RemoraBoard.Views.Remove(id);
                seen.Remove(id);
            }
        }

        private void Drop()
        {
            remoraLine?.Release();
            mantaLine?.Release();
            remoraLine = mantaLine = null;
        }
    }
}
