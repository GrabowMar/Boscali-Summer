using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Util;
using BoscaliSummer.Features.Wing.Domain.Economy;

namespace BoscaliSummer.Features.Wing.Domain.Personnel
{
    internal struct MissionLine
    {
        public string Callsign;

        public bool Seated;
        public int Sorties, Kills, Xp;

        public static MissionLine Of(string callsign, bool seated, int sorties, int kills, int xp) =>
            new MissionLine { Callsign = callsign, Seated = seated, Sorties = sorties, Kills = kills, Xp = xp };
    }

    internal sealed class SavedPilotStore
    {
        public const int Max = 24;

        private readonly List<CustomPilotRecord> records = new List<CustomPilotRecord>();

        public IReadOnlyList<CustomPilotRecord> Records => records;

        public int Version { get; private set; }

        public static bool Unreadable(string json) => !string.IsNullOrWhiteSpace(json) && !MiniJson.TryParse(json, out _);

        public static SavedPilotStore FromJson(string json, List<string> problems)
        {
            var store = new SavedPilotStore();
            if (string.IsNullOrWhiteSpace(json)) return store;
            if (Unreadable(json))
            {
                problems?.Add("not a pilots file (unreadable JSON); nothing loaded");
                return store;
            }
            foreach (CustomPilotRecord raw in CustomPilotCodec.Decode(json).Pilots)
            {
                CustomPilotRecord r = Clean(raw, keepRecord: true);
                if (r.Callsign.Length == 0) problems?.Add("a pilot with no usable callsign was skipped");
                else if (store.Find(r.Callsign) != null) problems?.Add("duplicate callsign " + r.Callsign + " loaded once");
                else if (store.records.Count >= Max)
                {
                    problems?.Add("more than " + Max + " pilots: the rest were not loaded");
                    break;
                }
                else store.records.Add(r);
            }
            return store;
        }

        public string ToJson() => CustomPilotCodec.Encode(records);

        public CustomPilotRecord Find(string callsign)
        {
            if (string.IsNullOrWhiteSpace(callsign)) return null;
            string c = callsign.Trim();
            foreach (CustomPilotRecord r in records)
                if (string.Equals(r.Callsign, c, StringComparison.OrdinalIgnoreCase)) return r;
            return null;
        }

        public bool Save(CustomPilotRecord draft, string original, Func<string, bool> liveTaken, out string why)
        {
            why = null;
            if (draft == null)
            {
                why = "Nothing to save.";
                return false;
            }
            CustomPilotRecord clean = Clean(draft, keepRecord: false);
            CustomPilotRecord stored = Find(original);
            if (clean.Callsign.Length == 0) why = "A callsign needs a letter or a digit.";
            else
            {
                CustomPilotRecord other = Find(clean.Callsign);
                bool renamed = stored == null || !string.Equals(stored.Callsign, clean.Callsign, StringComparison.OrdinalIgnoreCase);
                if (other != null && !ReferenceEquals(other, stored)) why = clean.Callsign + " is already a saved pilot.";
                else if (renamed && liveTaken != null && liveTaken(clean.Callsign)) why = clean.Callsign + " is flying this mission unsaved.";
                else if (stored == null && records.Count >= Max) why = "The squadron keeps " + Max + " saved pilots at most.";
            }
            if (why != null) return false;
            if (stored == null) records.Add(clean);
            else
            {
                clean.Missions = stored.Missions;
                clean.Sorties = stored.Sorties;
                clean.Kills = stored.Kills;
                clean.Xp = stored.Xp;
                records[records.IndexOf(stored)] = clean;
            }
            Version++;
            return true;
        }

        public bool Remove(string callsign)
        {
            CustomPilotRecord r = Find(callsign);
            if (r == null) return false;
            records.Remove(r);
            Version++;
            return true;
        }

        public string CloneName(string callsign, Func<string, bool> liveTaken)
        {
            string stem = PilotText.Callsign(callsign);
            for (int n = 2; n < 100; n++)
            {
                string suffix = "-" + n;
                string c = (stem.Length + suffix.Length > PilotText.CallsignChars ? stem.Substring(0, PilotText.CallsignChars - suffix.Length) : stem)
                    .TrimEnd(' ', '-') + suffix;
                if (Find(c) == null && (liveTaken == null || !liveTaken(c))) return c;
            }
            return stem;
        }

        public void Import(IEnumerable<CustomPilotRecord> incoming, Func<string, bool> liveTaken, out int added, out int skipped)
        {
            added = skipped = 0;
            if (incoming == null) return;
            foreach (CustomPilotRecord raw in incoming)
            {
                CustomPilotRecord r = raw != null ? Clean(raw, keepRecord: false) : null;
                if (r == null || r.Callsign.Length == 0 || Find(r.Callsign) != null || records.Count >= Max
                    || (liveTaken != null && liveTaken(r.Callsign)))
                {
                    skipped++;
                    continue;
                }
                records.Add(r);
                added++;
            }
            if (added > 0) Version++;
        }

        public bool Tally(IReadOnlyList<MissionLine> lines)
        {
            bool changed = false;
            if (lines == null) return false;
            foreach (MissionLine l in lines)
            {
                if (!l.Seated) continue;
                CustomPilotRecord r = Find(l.Callsign);
                if (r == null) continue;
                r.Missions++;
                r.Sorties += Math.Max(0, l.Sorties);
                r.Kills += Math.Max(0, l.Kills);
                r.Xp = Math.Max(r.Xp, l.Xp);
                changed = true;
            }
            if (changed) Version++;
            return changed;
        }

        private static CustomPilotRecord Clean(CustomPilotRecord raw, bool keepRecord)
        {
            string callsign = PilotText.Callsign(raw.Callsign);
            string name = PilotText.Name(raw.Name);
            var r = new CustomPilotRecord
            {
                Callsign = callsign,
                Name = name.Length > 0 ? name : callsign,
                DialogueTag = PilotText.Tag(raw.DialogueTag),
                Persona = Enum.IsDefined(typeof(ChatterPersona), raw.Persona) ? raw.Persona : ChatterPersona.Veteran,
                Background = PilotText.Bio(raw.Background),
                Missions = keepRecord ? Math.Max(0, raw.Missions) : 0,
                Sorties = keepRecord ? Math.Max(0, raw.Sorties) : 0,
                Kills = keepRecord ? Math.Max(0, raw.Kills) : 0,
                Xp = keepRecord ? Math.Max(0, raw.Xp) : 0,
            };
            if (r.DialogueTag.Length == 0) r.DialogueTag = callsign;
            r.ApplySelection(PilotStudio.Frozen(r.Name, r.Callsign, raw.HasCustomPortrait ? raw.Selection : (PortraitSelection?)null));
            return r;
        }
    }
}
