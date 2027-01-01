#requires -Version 7.4
# Exercise the selector without invoking the unit tests again.
$ErrorActionPreference = 'Stop'
$selector = "$PSScriptRoot/Get-TestPlan.ps1"
& $selector -CheckInventory
function Assert-Plan([string[]] $Paths, [string] $Include, [string] $Exclude) {
    $plan = & $selector -Paths $Paths
    if (!$plan.Methods.Count -or !$plan.Filter -or !($plan.Methods -like $Include) -or ($plan.Methods -like $Exclude)) {
        throw "Unexpected selection for $Paths. Expected $Include and excluded $Exclude."
    }
    if (@($plan.Methods | Sort-Object -Unique).Count -ne $plan.Methods.Count) { throw "Duplicates for $Paths" }
}
Assert-Plan 'RadixForge/RadixKeyRange.cs' 'PostingAndRangeRegressionTests.RangeRanks_*' 'AdaptiveGramIndexTests.*'
Assert-Plan 'RadixForge\AdaptiveGramIndex.Background.cs' 'BackgroundCompactionTests.*' 'RadixIndex*'
Assert-Plan 'RadixForge/AdaptiveGramIndex.Background.cs' 'CompactionPolicyTests.SharedSuffix_*' 'CompactionPolicyTests.MemoryPressure_*'
Assert-Plan 'RadixForge/AdaptiveGramIndex.Planning.cs' 'IncrementalCompactionTests.*' 'RadixIndexTests.*'
Assert-Plan 'RadixForge/AdaptiveGramIndex.cs' 'QueryAndMutationRegressionTests.SampledQueries_*' '*.BufferedCapacity_*'
Assert-Plan 'RadixForge/OrdinalStringKeyNormalizer.cs' 'StringRadixIndexTests.*IgnoreCase*' '*.RangeRanks_*'
Assert-Plan 'RadixForge.Tests/PostingAndRangeRegressionTests.cs' '*.WideBranches_*' 'RadixIndexTests.*'
Assert-Plan 'RadixForge/IRadixKeyCodec.cs' '*.OrdinalEncoding_*' 'AdaptiveGramIndexTests.*'
Assert-Plan @('RadixForge/RadixIndex.cs','RadixForge/RadixKeyRange.cs') '*.BufferedCapacity_*' 'BackgroundCompactionTests.*'
Assert-Plan 'Directory.Build.props' 'BackgroundCompactionTests.InFlight_*' 'BackgroundCompactionTests.ObsoletePass_*'
$empty = & $selector -Paths @('docs/guide.md','README.md','RadixForge/obj/Generated.cs','RadixForge.Benchmarks/Program.cs')
if ($empty.Methods.Count -or $empty.CheckSelection) { throw 'Unrelated files selected unit tests.' }
$scripts = & $selector -Paths @('eng/Test-Changed.ps1','.github/workflows/ci.yml')
if ($scripts.Methods.Count -or !$scripts.CheckSelection) { throw 'Missing selector self-test.' }
# Verify the precise method-body rules without editing the checkout.
$root = Split-Path -Parent $PSScriptRoot
function Test-BodyEdit([string] $Path, [string] $Method, [string] $Area) {
    $content = [IO.File]::ReadAllText((Join-Path $root $Path))
    $syntax = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($content)
    $node = $syntax.GetRoot().DescendantNodes() | Where-Object {
        $_ -is [Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax] -and $_.Identifier.ValueText -eq $Method -and $_.Body
    } | Select-Object -First 1
    if (!$node.Body) { throw "No body for $Method in $Path." }
    $before = $content.Insert($node.Body.SpanStart + 1, ' /* test */ ')
    $plan = & $selector -Paths $Path -Before @{ $Path = $before }
    if ($plan.Areas.Count -ne 1 -or $plan.Areas[0] -ne $Area) { throw "Wrong area for $Method." }
    if ($Path -like 'RadixForge.Tests/*' -and $plan.Methods.Count -ne 1) { throw 'Expected one test method.' }
}
Test-BodyEdit 'RadixForge/RadixIndex.cs' CountInRange Range
Test-BodyEdit 'RadixForge/RadixIndex.cs' FindByPrefix Prefix
Test-BodyEdit 'RadixForge/RadixIndex.cs' AddRangeCore Batch
Test-BodyEdit 'RadixForge/AdaptiveGramIndex.cs' SearchLonger Search
Test-BodyEdit 'RadixForge.Tests/RadixIndexRangeTests.cs' IntegerRanges_RespectInclusiveExclusiveAndUnboundedBounds RadixIndexRangeTests
$helpers = "$PSScriptRoot/Get-MethodChanges.ps1"
$old = 'class A { void M(){ B(); } }'
if (@(& $helpers -Before $old -After 'class A { int x; void M(){ C(); } }').Count) {
    throw 'An edit to shared state must keep the owning area.'
}
if (@(& $helpers -Before $old -After 'class A { void M(){ } }') -join ',' -ne 'A.M') {
    throw 'A deleted statement was missed.'
}

$release = [IO.File]::ReadAllText((Join-Path $PSScriptRoot '../.github/workflows/publish-nuget.yml'))
$ci = [IO.File]::ReadAllText((Join-Path $PSScriptRoot '../.github/workflows/ci.yml'))
if ($release -notmatch 'solution-only: true' -or $release -notmatch 'needs: validate-solution' -or
    $ci -notmatch '(?m)^\s+run: dotnet test RadixForge\.sln --configuration Release --no-build -- RunConfiguration\.TreatNoTestsAsError=true\s*$' -or
    $ci -notmatch '--validate-substring-reference') {
    throw 'The NuGet workflow must validate the entire solution and the reference comparison before packing.'
}
Write-Host 'RadixForge test areas and local selections verified.'
