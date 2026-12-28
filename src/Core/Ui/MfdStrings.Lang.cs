using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// Every wording of the panels is a static field of this class, and a language file replaces the fields. Its keys are
/// "Class.Field"; "{0}" is a value and "{0:track|tracks}" picks the plural form for value 0.
/// </summary>
internal static partial class MfdStrings
{
    internal const string English = "en";

    /// <summary>Language code of the wording in the fields now.</summary>
    internal static string Language { get; private set; } = English;

    /// <summary>A value for a template: text, or a number that can also choose a plural form.</summary>
    internal readonly struct Arg
    {
        private readonly string text;
        private readonly int number;

        private Arg(string text, int number) { this.text = text; this.number = number; }

        public static implicit operator Arg(string value) => new Arg(value ?? "", 0);
        public static implicit operator Arg(int value) => new Arg(null, value);

        internal void AppendTo(StringBuilder sb)
        {
            if (text != null) sb.Append(text);
            else sb.Append(number.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>The number, also when the caller had already written it as text. Fractions count as "many".</summary>
        internal int Count => text == null ? number : int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : 5;
    }

    [ThreadStatic] private static StringBuilder scratch;

    private static string F(string template, Arg a = default, Arg b = default, Arg c = default, Arg d = default,
        Arg e = default, Arg f = default, Arg g = default, Arg h = default)
    {
        StringBuilder sb = scratch ??= new StringBuilder(256);
        sb.Clear();
        for (int i = 0; i < template.Length; i++)
        {
            if (!Hole(template, i, out int index, out int end)) { sb.Append(template[i]); continue; }
            Arg value = index switch { 0 => a, 1 => b, 2 => c, 3 => d, 4 => e, 5 => f, 6 => g, _ => h };
            if (template[i + 2] == '}') value.AppendTo(sb);
            else AppendPlural(sb, template, i + 3, end, PluralForm(Language, value.Count));
            i = end;
        }
        return sb.ToString();
    }

    // {0} or {0:one|many} starting at i; anything else is ordinary text.
    private static bool Hole(string t, int i, out int index, out int end)
    {
        index = end = 0;
        if (t[i] != '{' || i + 2 >= t.Length || t[i + 1] < '0' || t[i + 1] > '7' || (t[i + 2] != '}' && t[i + 2] != ':')) return false;
        index = t[i + 1] - '0';
        end = t.IndexOf('}', i);
        return end > 0;
    }

    private static void AppendPlural(StringBuilder sb, string t, int from, int end, int form)
    {
        while (form > 0)
        {
            int bar = t.IndexOf('|', from, end - from);
            if (bar < 0) break;
            from = bar + 1;
            form--;
        }
        int stop = t.IndexOf('|', from, end - from);
        sb.Append(t, from, (stop < 0 ? end : stop) - from);
    }

    /// <summary>Which of a word's forms goes with n: "one", then "few" where the language has it, then "many".</summary>
    internal static int PluralForm(string language, int n)
    {
        int ten = System.Math.Abs(n % 10), hundred = System.Math.Abs(n % 100);
        bool few = ten >= 2 && ten <= 4 && (hundred < 12 || hundred > 14);
        switch (language.Length > 2 ? language.Substring(0, 2) : language)
        {
            case "zh": case "ja": case "ko": case "vi": case "th": case "id": return 0;
            case "fr": case "pt": return n <= 1 ? 0 : 1;
            case "pl": return n == 1 ? 0 : few ? 1 : 2;
            case "ru": case "uk": case "be": return ten == 1 && hundred != 11 ? 0 : few ? 1 : 2;
            case "cs": case "sk": return n == 1 ? 0 : n >= 2 && n <= 4 ? 1 : 2;
            default: return n == 1 ? 0 : 1;
        }
    }

    /// <summary>One translatable wording: its key, and the field or array slot that holds it.</summary>
    internal readonly struct Entry
    {
        public readonly string Key;
        private readonly FieldInfo field;
        private readonly Array array;
        private readonly int slot;

        internal Entry(string key, FieldInfo field, Array array = null, int slot = 0) { Key = key; this.field = field; this.array = array; this.slot = slot; }

        public string Text
        {
            get => array is (string Desk, string Text)[] news ? news[slot].Text : array is string[] list ? list[slot] : (string)field.GetValue(null);
            set
            {
                if (array is (string Desk, string Text)[] news) news[slot].Text = value;
                else if (array is string[] list) list[slot] = value;
                else field.SetValue(null, value);
            }
        }
    }

    /// <summary>All wordings with at least one letter, in the order of the source files.</summary>
    internal static List<Entry> Entries()
    {
        var all = new List<Entry>(4096);
        Collect(typeof(MfdStrings), "", all);
        return all;
    }

    private static void Collect(Type type, string path, List<Entry> all)
    {
        foreach (FieldInfo field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
        {
            if (field.IsLiteral || field.Name.IndexOf('<') >= 0) continue;
            string key = path + field.Name;
            if (field.FieldType == typeof(string)) Add(new Entry(key, field));
            else if (field.FieldType == typeof(string[]) || field.FieldType == typeof((string, string)[]))
            {
                var array = (Array)field.GetValue(null);
                for (int i = 0; i < array.Length; i++) Add(new Entry(key + "." + i.ToString(CultureInfo.InvariantCulture), field, array, i));
            }
        }
        foreach (Type nested in type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
            if (nested.IsClass && nested.IsAbstract && nested.IsSealed) Collect(nested, path + nested.Name + ".", all);

        void Add(Entry entry)
        {
            string text = entry.Text;
            if (text == null) return;
            foreach (char c in text) if (char.IsLetter(c)) { all.Add(entry); return; }
        }
    }

    private static Dictionary<string, string> english;
    private static readonly Dictionary<string, string> source = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// Switches the wording: "fields" by key, "texts" by English text. What a language does not cover stays English, and so does
    /// everything when both are null. Returns how many wordings it replaced.
    /// </summary>
    internal static int Apply(string language, IReadOnlyDictionary<string, string> fields, IReadOnlyDictionary<string, string> texts, Action<string> warn)
    {
        List<Entry> all = Entries();
        if (english == null)
        {
            if (fields == null && texts == null) return 0;
            english = new Dictionary<string, string>(all.Count, StringComparer.Ordinal);
            foreach (Entry e in all) english[e.Key] = e.Text;
        }
        ClearTexts();
        source.Clear();
        Language = fields == null && texts == null ? English : language;
        int used = 0;
        if (texts != null)
            foreach (KeyValuePair<string, string> pair in texts)
                if (Usable(pair.Key, pair.Key, pair.Value)) { AddText(pair.Key, pair.Value); used++; }
        foreach (Entry found in all)
        {
            Entry entry = found;
            if (!english.TryGetValue(entry.Key, out string original)) continue;
            string text = null;
            bool translated = fields != null && fields.TryGetValue(entry.Key, out text) && Usable(entry.Key, original, text);
            entry.Text = translated ? text : original;
            if (!translated) continue;
            used++;
            // The same words also turn up outside this class, for example in a line an English host sent.
            AddText(original, text);
            source.TryAdd(text, original);
        }
        return used;

        bool Usable(string key, string original, string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            if ((Holes(text) & ~Holes(original)) == 0) return true;
            warn?.Invoke(key + " asks for a value the English text does not have");
            return false;
        }
    }

    /// <summary>The English wording behind a field's text, for code that has to recognise it.</summary>
    internal static string Source(string shown) => shown != null && source.TryGetValue(shown, out string original) ? original : shown;

    /// <summary>The values a template uses, one bit each.</summary>
    internal static int Holes(string template)
    {
        int used = 0;
        for (int i = 0; i < template.Length; i++) if (Hole(template, i, out int index, out _)) used |= 1 << index;
        return used;
    }
}
