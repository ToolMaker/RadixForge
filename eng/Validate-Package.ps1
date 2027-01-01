param(
    [string] $PackageDirectory = (Join-Path $PSScriptRoot '..\artifacts\packages'),
    [string] $PackageVersion,
    [string] $ExpectedCommit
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

$symbolPath = Join-Path $packageDirectoryPath "RadixForge.$PackageVersion.snupkg"
if (-not (Test-Path -LiteralPath $symbolPath -PathType Leaf)) {
    throw "Symbol package not found: $symbolPath"
}

# Check both archives before executing anything from the consumer package.
# Open the expected entries directly without expanding the archives on disk.
function Read-RadixPackageEntry {
    param([System.IO.Compression.ZipArchive] $Archive, [string] $Name)
    $entries = @($Archive.Entries | Where-Object { $_.FullName -ieq $Name })
    if ($entries.Count -ne 1 -or ![StringComparer]::Ordinal.Equals($entries[0].FullName, $Name)) {
        throw "Expected one package entry named $Name."
    }

    $inputStream = $entries[0].Open()
    $buffer = [System.IO.MemoryStream]::new()
    try {
        $inputStream.CopyTo($buffer)
        return ,$buffer.ToArray()
    }
    finally {
        $inputStream.Dispose()
        $buffer.Dispose()
    }
}

function Test-RadixReleasePair {
    $package = [System.IO.Compression.ZipFile]::OpenRead($packagePath)
    try {
        $symbols = [System.IO.Compression.ZipFile]::OpenRead($symbolPath)
        try {
            foreach ($archive in @($package, $symbols)) {
                $manifest = Read-RadixPackageEntry $archive 'RadixForge.nuspec'
                $reader = [System.IO.MemoryStream]::new($manifest)
                try {
                    $spec = [System.Xml.XmlDocument]::new()
                    $spec.XmlResolver = $null
                    $spec.Load($reader)
                }
                finally {
                    $reader.Dispose()
                }
                $metadata = $spec.package.metadata
                $ordinal = [StringComparer]::Ordinal
                if (!$ordinal.Equals($metadata.id, 'RadixForge') -or !$ordinal.Equals($metadata.version, $PackageVersion) -or
                    ($ExpectedCommit -and !$ordinal.Equals($metadata.repository.commit, $ExpectedCommit))) {
                    throw 'Package identity or repository commit mismatch.'
                }

                if (($archive -eq $package -and !$ordinal.Equals($metadata.authors, 'Ernie Gunning')) -or
                    !$ordinal.Equals($metadata.copyright, 'Copyright © 2026 Ernie Gunning')) {
                    throw 'Unexpected RadixForge author or copyright notice.'
                }

                # Symbol packages omit author, license and README entries.
                if ($archive -eq $package) {
                    if (!$ordinal.Equals($metadata.license.type, 'file') -or
                        !$ordinal.Equals($metadata.license.InnerText, 'LICENSE.txt') -or
                        !$ordinal.Equals($metadata.requireLicenseAcceptance, 'true') -or
                        !$ordinal.Equals($metadata.readme, 'README.md')) {
                        throw 'Expected the package license file, license acceptance and README metadata.'
                    }

                    $sourceRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
                    $guides = @(Get-ChildItem -LiteralPath (Join-Path $sourceRoot 'docs') -Filter '*.md' -File -Recurse |
                        ForEach-Object { [IO.Path]::GetRelativePath($sourceRoot, $_.FullName).Replace('\', '/') })
                    if ($guides -cnotcontains 'docs/performance-and-selection.md') {
                        throw 'The release source has no performance guide.'
                    }
                    foreach ($name in @('LICENSE.txt', 'README.md') + $guides) {
                        $packed = Read-RadixPackageEntry $package $name
                        $source = [IO.File]::ReadAllBytes((Join-Path $PSScriptRoot "..\$name"))
                        if (![Linq.Enumerable]::SequenceEqual($packed, $source)) {
                            throw "The packaged $name differs from the release source."
                        }
                    }
                }
            }

            $null = Read-RadixPackageEntry $package 'analyzers/dotnet/cs/RadixForge.Analyzers.dll'
            $runtime = @($package.Entries | Where-Object { $_.FullName -like 'lib/*/*.dll' })
            if ($runtime.Count -ne 1 -or $runtime[0].FullName -cne 'lib/net10.0/RadixForge.dll') {
                throw 'Unexpected runtime assembly in the RadixForge package.'
            }
            $dll = Read-RadixPackageEntry $package 'lib/net10.0/RadixForge.dll'
            $pdb = Read-RadixPackageEntry $symbols 'lib/net10.0/RadixForge.pdb'
        }
        finally {
            $symbols.Dispose()
        }
    }
    finally {
        $package.Dispose()
    }

    $image = [System.Reflection.PortableExecutable.PEReader]::new([System.IO.MemoryStream]::new($dll))
    try {
        $entry = @($image.ReadDebugDirectory() | Where-Object { $_.Type -eq 'CodeView' })
        if ($entry.Count -ne 1) { throw 'Expected a single CodeView identifier.' }
        $codeView = $image.ReadCodeViewDebugDirectoryData($entry[0])
        $provider = [System.Reflection.Metadata.MetadataReaderProvider]::FromPortablePdbStream(
            [System.IO.MemoryStream]::new($pdb))
        try {
            $id = [System.Reflection.Metadata.BlobContentId]::new($provider.GetMetadataReader().DebugMetadataHeader.Id)
            if ($codeView.Guid -ne $id.Guid -or $entry[0].Stamp -ne $id.Stamp) {
                throw 'Portable symbols do not match the packaged assembly.'
            }
        }
        finally {
            $provider.Dispose()
        }
    }
    finally {
        $image.Dispose()
    }
}

Test-RadixReleasePair

$tempParent = Get-Item -LiteralPath ([System.IO.Path]::TrimEndingDirectorySeparator([System.IO.Path]::GetTempPath()))
if ($tempParent.Attributes -band [System.IO.FileAttributes]::ReparsePoint) {
    throw "The smoke test requires a temporary directory without redirection."
}
$smokeRoot = Join-Path $tempParent.FullName "RadixForge.PackageSmoke.$([Guid]::NewGuid().ToString('N'))"
$ownedRoot = New-Item -ItemType Directory -Path $smokeRoot -ErrorAction Stop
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

if (!index.FindExact<List<int>>("alpha").SequenceEqual([1]))
{
    throw new InvalidOperationException("Exact lookup failed.");
}

if (!index.FindByPrefix<HashSet<int>>("al").SetEquals([1, 2]))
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
    || !numbers.FindInRange<List<string>>(range).Order().SequenceEqual(["lower", "upper"]))
{
    throw new InvalidOperationException("Ordered range lookup failed.");
}

using var contains = new AdaptiveGramIndex<int>();
contains.Upsert(1, "literal substring search");
contains.Upsert(2, "adaptive radix prefix search");
contains.Compact();

if (!contains.FindContaining<HashSet<int>>("substring").SequenceEqual([1])
    || contains.CountContaining("search") != 2
    || contains.AnyContaining("missing"))
{
    throw new InvalidOperationException("Adaptive substring lookup failed.");
}

using var background = new AdaptiveGramIndex<int>(new AdaptiveGramIndexOptions
{
    CompactInBackground = true,
    AutomaticCompactionThreshold = 2,
    BackgroundMutationLimit = 8
});
background.Upsert(1, "old value");
background.Upsert(2, "second value");
background.Upsert(1, "new value");
background.Remove(2);
if (!background.FindContaining<List<int>>("new").SequenceEqual([1]) || background.AnyContaining("old"))
{
    throw new InvalidOperationException("Pending edits were not visible.");
}

await background.CompactAsync().WaitAsync(TimeSpan.FromSeconds(30));
if (background.LastBackgroundCompactionError is not null || background.PendingMutationCount != 0
    || !background.FindContaining<List<int>>("value").SequenceEqual([1]) || background.AnyContaining("second"))
{
    throw new InvalidOperationException("Background compaction failed.");
}

foreach (var mode in new[] { RadixIndexMutationMode.Direct, RadixIndexMutationMode.Buffered })
{
    using var shared = new RadixIndex<string, int>(RadixKeyCodecs.Utf16OrdinalIgnoreCase,
        new RadixIndexOptions { MutationMode = mode, AutomaticCompactionThreshold = 128 });
    foreach (var id in Enumerable.Range(0, 256))
    {
        shared.Add("München", id);
    }

    foreach (var id in Enumerable.Range(0, 128).Reverse())
    {
        if (!shared.Remove("MÜNCHEN", id * 2))
        {
            throw new InvalidOperationException("Shared-key removal failed.");
        }
    }

    if (shared.PendingRemovalCount != 0 ||
        !shared.FindExact<List<int>>("münchen").Order().SequenceEqual(Enumerable.Range(0, 128).Select(i => i * 2 + 1)))
    {
        throw new InvalidOperationException("Unexpected shared-key survivors.");
    }
}

using var dense = new AdaptiveGramIndex<int>();
dense.UpsertRange(Enumerable.Range(0, 512).Select(i => (i, i == 0 ? "abcd" : "abc-bcd")));
dense.Compact();
if (!dense.AnyContaining("abcd") || !dense.Remove(0) || dense.AnyContaining("abcd"))
{
    throw new InvalidOperationException("Dense substring verification failed.");
}

Console.WriteLine("RadixForge package smoke test passed.");
'@
    [System.IO.File]::WriteAllText($programPath, $program)

    dotnet run --project $projectPath --configuration Release --no-restore
    if ($LASTEXITCODE -ne 0) { throw 'The package smoke test failed.' }
}
finally {
    $env:NUGET_PACKAGES = $originalNuGetPackages

    if (Test-Path -LiteralPath $smokeRoot -PathType Container) {
        $root = Get-Item -LiteralPath $smokeRoot -Force
        if ($root.FullName -cne $ownedRoot.FullName -or $root.Parent.FullName -cne $tempParent.FullName -or
            ($root.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -or
            (Get-ChildItem -LiteralPath $root.FullName -Force -Recurse -Attributes ReparsePoint)) {
            throw "Unexpected path or link in the package smoke directory."
        }
        Remove-Item -LiteralPath $root.FullName -Recurse -Force
    }
}
