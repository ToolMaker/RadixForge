param(
    [string] $PackageDirectory = (Join-Path $PSScriptRoot '..\artifacts\packages'),
    [string] $PackageVersion = '0.1.0-preview.1'
)

$ErrorActionPreference = 'Stop'
$packageDirectoryPath = [System.IO.Path]::GetFullPath($PackageDirectory)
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
