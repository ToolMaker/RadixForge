#requires -Version 7.4
# Copyright (c) 2026 Ernie Gunning. All rights reserved.
# Licensed under the RadixForge Source-Available License. See LICENSE.txt.

[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $OutputDirectory,
    [string] $SourceRoot = (Split-Path -Parent $PSScriptRoot),
    [ValidateRange(1, 20)][int] $Runs = 3,
    [switch] $ChangesOnly,
    [switch] $ValidateOnly
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = (Resolve-Path -LiteralPath $SourceRoot).Path
$output = [IO.Path]::GetFullPath($OutputDirectory, $PWD.Path)
if (Test-Path -LiteralPath $output) {
    throw "Choose a new directory to avoid mixing measurements: $output"
}

$null = New-Item -ItemType Directory -Path $output
$previousArtifacts = $env:RADIX_FORGE_BENCHMARK_ARTIFACTS
Push-Location -LiteralPath $root
try {
    $binary = 'RadixForge.Benchmarks/bin/Release/net10.0/RadixForge.Benchmarks.dll'
    dotnet restore RadixForge.sln --locked-mode
    dotnet build RadixForge.sln -c Release --no-restore
    dotnet test RadixForge.sln -c Release --no-build -- RunConfiguration.TreatNoTestsAsError=true
    $env:RADIX_FORGE_BENCHMARK_ARTIFACTS = $output
    $filters = @(
        '*SharedKeyRemovalBenchmarks.*'
        '*SharedKeyReplacementBenchmarks.*'
        '*SubstringLookupBenchmarks.*'
        '*OrdinalIgnoreCaseLookupBenchmarks.*'
    )
    $expected = 13
    if (!$ChangesOnly) {
        # Fail before timing if the actual results differ from the common fixture.
        dotnet $binary --validate-competitors
        dotnet $binary --validate-grams
        $filters += @(
            '*CompetitiveReadBenchmarks.Exact_RadixForge(Comparison: Ordinal)'
            '*CompetitiveReadBenchmarks.Exact_KTrie(Comparison: Ordinal)'
            '*CompetitiveReadBenchmarks.Exact_PrefixLookup(Comparison: Ordinal)'
            '*CompetitiveReadBenchmarks.Exact_Dictionary(Comparison: Ordinal)'
            '*CompetitiveReadBenchmarks.Prefix50_RadixForge(Comparison: Ordinal)'
            '*CompetitiveReadBenchmarks.Prefix50_KTrie(Comparison: Ordinal)'
            '*CompetitiveReadBenchmarks.Prefix50_PrefixLookup(Comparison: Ordinal)'
            '*CompetitiveReadBenchmarks.Prefix5000_RadixForge(Comparison: Ordinal)'
            '*CompetitiveReadBenchmarks.Prefix5000_KTrie(Comparison: Ordinal)'
            '*CompetitiveReadBenchmarks.Prefix5000_PrefixLookup(Comparison: Ordinal)'
            '*CompetitiveBuildBenchmarks.Build_RadixForgeDirect(Comparison: Ordinal)'
            '*CompetitiveBuildBenchmarks.Build_KTrie(Comparison: Ordinal)'
            '*CompetitiveBuildBenchmarks.Build_PrefixLookup(Comparison: Ordinal)'
            '*CompetitiveBuildBenchmarks.Build_Dictionary(Comparison: Ordinal)'
            '*CompetitiveMutationBenchmarks.Replace5000_RadixForgeDirect'
            '*CompetitiveMutationBenchmarks.Replace5000_KTrie'
            '*CompetitiveMutationBenchmarks.Replace5000_Dictionary'
            '*AdaptiveGramIndexBenchmarks.*'
        )
        $expected = 40
    }

    # --list flat lists each method once, even when it has several parameters.
    $methods = @(dotnet $binary --list flat --filter @filters)
    if ($methods.Count -ne ($expected - 6)) {
        throw "Unexpected benchmark selection. Check method names and parameters."
    }
    $methods | Set-Content -LiteralPath (Join-Path $output 'methods.txt') -Encoding utf8
    if ($ValidateOnly) {
        return
    }

    foreach ($pass in 1..$Runs) {
        $dest = Join-Path $output "pass-$pass"
        $null = New-Item -ItemType Directory -Path $dest
        $env:RADIX_FORGE_BENCHMARK_ARTIFACTS = $dest
        if (!$ChangesOnly) {
            foreach ($sample in 1..3) {
                foreach ($impl in 'radix-forge-direct', 'prefix-lookup', 'ktrie', 'dictionary') {
                    $file = Join-Path $dest "mem-$impl-$sample.txt"
                    dotnet $binary --competitive-memory $impl | Set-Content -LiteralPath $file -Encoding utf8
                }
            }
        }

        dotnet $binary --filter @filters
        $cases = @(Get-ChildItem -LiteralPath (Join-Path $dest 'results') -Filter '*-full.json' -File |
            ForEach-Object { (Get-Content -LiteralPath $_.FullName -Raw | ConvertFrom-Json).Benchmarks })
        if ($cases.Count -ne $expected -or ($cases.FullName | Sort-Object -Unique).Count -ne $expected) {
            throw "Pass $pass did not complete all $expected workloads."
        }
        foreach ($case in $cases) {
            if (!$case.Statistics -or $case.Statistics.N -lt 1 -or
                ($case.Parameters -like 'Comparison=*' -and $case.Parameters -cne 'Comparison=Ordinal')) {
                throw "Missing or invalid measurement for $($case.FullName)."
            }
        }
    }
}
finally {
    $env:RADIX_FORGE_BENCHMARK_ARTIFACTS = $previousArtifacts
    Pop-Location
}
