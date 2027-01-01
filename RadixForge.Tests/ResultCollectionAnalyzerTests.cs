// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using RadixForge.Analyzers;

namespace RadixForge.Tests;

[TestClass]
public sealed class ResultCollectionAnalyzerTests
{
    [TestMethod]
    public async Task ExplicitCollection_OldQueriesFailAndCopiesAreReported()
    {
        var source = """
            using RadixForge;
            using System.Linq;
            using System.Collections.Generic;
            class C {
                RadixIndex<string, string> tree = new(RadixKeyCodecs.Utf16Ordinal);
                AdaptiveGramIndex<string> text = new();
                void Old() {
                    tree.FindByPrefix("a");
                    tree.FindByPrefix("a", 1);
                    tree.FindExact("b");
                    tree.FindInRange(RadixKeyRange.All<string>());
                    text.FindContaining("b");
                }
                HashSet<string> Copy() => new(text.FindContaining<List<string>>("a"));
                HashSet<string> Linq() => tree.FindExact<List<string>>("a").ToHashSet();
                HashSet<string> Manual() {
                    var result = new HashSet<string>(10, System.StringComparer.Ordinal);
                    tree.VisitByPrefix("p", key => result.Add(key));
                    return result;
                }
                HashSet<string> Substring() {
                    var output = new HashSet<string>();
                    text.VisitContaining("x", x => output.Add(x));
                    return output;
                }
                IReadOnlySet<string> Direct() => tree.FindByPrefix<HashSet<string>>("x");
                HashSet<string> Projection() {
                    var output = new HashSet<string>();
                    tree.VisitInRange(RadixKeyRange.All<string>(), s => output.Add(s.Trim()));
                    return output;
                }
                HashSet<string> Existing(HashSet<string> items) {
                    tree.VisitByPrefix("x", s => items.Add(s));
                    return items;
                }
                List<string> Values() => tree.FindByPrefix<HashSet<string>>("p").ToList();
                HashSet<string> AddToSeed() {
                    var existing = new HashSet<string>(new[] { "seed" });
                    text.VisitContaining("p", s => existing.Add(s));
                    return existing;
                }
            }
            """;
        var paths = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var references = paths.Where(path => Path.GetFileName(path) is "System.Private.CoreLib.dll" or "System.Runtime.dll"
            or "System.Collections.dll" or "System.Linq.dll" or "System.Threading.dll" or "netstandard.dll" or "RadixForge.dll")
            .Append(typeof(RadixIndex<,>).Assembly.Location).Distinct().Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("Client", [CSharpSyntaxTree.ParseText(source)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.HasCount(5, errors, string.Join("\n", errors.AsEnumerable()));
        Assert.IsTrue(errors.All(d => d.Id == "CS0411"), string.Join("\n", errors.AsEnumerable()));
        var diagnostics = await compilation.WithAnalyzers([new ResultCollectionAnalyzer()]).GetAnalyzerDiagnosticsAsync();
        CollectionAssert.AreEquivalent(new[] { "RF0001", "RF0001", "RF0002", "RF0002" }, diagnostics.Select(d => d.Id).ToArray(),
            string.Join("\n", diagnostics));
        Assert.IsTrue(diagnostics.All(d => d.Severity == DiagnosticSeverity.Error && d.GetMessage().Contains("HashSet<string>")));
    }
}
