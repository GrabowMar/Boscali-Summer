using System;
using System.Collections.Generic;
using System.Globalization;

namespace BoscaliSummer.Core.Ui.Pure;

public enum AvColorRef
{
    None,
    Fixed,
    Accent,
    Friendly,
    Warning,
    Alert,
    Hostile,
    Neutral,
    Selected,
}

public readonly struct AvPaint
{
    public readonly AvColorRef Kind;
    public readonly Rgba Value;
    public readonly float Alpha;

    public AvPaint(Rgba value)
    {
        Kind = AvColorRef.Fixed;
        Value = value;
        Alpha = value.A;
    }

    public AvPaint(AvColorRef kind, float alpha)
    {
        Kind = kind;
        Value = default;
        Alpha = alpha;
    }

    public bool HasValue => Kind != AvColorRef.None;

    public static AvPaint None => default;
}

public struct AvStyle
{
    public AvPaint Background;
    public AvPaint Color;
    public AvPaint Border;
    public AvPaint Rail;

    public AvStyle Merge(AvStyle over)
    {
        AvStyle r = this;
        if (over.Background.HasValue) r.Background = over.Background;
        if (over.Color.HasValue) r.Color = over.Color;
        if (over.Border.HasValue) r.Border = over.Border;
        if (over.Rail.HasValue) r.Rail = over.Rail;
        return r;
    }
}

/// <summary>
/// Reads the CSS-like .avss theme text and answers which background, text, border and edge colour a widget class has in a
/// state such as hover; faults are listed, not thrown.
/// </summary>
public sealed class AvStyleSheet
{
    private sealed class Rule
    {
        public string[] Classes;
        public string State;
        public AvStyle Style;
    }

    private readonly Dictionary<string, string> vars =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    private readonly List<Rule> rules = new List<Rule>();

    private readonly Dictionary<string, AvStyle> cache =
        new Dictionary<string, AvStyle>(StringComparer.Ordinal);

    private readonly Dictionary<string, Dictionary<string, AvStyle>> stateCache =
        new Dictionary<string, Dictionary<string, AvStyle>>(StringComparer.Ordinal);

    private readonly Dictionary<string, AvPaint> paints =
        new Dictionary<string, AvPaint>(StringComparer.OrdinalIgnoreCase);

    public List<string> Errors { get; } = new List<string>();

    public int RuleCount => rules.Count;

    public static AvStyleSheet Parse(string text)
    {
        var sheet = new AvStyleSheet();
        if (string.IsNullOrEmpty(text)) return sheet;

        string stripped = StripComments(text, sheet);

        int i = 0;
        int line = 1;

        while (i < stripped.Length)
        {
            while (i < stripped.Length && char.IsWhiteSpace(stripped[i]))
            {
                if (stripped[i] == '\n') line++;
                i++;
            }
            if (i >= stripped.Length) break;

            int braceAt = stripped.IndexOf('{', i);
            if (braceAt < 0)
            {
                sheet.Errors.Add("line " + line + ": selector with no block");
                break;
            }

            string selector = stripped.Substring(i, braceAt - i).Trim();
            int selectorLine = line;
            for (int k = i; k < braceAt; k++) if (stripped[k] == '\n') line++;

            int close = stripped.IndexOf('}', braceAt);
            if (close < 0)
            {
                sheet.Errors.Add("line " + selectorLine + ": unclosed block for '" + selector + "'");
                break;
            }

            string body = stripped.Substring(braceAt + 1, close - braceAt - 1);
            for (int k = braceAt; k < close; k++) if (stripped[k] == '\n') line++;

            sheet.AddBlock(selector, body, selectorLine);
            i = close + 1;
        }

        return sheet;
    }

    private static string StripComments(string text, AvStyleSheet sheet)
    {
        var sb = new System.Text.StringBuilder(text.Length);
        int i = 0;
        while (i < text.Length)
        {
            if (i + 1 < text.Length && text[i] == '/' && text[i + 1] == '*')
            {
                int end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (end < 0)
                {
                    sheet.Errors.Add("unterminated comment");
                    break;
                }

                for (int k = i; k < end; k++) if (text[k] == '\n') sb.Append('\n');
                i = end + 2;
                continue;
            }
            sb.Append(text[i]);
            i++;
        }
        return sb.ToString();
    }

    private void AddBlock(string selector, string body, int line)
    {
        if (selector.StartsWith(":root", StringComparison.OrdinalIgnoreCase))
        {
            foreach (KeyValuePair<string, string> pair in SplitDeclarations(body))
                vars[pair.Key] = pair.Value;
            return;
        }

        foreach (string one in selector.Split(','))
        {
            string sel = one.Trim();
            if (sel.Length == 0) continue;

            if (sel[0] != '.')
            {
                Errors.Add("line " + line + ": '" + sel + "' is not a class selector");
                continue;
            }

            string state = null;
            int colon = sel.IndexOf(':');
            if (colon >= 0)
            {
                state = sel.Substring(colon + 1).Trim().ToLowerInvariant();
                sel = sel.Substring(0, colon);
            }

            string[] classes = sel.Split(new[] { '.' }, StringSplitOptions.RemoveEmptyEntries);
            if (classes.Length == 0)
            {
                Errors.Add("line " + line + ": empty class selector");
                continue;
            }

            rules.Add(new Rule
            {
                Classes = classes,
                State = string.IsNullOrEmpty(state) ? null : state,
                Style = BuildStyle(body, line),
            });
        }
    }

    private static IEnumerable<KeyValuePair<string, string>> SplitDeclarations(string body)
    {
        foreach (string raw in body.Split(';'))
        {
            string decl = raw.Trim();
            if (decl.Length == 0) continue;

            int colon = decl.IndexOf(':');
            if (colon <= 0) continue;

            yield return new KeyValuePair<string, string>(
                decl.Substring(0, colon).Trim(),
                decl.Substring(colon + 1).Trim());
        }
    }

    private AvStyle BuildStyle(string body, int line)
    {
        var style = new AvStyle();

        foreach (KeyValuePair<string, string> decl in SplitDeclarations(body))
        {
            string prop = decl.Key.ToLowerInvariant();
            string[] parts = Resolve(decl.Value).Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) continue;

            switch (prop)
            {
                case "background": style.Background = ParsePaint(parts, 0, line); break;
                case "color": style.Color = ParsePaint(parts, 0, line); break;

                case "border":
                    style.Border = ParsePaint(parts, parts.Length >= 2 && TryNumber(parts[0], out _) ? 1 : 0, line);
                    break;

                case "rail":
                    style.Rail = ParsePaint(parts, parts.Length >= 2 && TryNumber(parts[0], out _) ? 1 : 0, line);
                    break;

                case "height":
                case "width":
                case "grow":
                case "opacity":
                case "stroke":
                case "dash":
                case "glow":
                    break;

                default:
                    Errors.Add("line " + line + ": unknown property '" + prop + "'");
                    break;
            }
        }

        return style;
    }

    private string Resolve(string value)
    {
        string current = value;
        for (int depth = 0; depth < 8; depth++)
        {
            string key = current.Trim();
            if (!vars.TryGetValue(key, out string next)) break;
            if (string.Equals(next.Trim(), key, StringComparison.OrdinalIgnoreCase)) break;
            current = next;
        }
        return current;
    }

    private AvPaint ParsePaint(string[] parts, int from, int line)
    {
        string token = Resolve(parts[from]).Trim();
        string[] expanded = token.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);

        AvColorRef kind = ThemeRef(expanded[0]);
        if (kind != AvColorRef.None && kind != AvColorRef.Fixed)
        {
            float alpha = 1f;
            // Component opacity overrides the palette default, including explicit transparency.
            if (parts.Length > from + 1 && TryAlpha(parts[from + 1], out float a)) alpha = a;
            else if (expanded.Length > 1 && TryAlpha(expanded[1], out float aliasAlpha)) alpha = aliasAlpha;
            return new AvPaint(kind, alpha);
        }

        string hex = expanded[0];

        if (!TryHex(hex, out Rgba rgb))
        {
            Errors.Add("line " + line + ": '" + hex + "' is not a colour or a known variable");
            return AvPaint.None;
        }

        if (parts.Length > from + 1 && TryAlpha(parts[from + 1], out float na))
            return new AvPaint(rgb.WithAlpha(na));

        if (expanded.Length > 1 && TryAlpha(expanded[1], out float ea))
            return new AvPaint(rgb.WithAlpha(ea));

        return new AvPaint(rgb);
    }

    private static AvColorRef ThemeRef(string token)
    {
        switch (token.ToLowerInvariant())
        {
            case "accent": return AvColorRef.Accent;
            case "friendly": return AvColorRef.Friendly;
            case "warning": return AvColorRef.Warning;
            case "alert": return AvColorRef.Alert;
            case "hostile": return AvColorRef.Hostile;
            case "neutral": return AvColorRef.Neutral;
            case "selected": return AvColorRef.Selected;
            default: return AvColorRef.None;
        }
    }

    private static bool TryHex(string token, out Rgba value)
    {
        value = default;
        if (string.IsNullOrEmpty(token) || token[0] != '#') return false;

        string h = token.Substring(1);
        if (h.Length != 6 && h.Length != 8) return false;

        if (!int.TryParse(h.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int r) ||
            !int.TryParse(h.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int g) ||
            !int.TryParse(h.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int b))
            return false;

        float a = 1f;
        if (h.Length == 8)
        {
            if (!int.TryParse(h.AsSpan(6, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int ai))
                return false;
            a = ai / 255f;
        }

        value = new Rgba(r / 255f, g / 255f, b / 255f, a);
        return true;
    }

    private static bool TryAlpha(string token, out float alpha)
    {
        alpha = 1f;
        if (string.IsNullOrEmpty(token)) return false;
        if (int.TryParse(token, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int v) &&
            token.Length <= 2)
        {
            alpha = v / 255f;
            return true;
        }
        return false;
    }

    private static bool TryNumber(string token, out float value) =>
        float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    public AvStyle Resolve(string classes, string state = null)
    {
        if (string.IsNullOrEmpty(classes)) return default;

        Dictionary<string, AvStyle> byClass = cache;
        if (state != null && !stateCache.TryGetValue(state, out byClass))
            stateCache[state] = byClass = new Dictionary<string, AvStyle>(StringComparer.Ordinal);
        if (byClass.TryGetValue(classes, out AvStyle hit)) return hit;

        string[] have = classes.Split(new[] { ' ', '\t', '.' }, StringSplitOptions.RemoveEmptyEntries);

        var style = new AvStyle();

        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 0; i < rules.Count; i++)
            {
                Rule rule = rules[i];
                bool isState = rule.State != null;
                if (pass == 0 && isState) continue;
                if (pass == 1 && !isState) continue;
                if (isState && !string.Equals(rule.State, state, StringComparison.OrdinalIgnoreCase)) continue;
                if (!Matches(rule.Classes, have)) continue;

                style = style.Merge(rule.Style);
            }
        }

        byClass[classes] = style;
        return style;
    }

    private static bool Matches(string[] want, string[] have)
    {
        for (int i = 0; i < want.Length; i++)
        {
            bool found = false;
            for (int j = 0; j < have.Length; j++)
            {
                if (string.Equals(want[i], have[j], StringComparison.OrdinalIgnoreCase))
                {
                    found = true;
                    break;
                }
            }
            if (!found) return false;
        }
        return true;
    }

    public AvPaint Paint(string name, Rgba fallback)
    {
        if (paints.TryGetValue(name, out AvPaint cached)) return cached;
        if (!vars.TryGetValue(name, out string raw)) return new AvPaint(fallback);
        string[] parts = raw.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return new AvPaint(fallback);
        AvPaint parsed = ParsePaint(parts, 0, 0);

        if (parsed.HasValue) paints[name] = parsed;
        return parsed.HasValue ? parsed : new AvPaint(fallback);
    }
}
