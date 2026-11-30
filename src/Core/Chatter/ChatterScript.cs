using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace BoscaliSummer.Core.Chatter
{
    // A recorded fragment (Key, Text) or a spoken token (Token) of a line's spoken text.
    internal readonly struct ChatterSegment
    {
        public readonly string Key, Text, Token;

        public ChatterSegment(string key, string text, string token)
        {
            Key = key;
            Text = text;
            Token = token;
        }
    }

    internal sealed class ChatterLineDef
    {
        public string Id;

        public string Who;

        // Text is the subtitle ({...} spans shown), Spoken what the voice says ({...} spans removed).
        public string Text, Spoken;
        public string[] Need = Array.Empty<string>(), Forbid = Array.Empty<string>(), Tokens = Array.Empty<string>();
        public ChatterSegment[] Segments = Array.Empty<ChatterSegment>();
    }

    internal sealed class ChatterEventDef
    {
        public string Id;
        public ChatterPriority Priority = ChatterPriority.Status;

        // As written: cd=<seconds> group=<name>.
        public float Cooldown;
        public string Group;

        // Resolved after each load: the shared cooldown key (null: none) and the longest cd of its group.
        public string Throttle;
        public float ThrottleSeconds;

        public readonly List<ChatterLineDef> Lines = new List<ChatterLineDef>();
    }

    internal sealed class ChatterExchangeDef
    {
        public const int MaxRoles = 4;
        public string Id;
        public string[] When = Array.Empty<string>();
        public readonly List<string> RoleWho = new List<string>();
        public readonly List<ChatterStepDef> Steps = new List<ChatterStepDef>();
    }

    internal struct ChatterStepDef
    {
        public int Role;
        public string Id, Text, Spoken;
        public string[] Tokens;
        public ChatterSegment[] Segments;
    }

    internal sealed class ChatterLibrary
    {
        public readonly Dictionary<string, ChatterEventDef> Events = new Dictionary<string, ChatterEventDef>(StringComparer.Ordinal);
        public readonly Dictionary<string, List<string>> Lists = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        public readonly List<ChatterExchangeDef> Exchanges = new List<ChatterExchangeDef>();
        public readonly List<string> Errors = new List<string>();

        public const int MaxLineChars = 240;

        public void Clear()
        {
            Events.Clear();
            Lists.Clear();
            Exchanges.Clear();
            Errors.Clear();
        }

        public void Load(string source, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            ChatterEventDef evt = null;
            ChatterExchangeDef exchange = null;
            List<string> list = null;
            string[] rows = text.Split('\n');
            for (int n = 0; n < rows.Length; n++)
            {
                string row = rows[n].Trim();
                if (row.Length == 0 || row[0] == '#') continue;
                string error = null;
                switch (row[0])
                {
                    case '=':
                        evt = null; exchange = null;
                        string name = row.Substring(1).Trim().ToLowerInvariant();
                        if (!IsName(name)) { list = null; error = "bad token list name"; break; }
                        if (!Lists.TryGetValue(name, out list)) Lists[name] = list = new List<string>();
                        break;
                    case '@':
                        list = null; exchange = null;
                        evt = ReadEvent(row, out error);
                        break;
                    case '>':
                        list = null; evt = null;
                        exchange = ReadExchange(row, out error);
                        break;
                    default:
                        if (list != null) list.Add(Clean(row));
                        else if (evt != null) error = ReadLine(evt, row);
                        else if (exchange != null) error = ReadStep(exchange, row);
                        else error = "text outside a block";
                        break;
                }
                if (error != null) Errors.Add(source + ":" + (n + 1) + ": " + error);
            }

            for (int i = Exchanges.Count - 1; i >= 0; i--)
                if (Exchanges[i].Steps.Count == 0) { Errors.Add(source + ": exchange '" + Exchanges[i].Id + "' has no lines"); Exchanges.RemoveAt(i); }
            ResolveThrottles();
        }

        private void ResolveThrottles()
        {
            var groups = new Dictionary<string, float>(StringComparer.Ordinal);
            foreach (ChatterEventDef e in Events.Values)
                if (e.Group != null) groups[e.Group] = groups.TryGetValue(e.Group, out float s) ? System.Math.Max(s, e.Cooldown) : e.Cooldown;
            foreach (ChatterEventDef e in Events.Values)
            {
                e.Throttle = e.Group != null ? "group:" + e.Group : e.Cooldown > 0f ? e.Id : null;
                e.ThrottleSeconds = e.Group != null ? groups[e.Group] : e.Cooldown;
            }
        }

        private ChatterEventDef ReadEvent(string row, out string error)
        {
            error = null;
            string[] parts = row.Substring(1).Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 || !IsName(parts[0].ToLowerInvariant())) { error = "bad event id"; return null; }
            string id = parts[0].ToLowerInvariant();
            if (!Events.TryGetValue(id, out ChatterEventDef evt)) Events[id] = evt = new ChatterEventDef { Id = id };
            for (int i = 1; i < parts.Length; i++)
            {
                string part = parts[i];
                int eq = part.IndexOf('=');
                if (eq < 0)
                {
                    if (Enum.TryParse(part, true, out ChatterPriority p) && Enum.IsDefined(typeof(ChatterPriority), p)) evt.Priority = p;
                    else error = "unknown priority '" + part + "'";
                    continue;
                }
                string option = part.Substring(0, eq).ToLowerInvariant(), value = part.Substring(eq + 1).ToLowerInvariant();
                if (option == "cd" && float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float seconds) && seconds >= 0f && seconds <= 3600f)
                    evt.Cooldown = seconds;
                else if (option == "group" && IsName(value)) evt.Group = value;
                else error = "bad option '" + part + "'";
            }
            return evt;
        }

        private ChatterExchangeDef ReadExchange(string row, out string error)
        {
            error = null;
            string[] parts = row.Substring(1).Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 || !IsName(parts[0].ToLowerInvariant())) { error = "bad exchange id"; return null; }
            var exchange = new ChatterExchangeDef { Id = parts[0].ToLowerInvariant() };
            for (int i = 1; i < parts.Length; i++)
            {
                if (parts[i].StartsWith("when=", StringComparison.OrdinalIgnoreCase))
                    exchange.When = parts[i].Substring(5).ToLowerInvariant().Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                else error = "unknown option '" + parts[i] + "'";
            }
            Exchanges.RemoveAll(x => x.Id == exchange.Id);
            Exchanges.Add(exchange);
            return exchange;
        }

        private static string ReadLine(ChatterEventDef evt, string row)
        {
            if (row == "!replace") { evt.Lines.Clear(); return null; }
            int close = row.IndexOf(']');
            if (row[0] != '[' || close < 2) return "a line starts with [who]";
            string[] tags = row.Substring(1, close - 1).ToLowerInvariant().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (tags.Length == 0) return "a line needs who and words";
            string prefix = evt.Id + "|" + tags[0];
            string error = Compose(prefix, row.Substring(close + 1), out string text, out string spoken, out string[] tokens, out ChatterSegment[] segments);
            if (error != null) return error;
            var need = new List<string>();
            var forbid = new List<string>();
            for (int i = 1; i < tags.Length; i++)
            {
                if (tags[i][0] == '!') forbid.Add(tags[i].Substring(1)); else need.Add(tags[i]);
            }
            evt.Lines.Add(new ChatterLineDef
            {
                Who = tags[0], Text = text, Spoken = spoken, Tokens = tokens, Segments = segments, Need = need.ToArray(), Forbid = forbid.ToArray(),
                Id = Hash(prefix + "|" + spoken),
            });
            return null;
        }

        private static string ReadStep(ChatterExchangeDef exchange, string row)
        {
            int role = row[0] - 'A';
            int colon = row.IndexOf(':');
            if (role < 0 || role >= ChatterExchangeDef.MaxRoles || colon < 1) return "an exchange line is ROLE[who]: words, roles A to D";
            string head = row.Substring(1, colon - 1).Trim().ToLowerInvariant();
            string prefix = exchange.Id + "|" + exchange.Steps.Count;
            string error = Compose(prefix, row.Substring(colon + 1), out string text, out string spoken, out string[] tokens, out ChatterSegment[] segments);
            if (error != null) return error == NoWords ? "an exchange line needs words" : error;
            string who = null;
            if (head.Length > 0)
            {
                if (head[0] != '[' || head[head.Length - 1] != ']' || head.Length < 3) return "who is written [who]";
                who = head.Substring(1, head.Length - 2).Trim();
            }
            if (role > exchange.RoleWho.Count) return "roles are introduced in order";
            if (role == exchange.RoleWho.Count) exchange.RoleWho.Add(who ?? "*");
            else if (who != null && who != exchange.RoleWho[role]) return "a role keeps the who of its first line";
            exchange.Steps.Add(new ChatterStepDef { Role = role, Text = text, Spoken = spoken, Tokens = tokens, Segments = segments, Id = Hash(prefix + "|" + spoken) });
            return null;
        }

        private const string NoWords = "a line needs who and words";

        // "words <bra>{ subtitle only <base>}": the subtitle shows everything, the voice says the text outside {...}.
        // Spoken text splits at tokens into fragments recorded as Hash(prefix|fragment); a token-free line's one fragment key is its line Id.
        private static string Compose(string prefix, string raw, out string text, out string spoken, out string[] tokens, out ChatterSegment[] segments)
        {
            text = spoken = null;
            tokens = Array.Empty<string>();
            segments = Array.Empty<ChatterSegment>();
            var shown = new StringBuilder(raw.Length);
            var said = new StringBuilder(raw.Length);
            bool inside = false;
            foreach (char c in raw)
            {
                if (c == '{') { if (inside) return "nested {"; inside = true; continue; }
                if (c == '}') { if (!inside) return "} without {"; inside = false; continue; }
                shown.Append(c);
                if (!inside) said.Append(c);
            }
            if (inside) return "unclosed {";
            text = Clean(shown.ToString());
            spoken = Clean(said.ToString());
            if (text.Length == 0) return NoWords;
            if (!ReadTokens(text, out tokens) || !ReadTokens(spoken, out _)) return "unclosed <token>";

            List<ChatterSegment> list = null;
            int from = 0;
            for (int at = spoken.IndexOf('<'); at >= 0; at = spoken.IndexOf('<', from))
            {
                int end = spoken.IndexOf('>', at);
                Fragment(ref list, prefix, spoken.Substring(from, at - from));
                string name = spoken.Substring(at + 1, end - at - 1).ToLowerInvariant();
                if (ChatterSpeech.Speakable(name)) (list ?? (list = new List<ChatterSegment>())).Add(new ChatterSegment(null, null, name));
                from = end + 1;
            }
            Fragment(ref list, prefix, spoken.Substring(from));
            if (list != null) segments = list.ToArray();
            return null;
        }

        private static void Fragment(ref List<ChatterSegment> list, string prefix, string fragment)
        {
            fragment = fragment.Trim();
            foreach (char c in fragment)
                if (char.IsLetterOrDigit(c))
                {
                    (list ?? (list = new List<ChatterSegment>())).Add(new ChatterSegment(Hash(prefix + "|" + fragment), fragment, null));
                    return;
                }
        }

        private static bool ReadTokens(string text, out string[] tokens)
        {
            tokens = Array.Empty<string>();
            List<string> found = null;
            for (int at = text.IndexOf('<'); at >= 0; at = text.IndexOf('<', at + 1))
            {
                int end = text.IndexOf('>', at);
                if (end < 0) return false;
                string name = text.Substring(at + 1, end - at - 1).ToLowerInvariant();
                if (!IsName(name)) return false;
                (found ?? (found = new List<string>())).Add(name);
                at = end;
            }
            if (found != null) tokens = found.ToArray();
            return true;
        }

        private static bool IsName(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length > 64) return false;
            foreach (char c in value)
                if (!(c >= 'a' && c <= 'z') && !(c >= '0' && c <= '9') && c != '.' && c != '_' && c != '-') return false;
            return true;
        }

        public static string Clean(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "";
            var sb = new StringBuilder(text.Length);
            bool space = false;
            foreach (char raw in text.Trim())
            {
                char c = char.IsControl(raw) ? ' ' : raw;
                if (c == ' ') { if (space) continue; space = true; }
                else space = false;
                sb.Append(c);
                if (sb.Length >= MaxLineChars) break;
            }
            return sb.ToString();
        }

        private static string Hash(string value) => BoscaliSummer.Core.Math.Deterministic.HashString(value).ToString("x8");
    }
}
