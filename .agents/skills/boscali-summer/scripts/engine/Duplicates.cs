using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Boscali.Engine;

/// <summary><c>dupes</c>: methods whose bodies are the same token for token, as <c>group tokens path line name</c> rows.</summary>
internal static class Duplicates
{
    public static int Run(Args args)
    {
        int minimum = int.Parse(args.Get("min-tokens", "45"));
        Workspace workspace = Workspace.Load(args);
        var found = new List<(string Key, int Tokens, string Path, int Line, string Name)>[workspace.Trees.Count];
        Parallel.For(0, found.Length, i =>
        {
            var list = found[i] = new();
            foreach (BaseMethodDeclarationSyntax method in workspace.Trees[i].GetRoot().DescendantNodes().OfType<BaseMethodDeclarationSyntax>())
            {
                SyntaxNode body = (SyntaxNode)method.Body ?? method.ExpressionBody;
                if (body == null) continue;
                string[] tokens = body.DescendantTokens().Select(t => t.Text).ToArray();
                if (tokens.Length < minimum) continue;
                SyntaxToken name = SyntaxHelp.NameToken(method);
                list.Add((string.Join(' ', tokens), tokens.Length, workspace.Trees[i].FilePath, SyntaxHelp.Line(name), name.Text));
            }
        });

        using TextWriter output = args.OpenOutput();
        int group = 0;
        foreach (var copies in found.SelectMany(l => l).GroupBy(m => m.Key, StringComparer.Ordinal).Where(g => g.Count() > 1)
                     .OrderByDescending(g => g.First().Tokens * (g.Count() - 1)))
        {
            group++;
            foreach (var copy in copies) output.WriteLine($"{group}\t{copy.Tokens}\t{copy.Path}\t{copy.Line}\t{copy.Name}");
        }
        return 0;
    }
}
