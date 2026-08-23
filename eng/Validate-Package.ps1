param(
    [string] $PackageDirectory = (Join-Path $PSScriptRoot '..\artifacts\packages'),
    [string] $PackageVersion
)

$ErrorActionPreference = 'Stop'
$packageDirectoryPath = [System.IO.Path]::GetFullPath($PackageDirectory)

if ([string]::IsNullOrWhiteSpace($PackageVersion)) {
    $projectPath = Join-Path $PSScriptRoot '..\RadixForge\RadixForge.csproj'
    $versionOutput = @(dotnet msbuild $projectPath -getProperty:PackageVersion -nologo)
    if ($LASTEXITCODE -ne 0 -or $versionOutput.Count -eq 0) {
        throw 'Unable to determine the RadixForge package version.'
    }

    $PackageVersion = $versionOutput[-1].Trim()
}

$packagePath = Join-Path $packageDirectoryPath "RadixForge.$PackageVersion.nupkg"

if (-not (Test-Path -LiteralPath $packagePath -PathType Leaf)) {
    throw "Package not found: $packagePath"
}

$smokeRoot = Join-Path ([System.IO.Path]::GetTempPath()) "RadixForge.PackageSmoke.$([Guid]::NewGuid().ToString('N'))"
$originalNuGetPackages = $env:NUGET_PACKAGES

try {
    $env:NUGET_PACKAGES = Join-Path $smokeRoot '.nuget\packages'

    dotnet new console --name RadixForge.PackageSmoke --framework net10.0 --no-restore --output $smokeRoot
    if ($LASTEXITCODE -ne 0) { throw 'Failed to create the smoke-test project.' }

    $projectPath = Join-Path $smokeRoot 'RadixForge.PackageSmoke.csproj'
    dotnet add $projectPath package RadixForge --version $PackageVersion --source $packageDirectoryPath
    if ($LASTEXITCODE -ne 0) { throw 'Failed to install the packed RadixForge package.' }

    $programPath = Join-Path $smokeRoot 'Program.cs'
    $program = @'
using RadixForge;

using var index = new RadixIndex<string, int>(RadixKeyCodecs.Utf16Ordinal);
index.Add("alpha", 1);
index.Add("alpine", 2);
index.Add("beta", 3);

if (!index.FindExact("alpha").SequenceEqual([1]))
{
    throw new InvalidOperationException("Exact lookup failed.");
}

if (!index.FindByPrefix("al").Order().SequenceEqual([1, 2]))
{
    throw new InvalidOperationException("Prefix lookup failed.");
}

using var numbers = new RadixIndex<int, string>(RadixKeyCodecs.Int32);
numbers.Add(-10, "negative");
numbers.Add(10, "lower");
numbers.Add(20, "upper");
numbers.Add(30, "outside");

var range = RadixKeyRange.Between(10, 30, includeUpperBound: false);
if (numbers.CountInRange(range) != 2
    || !numbers.FindInRange(range).Order().SequenceEqual(["lower", "upper"]))
{
    throw new InvalidOperationException("Ordered range lookup failed.");
}

using var contains = new AdaptiveGramIndex<int>();
contains.Upsert(1, "literal substring search");
contains.Upsert(2, "adaptive radix prefix search");
contains.Compact();

if (!contains.FindContaining("substring").SequenceEqual([1])
    || contains.CountContaining("search") != 2
    || contains.AnyContaining("missing"))
{
    throw new InvalidOperationException("Adaptive substring lookup failed.");
}

Console.WriteLine("RadixForge package smoke test passed.");
'@
    [System.IO.File]::WriteAllText($programPath, $program)

    dotnet run --project $projectPath --configuration Release
    if ($LASTEXITCODE -ne 0) { throw 'The package smoke test failed.' }
}
finally {
    $env:NUGET_PACKAGES = $originalNuGetPackages

    if (Test-Path -LiteralPath $smokeRoot -PathType Container) {
        Remove-Item -LiteralPath $smokeRoot -Recurse -Force
    }
}
