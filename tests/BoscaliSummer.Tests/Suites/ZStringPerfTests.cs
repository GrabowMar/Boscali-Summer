using System;
using System.Globalization;
using System.IO;
using System.Text;
using BoscaliSummer.Core.Ui.Pure;
using Cysharp.Text;

namespace BoscaliSummer.Tests.Suites;

internal static class ZStringPerfTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("ZString & AvZString Perf");

        TestRunner.Run("Utf16ValueStringBuilder matches formatting parity for primitives, formats, slices, and empty values", () =>
        {
            using var sb = ZString.CreateStringBuilder();
            TestRunner.AssertEqual(0, sb.Length, "initial length");
            TestRunner.AssertEqual(string.Empty, sb.ToString(), "empty ToString");

            sb.Append((string)null);
            sb.Append(string.Empty);
            sb.Append("hello world", 6, 5);
            sb.Append(' ');
            sb.Append('x', 0);
            sb.Append('!', 3);
            sb.Append(' ');
            sb.Append("span".AsSpan());
            sb.Append(' ');
            sb.Append(new[] { 'a', 'b', 'c', 'd' }, 1, 2);
            sb.Append(' ');
            sb.Append(true);
            sb.Append(' ');
            sb.Append(false);
            sb.Append(' ');
            sb.Append(-42);
            sb.Append(' ');
            sb.Append(7, "D4");
            sb.Append(' ');
            sb.Append(0x2A, "X4".AsSpan());
            sb.Append(' ');
            sb.Append(12, (string)null);
            sb.Append(' ');
            sb.Append(4294967295u);
            sb.Append(' ');
            sb.Append(1234567890123L);
            sb.Append(' ');
            sb.Append(18446744073709551615UL);
            sb.Append(' ');
            sb.Append(12.5f, "F1");
            sb.Append(' ');
            sb.Append(98.765, "F2");

            string expected = string.Join(" ", new[]
            {
                "world",
                "!!!",
                "span",
                "bc",
                "True",
                "False",
                "-42",
                "0007",
                "002A",
                "12",
                4294967295u.ToString(CultureInfo.InvariantCulture),
                1234567890123L.ToString(CultureInfo.InvariantCulture),
                18446744073709551615UL.ToString(CultureInfo.InvariantCulture),
                12.5f.ToString("F1", CultureInfo.InvariantCulture),
                98.765.ToString("F2", CultureInfo.InvariantCulture),
            });
            TestRunner.AssertEqual(expected, sb.ToString(), "formatted string parity");

            sb.Clear();
            sb.AppendLine("one");
            sb.AppendLine("two".AsSpan());
            sb.AppendLine();
            TestRunner.AssertEqual("one" + Environment.NewLine + "two" + Environment.NewLine + Environment.NewLine, sb.ToString(), "AppendLine parity");

            var copy = new StringBuilder();
            sb.CopyTo(copy);
            TestRunner.AssertEqual(sb.ToString(), copy.ToString(), "CopyTo(StringBuilder)");

            char[] small = new char[2];
            TestRunner.Assert(!sb.TryCopyTo(small, out int zeroWritten) && zeroWritten == 0, "TryCopyTo rejects small span");
            char[] big = new char[sb.Length];
            TestRunner.Assert(sb.TryCopyTo(big, out int written) && written == sb.Length, "TryCopyTo fills exact span");
            TestRunner.AssertEqual(sb.ToString(), new string(big, 0, written), "TryCopyTo contents");
        });

        TestRunner.Run("Utf16ValueStringBuilder grows cleanly beyond DefaultBufferSize and wide format output", () =>
        {
            using (var sb = ZString.CreateStringBuilder())
            {
                for (int i = 0; i < 250; i++) sb.Append("0123456789");
                TestRunner.AssertEqual(2500, sb.Length, "grown length");
                TestRunner.Assert(sb.Capacity >= 2500, "grown capacity");
                string result = sb.ToString();
                TestRunner.Assert(result.StartsWith("0123456789", StringComparison.Ordinal) && result.EndsWith("0123456789", StringComparison.Ordinal), "grown content intact");
            }

            using (var wide = ZString.CreateStringBuilder())
            {
                wide.Append(7, "D1500");
                TestRunner.AssertEqual(1500, wide.Length, "wide numeric format length");
                string s = wide.ToString();
                TestRunner.AssertEqual('0', s[0], "wide leading zero");
                TestRunner.AssertEqual('7', s[1499], "wide trailing digit");
            }
        });

        TestRunner.Run("notNested scratch buffer enforces nesting guard, survives growth past 31111, and handles double Dispose and default struct", () =>
        {
            var outer = ZString.CreateStringBuilder(notNested: true);
            try
            {
                TestRunner.AssertThrows<InvalidOperationException>(() =>
                {
                    using var nested = ZString.CreateStringBuilder(notNested: true);
                }, "nested notNested builder");

                outer.Append('Z', 40000);
                TestRunner.AssertEqual(40000, outer.Length, "scratch grown beyond 31111");
                TestRunner.AssertEqual('Z', outer.AsSpan()[39999], "scratch grown tail char");
            }
            finally
            {
                outer.Dispose();
                outer.Dispose();
            }

            using (var reused = ZString.CreateStringBuilder(notNested: true))
            {
                TestRunner.AssertEqual(0, reused.Length, "reused scratch length reset");
                TestRunner.Assert(reused.Capacity >= 31111, "reused scratch kept intact without pooling corruption");
                reused.Append("ok");
                TestRunner.AssertEqual("ok", reused.ToString(), "reused scratch write");
            }

            Utf16ValueStringBuilder def = default;
            TestRunner.AssertEqual(0, def.AsSpan().Length, "default AsSpan");
            TestRunner.AssertEqual(0, def.AsMemory().Length, "default AsMemory");
            TestRunner.Assert(def.AsArraySegment().Array != null && def.AsArraySegment().Count == 0, "default AsArraySegment non-null");
            TestRunner.AssertEqual(string.Empty, def.ToString(), "default ToString");
            def.Append("lazy");
            TestRunner.AssertEqual("lazy", def.ToString(), "default lazy Append");
            def.Dispose();
        });

        TestRunner.Run("AvBindMath.HashChars offset overload slices accurately and returns non-zero basis for empty input", () =>
        {
            const ulong Basis = 14695981039346656037UL;
            char[] buf = "xxALPHAyy".ToCharArray();
            char[] exact = "ALPHA".ToCharArray();

            TestRunner.AssertEqual(AvBindMath.HashChars(exact, exact.Length), AvBindMath.HashChars(buf, 2, 5), "slice hash matches standalone");
            TestRunner.Assert(AvBindMath.HashChars(buf, 2, 5) != AvBindMath.HashChars(buf, 0, 5), "distinct slices differ");
            TestRunner.AssertEqual(Basis, AvBindMath.HashChars(null, 0, 5), "null buffer basis");
            TestRunner.AssertEqual(Basis, AvBindMath.HashChars(buf, 2, 0), "zero length basis");
            TestRunner.AssertEqual(Basis, AvBindMath.HashChars(buf, -1, 3), "negative offset basis");
            TestRunner.AssertEqual(Basis, AvBindMath.HashChars(buf, buf.Length, 1), "past-end offset basis");
            TestRunner.Assert(Basis != 0UL, "empty hash basis is non-zero");
        });

        TestRunner.Run("Warm steady-state ZString formatting allocates zero bytes on current thread", () =>
        {
            ulong acc = 0UL;
            for (int i = 0; i < 5; i++)
            {
                var sb = ZString.CreateStringBuilder();
                try
                {
                    FormatTelemetrySample(ref sb, i);
                    ArraySegment<char> seg = sb.AsArraySegment();
                    acc ^= AvBindMath.HashChars(seg.Array, seg.Offset, seg.Count);
                }
                finally
                {
                    sb.Dispose();
                }
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++)
            {
                var sb = ZString.CreateStringBuilder();
                try
                {
                    FormatTelemetrySample(ref sb, i);
                    ArraySegment<char> seg = sb.AsArraySegment();
                    ulong hash = AvBindMath.HashChars(seg.Array, seg.Offset, seg.Count);
                    if (hash == 0UL) hash = 1UL;
                    acc ^= hash + (ulong)sb.AsSpan().Length;
                }
                finally
                {
                    sb.Dispose();
                }
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            TestRunner.Assert(acc != 0UL, "hash accumulator non-zero");
            TestRunner.AssertEqual(0L, allocated, "Steady-state ZString formatting allocated bytes");
        });

        TestRunner.Run("ZString license, notice, and UI migration source contracts hold", () =>
        {
            string license = Read("src", "Core", "Ui", "ThirdParty", "ZString", "LICENSE.txt");
            AssertContains(license, "MIT License", "ZString LICENSE is MIT");
            AssertContains(license, "Copyright (c) 2020 Cysharp, Inc.", "ZString copyright retained");

            string notice = Read("src", "Core", "Ui", "ThirdParty", "ZString", "NOTICE.txt");
            AssertContains(notice, "3156134075b89a162fe95350a2e92a4c85ccca59", "ZString commit SHA pinned");

            string zstringSrc = Read("src", "Core", "Ui", "ThirdParty", "ZString", "ZString.cs");
            AssertNotContains(zstringSrc, "System.Runtime.CompilerServices.Unsafe", "No Unsafe package dependency");
            AssertNotContains(zstringSrc, "Array.MaxLength", "netstandard2.1 compatibility (no Array.MaxLength)");

            string avZString = Read("src", "Core", "Ui", "AvZString.cs");
            AssertContains(avZString, "label.SetCharArray(array, seg.Offset, seg.Count);", "AvZString applies via SetCharArray");
            AssertContains(avZString, "if (hash == 0UL) hash = 1UL;", "AvZString enforces non-zero sentinel");
            AssertContains(avZString, "AvBindMath.HashChars(seg.Array, seg.Offset, seg.Count)", "AvZString hashes ArraySegment slice");

            string avNote = Read("src", "Core", "Ui", "Fui", "AvNote.cs");
            AssertContains(avNote, "public void Set(ref Utf16ValueStringBuilder body, AvState tint)", "AvNote exposes ZString overload");
            AssertContains(avNote, "text.SetCharArray(textBuffer, 0, len);", "AvNote preserves StringBuilder SetCharArray path");
            AssertContains(avNote, "text.GetPreferredValues(", "AvNote measures char-array mode via GetPreferredValues");

            string avText = Read("src", "Core", "Ui", "Fui", "AvText.cs");
            AssertContains(avText, "AvZString.Set(t, ref sb, ref lastHash)", "AvText delegates ZString overload to AvZString");

            string avRow = Read("src", "Core", "Ui", "Fui", "AvRow.cs");
            AssertContains(avRow, "public void Set(string n, string s, ref Utf16ValueStringBuilder valueSb", "AvRow exposes ZString value overload");
            AssertContains(avRow, "value.GetPreferredValues(", "AvRow measures char-array value via GetPreferredValues");

            string perfPanel = Read("src", "Core", "Ui", "SettingsMfdPanel.Client.cs");
            AssertContains(perfPanel, "ZString.CreateStringBuilder(notNested: true)", "SettingsMfdPanel telemetry uses notNested ZString leaf builder");
            AssertContains(perfPanel, "sb.Dispose();", "SettingsMfdPanel disposes ZString builder");
            AssertContains(perfPanel, "telemetryNote.Set(ref sb,", "SettingsMfdPanel passes ZString to AvNote");

            string pauseMenu = Read("src", "Core", "Ui", "PauseMenuSaves.cs");
            AssertNotContains(pauseMenu, "AvZString.Set(", "PauseMenuSaves avoids SetCharArray vs .text desync on Forget()");
            AssertContains(pauseMenu, "MfdStrings.Shell.LoseUnsavedMinutes(", "PauseMenuSaves formats one-shot quit prompt via .text");
        });

        TestRunner.EndSuite();
    }

    private static void FormatTelemetrySample(ref Utf16ValueStringBuilder sb, int tick)
    {
        sb.Append("CPU ");
        sb.Append(16.4 + (tick & 3) * 0.1, "F1");
        sb.Append(" ms · GPU ");
        sb.Append(11.2, "F1");
        sb.Append(" ms · VRAM ");
        sb.Append(6.3, "F1");
        sb.Append('/');
        sb.Append(8.0, "F1");
        sb.Append(" GB (");
        sb.Append((ulong)(78 + (tick & 1)));
        sb.Append("%) · 1% low ");
        sb.Append(55 + (tick & 7));
        sb.Append(" FPS");
    }

    private static string Read(params string[] parts) => File.ReadAllText(TestRepo.Path(parts));

    private static void AssertContains(string text, string expected, string label) =>
        TestRunner.Assert(text.Contains(expected, StringComparison.Ordinal), $"{label}: missing '{expected}'");

    private static void AssertNotContains(string text, string forbidden, string label) =>
        TestRunner.Assert(!text.Contains(forbidden, StringComparison.Ordinal), $"{label}: unexpected '{forbidden}'");
}
