#requires -Version 7.4
[CmdletBinding()]
param(
    [AllowEmptyCollection()][string[]] $Paths = @(),
    [hashtable] $Before = @{},
    [switch] $CheckInventory
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$areas = Import-PowerShellDataFile "$PSScriptRoot/TestAreas.psd1"
$owners = @{}
foreach ($area in $areas.Keys) {
    foreach ($file in $areas[$area].Files) {
        $path = "RadixForge/$file"
        if ($owners.ContainsKey($path)) { throw "Multiple owners for $path." }
        $owners[$path] = $area
    }
}

# PowerShell ships Roslyn. Inspect syntax instead of building the project just
# to preview a selection. MSTest expands all data rows for each selected method.
$methods = @{}
$fixtures = @{}
foreach ($source in Get-ChildItem -LiteralPath "$root/RadixForge.Tests" -Recurse -Filter '*.cs' -File) {
    $relative = [IO.Path]::GetRelativePath($root, $source.FullName).Replace('\', '/')
    if ($relative -match '/(obj|bin|TestResults)/') { continue }
    $tree = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText($source.FullName))
    foreach ($node in $tree.GetRoot().DescendantNodes()) {
        if ($node -isnot [Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax]) { continue }
        if (!($node.AttributeLists.Attributes.Name -match '(^|\.)(DataTestMethod|TestMethod)(Attribute)?$')) { continue }
        $name = $node.Parent.Identifier.ValueText + '.' + $node.Identifier.ValueText
        if ($methods.ContainsKey($name)) { throw "Ambiguous method $name. Use distinct test names." }
        $methods[$name] = $relative
        $fixtures[$relative] += @($name)
    }
}

$selected = [Collections.Generic.HashSet[string]]::new()
$modules = [Collections.Generic.HashSet[string]]::new()
function Add-TestArea([string] $Name) {
    if (!$areas.ContainsKey($Name)) { throw "Unregistered test area '$Name'." }
    if (!$modules.Add($Name)) { return }
    foreach ($dependency in $areas[$Name].Includes) { Add-TestArea $dependency }
    foreach ($pattern in $areas[$Name].Tests) {
        $matchesInArea = @($methods.Keys -like $pattern)
        if (!$matchesInArea.Count) { throw "Stale test pattern '$pattern' in $Name." }
        $selected.UnionWith([string[]] $matchesInArea)
    }
}

if ($CheckInventory) {
    # All tests must also be reachable via their owning source files, even
    # if optional method-specific rules also select them.
    foreach ($name in $owners.Values) { Add-TestArea $name }
    $files = @(Get-ChildItem "$root/RadixForge" -Recurse -File -Filter '*.cs' | ForEach-Object {
        $relative = [IO.Path]::GetRelativePath($root, $_.FullName).Replace('\', '/')
        if ($relative -notmatch '/(obj|bin)/') { $relative }
    })
    $delta = Compare-Object ($owners.Keys | Sort-Object) ($files | Sort-Object) -CaseSensitive
    $unassigned = @($methods.Keys | Where-Object { !$selected.Contains($_) })
    if ($delta -or $unassigned.Count) {
        throw "Update eng/TestAreas.psd1 for $($delta.InputObject -join ', ') $($unassigned -join ', ')"
    }
    foreach ($name in $areas.Keys) { Add-TestArea $name }
    return
}

$checkSelection = $false
foreach ($inputPath in $Paths) {
    $path = [IO.Path]::GetRelativePath($root, [IO.Path]::GetFullPath($inputPath.Replace('\', '/'), $root)).Replace('\', '/')
    if ($path -match '^\.\./' -or [IO.Path]::IsPathRooted($path)) { throw "Path outside the repository: $inputPath" }
    if ($path -match '(^|/)(\.git|\.vs|bin|obj|TestResults|artifacts|BenchmarkDotNet\.Artifacts)(/|$)') { continue }
    if ($Before.ContainsKey($path) -and ($owners.ContainsKey($path) -or $fixtures.ContainsKey($path))) {
        $after = [IO.File]::ReadAllText((Join-Path $root $path))
        $edits = @(& "$PSScriptRoot/Get-MethodChanges.ps1" -Before $Before[$path] -After $after)
        if ($edits.Count -and $fixtures.ContainsKey($path) -and !($edits | Where-Object { $_ -cnotin $fixtures[$path] })) {
            $selected.UnionWith([string[]] $edits)
            $null = $modules.Add([IO.Path]::GetFileNameWithoutExtension($path))
            continue
        }
        if ($edits.Count -and $owners.ContainsKey($path)) {
            foreach ($method in $edits) {
                $match = @($areas.Keys | Where-Object {
                    $areas[$_].Members | Where-Object { $method -clike $_ }
                })
                if ($match.Count -ne 1) { Add-TestArea $owners[$path]; break }
                Add-TestArea $match[0]
            }
            continue
        }
    }
    if ($owners.ContainsKey($path)) { Add-TestArea $owners[$path]; continue }
    if ($fixtures.ContainsKey($path)) {
        $selected.UnionWith([string[]] $fixtures[$path])
        $null = $modules.Add([IO.Path]::GetFileNameWithoutExtension($path))
        continue
    }
    if ($path -match '^(eng/(TestAreas\.psd1|(Get-MethodChanges|Get-TestPlan|Test-Selection|Test-Changed)\.ps1)|\.github/workflows/(ci|publish-nuget)\.yml)$') {
        $checkSelection = $true
        continue
    }
    # Benchmarks and their packages are independent consumers of the library.
    if ($path -like 'RadixForge.Analyzers/*') { Add-TestArea Results; continue }
    if ($path -like 'RadixForge.Benchmarks/*') { continue }
    if ($path -like 'RadixForge/*.cs') {
        if (Test-Path -LiteralPath (Join-Path $root $path)) { throw "Register '$path' in eng/TestAreas.psd1." }
        $checkSelection = $true
    }
    if ($path -match '\.(cs|csproj|slnx?|props|targets|runsettings|editorconfig)$|(^|/)(packages\.lock\.json|global\.json|nuget\.config|PublicAPI\.\w+\.txt)$') {
        Add-TestArea Shared
    }
}

# Collapse complete fixtures to keep the command line short. A final dot
# prevents one class name from matching a longer class name.
$filters = foreach ($file in ($fixtures.Keys | Sort-Object)) {
    $chosen = @($fixtures[$file] | Where-Object { $selected.Contains($_) })
    if (!$chosen.Count) { continue }
    foreach ($group in $chosen | Group-Object { $_.Split('.')[0] }) {
        $prefix = $group.Name + '.'
        if ($group.Count -eq @($methods.Keys -like "$prefix*").Count) {
            "FullyQualifiedName~RadixForge.Tests.$prefix"
        } else {
            foreach ($method in $group.Group) { "FullyQualifiedName=RadixForge.Tests.$method" }
        }
    }
}
[pscustomobject]@{
    Areas = @($modules | Sort-Object)
    Methods = @($selected | Sort-Object)
    Filter = $filters -join '|'
    CheckSelection = $checkSelection
}
