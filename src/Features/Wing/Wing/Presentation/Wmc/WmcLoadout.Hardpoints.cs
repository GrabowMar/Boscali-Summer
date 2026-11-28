using System.Collections.Generic;
using UnityEngine;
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
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    internal sealed partial class WmcLoadout
    {
        private const string EmptyStationText = "— EMPTY —";

        private WmcHeadBar hpHead;
        private WmcLines hpEmpty;
        private WmcStationBoard hpBoard;
        private WmcStorePicker picker;
        private int selStation = -1, pickerPage;
        private readonly List<WingLoadoutCatalog.StoreOption> stores = new List<WingLoadoutCatalog.StoreOption>();
        private readonly List<int> pylonCounts = new List<int>();
        private readonly List<bool> mirroredStations = new List<bool>();

        private void BuildHardpoints(AvFlow f)
        {
            hpHead = Fold(f, new WmcHeadBar(f.Content, AvIcon.Stack2, "HARDPOINTS"));
            hpEmpty = Fold(f, new WmcLines(f.Content, 1));
            hpBoard = Fold(f, new WmcStationBoard(f.Content, SelectStation, ClearStation, TurnStations, ToggleLink));
            picker = Fold(f, new WmcStorePicker(f.Content, PickStore, TurnStores));
        }

        private void RefreshHardpoints()
        {
            int stations = layout != null ? layout.Stations : 0;

            string note = layout != null ? LoadoutWords.Stations(summary) + " FITTED" : "";
            if (layout != null && summary.Blocked > 0)
                note += " · " + AvNum.Fixed(summary.Blocked, 0) + " BLOCKED";
            hpHead.SetCaption(note);
            string empty = airframe == null ? LoadoutWords.NoAirframe : layout == null ? LoadoutWords.Unreadable : null;
            hpEmpty.Set(0, empty ?? "");
            int n = empty == null ? stations : 0;
            pylonCounts.Clear();
            mirroredStations.Clear();
            for (int st = 0; st < n; st++)
            {
                pylonCounts.Add(layout.PylonsAt(st));
                mirroredStations.Add(layout.MirrorsPrevious(st));
            }
            hpBoard.SetStations(n, pylonCounts, mirroredStations);

            if (selStation < 0 || selStation >= n)
            {
                selStation = -1;
                for (int st = 0; st < n && selStation < 0; st++)
                    if (CanPick(st)) selStation = st;
                if (selStation < 0 && n > 0) selStation = 0;
                pickerPage = 0;
                hpBoard.SetPage(Mathf.Max(0, selStation) / WmcStationBoard.RowsPerPage);
            }
            for (int st = 0; st < n; st++) BindStation(st);
            hpBoard.SetSelected(selStation);
            hpBoard.Rebuild();
            RefreshPicker(n);
        }

        private bool CanPick(int st)
        {
            if (layout == null || st < 0 || st >= layout.Stations) return false;
            return !(st < setOptions.Length && setOptions[st].IsEmpty && layout.BlockedBy(KnownKeys(), st) >= 0);
        }

        private void BindStation(int st)
        {
            int pylons = layout.PylonsAt(st);
            WingLoadoutCatalog.StoreOption o = setOptions[st];
            string storeText;
            int blockedBy = layout.BlockedBy(KnownKeys(), st);
            bool fitted = !o.IsEmpty;
            StoreVerdict verdict = StoreVerdict.Ok;
            if (fitted)
            {
                MountFacts f = WingLoadoutCatalog.FactsOf(o, hq);
                f.Blocked = st < clearedSets.Length && clearedSets[st];
                verdict = StoreRules.Check(f, mission);
                storeText = StoreWords.Row(o.Known ? o.Label : null, verdict, RankFor(o));
            }
            else
                storeText = blockedBy >= 0 ? StoreWords.BlockedBy(layout.Name(blockedBy)) : EmptyStationText;
            bool flies = fitted && StoreRules.Flies(verdict);
            bool can = fitted || blockedBy < 0;
            string tip = LoadoutWords.StationName(layout.Name(st), pylons) + " · " + (!can ? StoreWords.Why(StoreVerdict.Blocked, 0)
                : fitted && !flies ? StoreWords.Why(verdict, RankFor(o)) : client ? LoadoutWords.ClientWhy : "Pick the store for " + layout.Name(st) + ".");
            int link = client || layout.Partner(st) < 0 ? 0 : Linked(st) ? 1 : 2;
            hpBoard.Bind(st, storeText, flies ? "ready" : fitted ? "caution" : "inert", fitted && !client, can, tip, link);
        }

        private readonly List<string> standard = new List<string>();

        private void Commit()
        {
            if (current != null)
            {
                WingLoadoutTemplates.SetMounts(current, keys);
                return;
            }
            WingLoadoutCatalog.StandardKeys(airframe, standard);
            layout.Normalize(standard);
            bool same = standard.Count == keys.Count;
            for (int i = 0; i < keys.Count && same; i++) same = standard[i] == keys[i];
            if (!same) current = WingLoadoutTemplates.Start(airframe, keys);
        }

        private readonly HashSet<int> splitPairs = new HashSet<int>();
        private int splitVersion;

        private bool Linked(int st)
        {
            int p = layout != null ? layout.Partner(st) : -1;
            return p >= 0 && !splitPairs.Contains(Mathf.Min(st, p)) && layout.KeyOf(keys, st) == layout.KeyOf(keys, p);
        }

        private void ToggleLink(int st)
        {
            if (!Editable || st < 0 || st >= layout.Stations) return;
            int p = layout.Partner(st);
            if (p < 0) return;
            splitVersion++;
            if (Linked(st))
            {
                splitPairs.Add(Mathf.Min(st, p));
                WmcPanel.Instance?.Refresh();
                return;
            }
            splitPairs.Remove(Mathf.Min(st, p));
            string key = layout.KeyOf(keys, st);
            if (string.IsNullOrEmpty(key)) layout.Clear(keys, p);
            else if (layout.Pick(keys, p, key, KnownKeys()) < 0) WingToast.Show(StoreWords.Why(StoreVerdict.Blocked, 0));
            Commit();
            WmcPanel.Instance?.Refresh();
        }

        private List<string> KnownKeys()
        {
            knownKeys.Clear();
            for (int s = 0; s < keys.Count; s++) knownKeys.Add(s < setFacts.Length && setFacts[s].Known ? keys[s] : null);
            return knownKeys;
        }

        private readonly List<string> knownKeys = new List<string>();

        private void SelectStation(int st)
        {
            if (layout == null || st < 0 || st >= layout.Stations) return;
            selStation = st;
            pickerPage = 0;
            hpBoard.SetPage(st / WmcStationBoard.RowsPerPage);
            WmcPanel.Instance?.Refresh();
        }

        private void TurnStations(int dir)
        {
            hpBoard.SetPage(hpBoard.Page + dir);
            pageKey = int.MinValue;
            WmcPanel.Instance?.Refresh();
        }

        private struct PickerEntry
        {
            public string Key, Name, Verdict, Level, Tip;
            public bool Selected;
        }

        private readonly List<PickerEntry> entries = new List<PickerEntry>();

        private void RefreshPicker(int stations)
        {
            entries.Clear();
            if (layout == null || airframe == null || selStation < 0 || selStation >= stations)
            {
                picker.SetHead("STORES", "");
                picker.SetBody(airframe == null ? LoadoutWords.NoAirframe : layout == null ? LoadoutWords.Unreadable : "");
                picker.SetCount(0);
                picker.SetPaging(0, 0);
                return;
            }
            int st = selStation, pylons = layout.PylonsAt(st);
            WingLoadoutCatalog.StoreOption held = setOptions[st];
            picker.SetHead(LoadoutWords.PickerHead(st, layout.Name(st)), LoadoutWords.PickerHolds(!held.IsEmpty && held.Known ? held.Label : null));
            int blockedBy = layout.BlockedBy(KnownKeys(), st);
            if (client || (held.IsEmpty && blockedBy >= 0))
            {
                picker.SetBody(client ? LoadoutWords.ClientWhy : StoreWords.BlockedBy(layout.Name(blockedBy)) + " · " + StoreWords.Why(StoreVerdict.Blocked, 0));
                picker.SetCount(0);
                picker.SetPaging(0, 0);
                return;
            }
            picker.SetBody(null);
            WingLoadoutCatalog.StoresFor(airframe, st, stores);
            string key = layout.KeyOf(keys, st);
            for (int pass = 0; pass < 2; pass++)
                foreach (WingLoadoutCatalog.StoreOption o in stores)
                {
                    StoreVerdict v = StoreRules.Check(WingLoadoutCatalog.FactsOf(o, hq), mission);

                    if (!StoreRules.Pickable(v) || (v == StoreVerdict.Ok ? 0 : 1) != pass) continue;
                    entries.Add(new PickerEntry
                    {
                        Key = o.Key, Name = WmcText.Cut(o.Label, LoadoutWords.StoreChars), Verdict = StoreWords.Detail(v, o.Kind, o.Ammo, RankFor(o)),
                        Level = v == StoreVerdict.Ok ? "ok" : "warn", Selected = o.Key == key,
                        Tip = v == StoreVerdict.Ok ? "Fit " + o.Label + "." : StoreWords.Why(v, RankFor(o)),
                    });
                }
            entries.Add(new PickerEntry { Key = null, Name = LoadoutWords.EmptyStore, Verdict = "CLEAR THE STATION", Level = "", Selected = held.IsEmpty, Tip = "Empty this station." });
            pickerPage = Mathf.Clamp(pickerPage, 0, (entries.Count - 1) / WmcStorePicker.PerPage);
            int first = pickerPage * WmcStorePicker.PerPage, shown = Mathf.Min(WmcStorePicker.PerPage, entries.Count - first);
            picker.SetCount(shown);
            for (int i = 0; i < shown; i++)
            {
                PickerEntry e = entries[first + i];
                picker.Bind(i, e.Name, e.Verdict, e.Level, e.Selected, e.Tip);
            }
            picker.SetPaging(pickerPage, entries.Count);
        }

        private void TurnStores(int dir)
        {
            pickerPage = Mathf.Max(0, pickerPage + dir);
            pageKey = int.MinValue;
            WmcPanel.Instance?.Refresh();
        }

        private void PickStore(int i)
        {
            if (!Editable || selStation < 0 || i < 0 || i >= entries.Count) return;
            if (entries[i].Key == null)
            {
                ClearStation(selStation);
                return;
            }
            bool linked = Linked(selStation);
            int emptied = layout.Pick(keys, selStation, entries[i].Key, KnownKeys());
            if (emptied < 0)
            {
                WingToast.Show(StoreWords.Why(StoreVerdict.Blocked, 0));
                return;
            }

            if (linked) emptied += Mathf.Max(0, layout.Pick(keys, layout.Partner(selStation), entries[i].Key, KnownKeys()));
            Commit();
            if (emptied > 0)
                WingToast.Show(emptied == 1 ? "1 station emptied: the new store blocks it" : AvNum.Fixed(emptied, 0) + " stations emptied: the new store blocks them");
            WmcPanel.Instance?.Refresh();
        }

        private void ClearStation(int st)
        {
            if (!Editable || st < 0 || st >= layout.Stations) return;
            if (Linked(st)) layout.Clear(keys, layout.Partner(st));
            layout.Clear(keys, st);
            Commit();
            WmcPanel.Instance?.Refresh();
        }
    }
}
