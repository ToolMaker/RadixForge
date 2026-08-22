using BenchmarkDotNet.Attributes;

namespace RadixForge.Benchmarks;

[MemoryDiagnoser]
[InvocationCount(1)]
public class RadixForgeChurnBenchmarks
{
    private RadixIndex<string, string> _index = null!;
    private KeyValuePair<string, string>[] _initial = null!;
    private KeyValuePair<string, string>[] _replacements = null!;

    [GlobalSetup]
    public void SetupData()
    {
        _initial = BenchmarkData.CreateUniqueEntries(25_000);
        _replacements = BenchmarkData.CreateReplacementEntries(_initial);
    }

    [IterationSetup]
    public void ResetIndex()
    {
        _index = RadixForgeBenchmarkFactory.Create();
        _index.AddRange(_initial);
        _index.Compact();
    }

    [IterationCleanup]
    public void CleanupIndex()
    {
        _index.Dispose();
    }

    [Benchmark]
    public int ReplaceAllAndCompact()
    {
        for (var id = 0; id < _initial.Length; id++)
        {
            _index.Remove(_initial[id].Key, _initial[id].Value);
            _index.Add(_replacements[id].Key, _replacements[id].Value);
        }

        _index.Compact();
        return _index.Count;
    }
}
