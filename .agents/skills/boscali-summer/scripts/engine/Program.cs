using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Boscali.Engine;

/// <summary>Command line of the Roslyn helper. bs.py is its only caller; see <c>bslib/engine.py</c> for the contract.</summary>
internal static class Program
{
    private static readonly Dictionary<string, Func<Args, int>> Commands = new(StringComparer.Ordinal)
    {
        ["refs"] = ReferenceIndex.Run,
        ["check"] = Checker.Run,
        ["shape"] = Shape.Run,
        ["split"] = Splitter.Run,
        ["rename"] = Renamer.Run,
        ["dupes"] = Duplicates.Run,
    };

    private static int Main(string[] argv)
    {
        if (argv.Length == 0 || !Commands.TryGetValue(argv[0], out Func<Args, int> run))
        {
            Console.Error.WriteLine("usage: BoscaliEngine <" + string.Join('|', Commands.Keys) + "> --root DIR --files-from LIST [options]");
            return 2;
        }
        try
        {
            return run(new Args(argv.Skip(1)));
        }
        catch (EngineException ex)
        {
            Console.Error.WriteLine("error: " + ex.Message);
            return 2;
        }
    }
}

/// <summary>A problem to report to the caller as one line, not as a stack trace.</summary>
internal sealed class EngineException(string message) : Exception(message);

/// <summary><c>--name value</c> options; an option given several times keeps every value.</summary>
internal sealed class Args
{
    private readonly Dictionary<string, List<string>> values = new(StringComparer.Ordinal);

    public Args(IEnumerable<string> argv)
    {
        string name = null;
        foreach (string arg in argv)
        {
            if (arg.StartsWith("--", StringComparison.Ordinal))
            {
                name = arg[2..];
                if (!values.ContainsKey(name)) values[name] = new List<string>();
            }
            else if (name == null) throw new EngineException($"unexpected argument '{arg}'");
            else values[name].Add(arg);
        }
    }

    public bool Has(string name) => values.ContainsKey(name);
    public IReadOnlyList<string> All(string name) => values.TryGetValue(name, out List<string> list) ? list : Array.Empty<string>();
    public string Get(string name, string fallback = null) => All(name).Count > 0 ? All(name)[^1] : fallback;
    public string Require(string name) => Get(name) ?? throw new EngineException($"--{name} is required");

    /// <summary>Repo-relative paths, one per line, from the file an option names.</summary>
    public string[] Lines(string name) => File.ReadAllLines(Require(name)).Where(l => l.Length > 0).ToArray();

    /// <summary>Opens <c>--out</c>, or standard output when it is absent.</summary>
    public TextWriter OpenOutput() => Get("out") is { } path
        ? new StreamWriter(path, append: false) { NewLine = "\n" }
        : new StreamWriter(Console.OpenStandardOutput()) { NewLine = "\n" };
}
