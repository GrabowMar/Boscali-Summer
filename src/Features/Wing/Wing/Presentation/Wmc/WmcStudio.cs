using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Game;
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
using BoscaliSummer.Features.Wing.Runtime;
using BoscaliSummer.Features.Wing.Runtime.Chatter;
using BoscaliSummer.Features.Wing.Runtime.Personnel;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    internal sealed partial class WmcStudio
    {
        private sealed class Entry
        {
            public CustomPilotRecord Saved;
            public WingPilot Live;
            public string Callsign;
        }

        private readonly List<Entry> entries = new List<Entry>();
        private readonly List<WingPilot> roster = new List<WingPilot>();
        private readonly System.Random rng = new System.Random();
        private AvFlow flow;
        private AvPopup popup;
        private RectTransform popupParent;
        private bool built, layout;

        private WmcContext last;
        private WingService wing;
        private bool client, scanClient;
        private int storeVersion = int.MinValue, rosterVersion = int.MinValue;

        private string selected;
        private CustomPilotRecord draft, draftStart;
        private string draftOriginal;
        private WingPilot draftLive;
        private bool draftNew, touched, cloned;
        private int draftSerial, draftRevision;
        private string problem;
        private WingPilot focusRequest;
        private readonly ConfirmGate rowGate = new ConfirmGate();

        public string Hint => StudioWords.Hint;

        public void Build(AvFlow pageFlow, AvTicker ticker, int pageIndex)
        {
            flow = pageFlow;
            tracked.Clear();
            BuildView();
            built = true;
            pickerKey = studioKey = recordKey = int.MinValue;
            FillFields();
        }

        public void UsePopup(AvPopup shared, RectTransform content)
        {
            popup = shared;
            popupParent = content;
        }

        public void Hide()
        {
            WmcNameField.BlurAny();
            AvPopup.CloseAny();
        }

        public void Refresh(WmcContext c)
        {
            last = c;
            Scan(c);
            if (focusRequest != null)
            {
                Entry e = Find(focusRequest.Callsign);
                focusRequest = null;

                bool same = e != null && !draftNew && string.Equals(e.Callsign, selected, System.StringComparison.OrdinalIgnoreCase);
                if (e != null && !same)
                {
                    if (Dirty && !rowGate.Press(e.Callsign, Time.unscaledTime)) WingToast.Show(StudioWords.UnsavedAsk);
                    else Select(e);
                }
            }
            if (!built) return;
            RefreshPicker();
            RefreshStudio();
            RefreshRecord();
            if (layout)
            {
                layout = false;
                flow.RequestRelayout();
            }
        }

        public void Focus(WingPilot p) => focusRequest = p;

        private void Scan(WmcContext c)
        {
            client = c != null && c.Client;
            wing = client || c == null ? null : c.Wing;
            SavedPilotStore store = WingSavedPilots.Store;
            if (store.Version == storeVersion && WingPilotRoster.Version == rosterVersion && client == scanClient) return;
            bool sourceMoved = storeVersion != int.MinValue;
            storeVersion = store.Version;
            rosterVersion = WingPilotRoster.Version;
            scanClient = client;
            roster.Clear();
            if (!client) WingPilotRoster.Roster(roster);
            entries.Clear();
            foreach (CustomPilotRecord r in store.Records)
                entries.Add(new Entry { Saved = r, Live = client ? null : WingPilotRoster.FindByCallsign(r.Callsign), Callsign = r.Callsign });
            foreach (WingPilot p in roster)
                if (store.Find(p.Callsign) == null) entries.Add(new Entry { Live = p, Callsign = p.Callsign });
            pickerKey = studioKey = recordKey = int.MinValue;

            if (draftNew) return;
            Entry sel = Find(selected);
            if (sel == null)
            {
                if (entries.Count > 0) Select(entries[0]);
                else Clear();
                return;
            }
            draftLive = sel.Live;
            draftOriginal = sel.Saved?.Callsign;
            if (!sourceMoved || touched || WmcNameField.Typing) return;
            if (!PilotStudio.Same(draftStart, sel.Saved ?? FromLive(sel.Live))) Select(sel);
        }

        private Entry Find(string callsign)
        {
            if (string.IsNullOrEmpty(callsign)) return null;
            foreach (Entry e in entries)
                if (string.Equals(e.Callsign, callsign, System.StringComparison.OrdinalIgnoreCase)) return e;
            return null;
        }

        private int IndexOf(string callsign)
        {
            for (int i = 0; i < entries.Count; i++)
                if (string.Equals(entries[i].Callsign, callsign, System.StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        private void Select(Entry e)
        {
            selected = e.Callsign;
            draft = e.Saved != null ? PilotStudio.DraftOf(e.Saved) : FromLive(e.Live);
            draftStart = draft.Clone();
            draftOriginal = e.Saved?.Callsign;
            draftLive = e.Live;
            draftNew = false;
            NewDraft();
        }

        private void Clear()
        {
            selected = null;
            draft = draftStart = null;
            draftOriginal = null;
            draftLive = null;
            draftNew = false;
            NewDraft();
        }

        private void NewDraft()
        {
            draftSerial++;
            draftRevision++;
            touched = false;
            cloned = false;
            problem = null;
            FillFields();
        }

        private static CustomPilotRecord FromLive(WingPilot p)
        {
            var r = new CustomPilotRecord
            {
                Callsign = p.Callsign, Name = p.Name, DialogueTag = p.DialogueTag, Persona = p.Persona, Background = p.Background ?? "",
            };
            int faction = p.PortraitFaction >= 0 ? p.PortraitFaction : PortraitFactions.Local;
            r.ApplySelection(PilotStudio.Frozen(p.Name, p.Callsign, p.PortraitSelection, faction));
            return r;
        }

        private int stateRevision = -1, stateStore = int.MinValue, stateRoster = int.MinValue;
        private DraftState stateShown;

        private DraftState StateOf()
        {
            if (draftRevision == stateRevision && storeVersion == stateStore && rosterVersion == stateRoster) return stateShown;
            stateRevision = draftRevision;
            stateStore = storeVersion;
            stateRoster = rosterVersion;
            CustomPilotRecord stored = draftOriginal != null ? WingSavedPilots.Store.Find(draftOriginal) : null;
            stateShown = draft == null || draftNew ? DraftState.New
                : stored != null ? (PilotStudio.Same(draft, stored) ? DraftState.Saved : DraftState.Edited)
                : draftLive != null ? (PilotStudio.Same(draft, FromLive(draftLive)) ? DraftState.NotSaved : DraftState.Edited)
                : DraftState.New;
            return stateShown;
        }

        private bool Dirty => draft != null && (draftNew ? touched || cloned : StateOf() == DraftState.Edited);

        private void Edited()
        {
            touched = true;
            draftRevision++;
            problem = null;
            WmcPanel.Instance?.Refresh();
        }

        private static bool Taken(string callsign) => WingSavedPilots.IsSaved(callsign) || WingPilotRoster.ContainsCallsign(callsign);
    }
}
