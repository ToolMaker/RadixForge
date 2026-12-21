#requires -Version 7.4
<#
.SYNOPSIS
Run only the RadixForge tests affected by your edits. Use -List to preview the
selection, -Watch for new saves, -Base to include commits or -Paths to focus it.
#>
[CmdletBinding(DefaultParameterSetName = 'Git')]
param(
    [Parameter(ParameterSetName = 'Git')][string] $Base = 'HEAD',
    [Parameter(ParameterSetName = 'Files', Mandatory)][string[]] $Paths,
    [Parameter(ParameterSetName = 'Git')][switch] $Watch,
    [switch] $List,
    [switch] $NoBuild
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if ($Watch -and $NoBuild) { throw 'Watch mode must rebuild the code after edits.' }

function Get-GitPaths([string[]] $Arguments) {
    $result = & git -C $root -c core.quotepath=false @Arguments
    if ($LASTEXITCODE) { throw "Could not determine changes with git $($Arguments[0])." }
    ($result -join [Environment]::NewLine).Split([char]0, [StringSplitOptions]::RemoveEmptyEntries)
}

$revision = $null
$tracked = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
if ($PSCmdlet.ParameterSetName -eq 'Git') {
    $revision = & git -C $root rev-parse --verify --end-of-options "$Base^{commit}"
    if ($LASTEXITCODE) { throw "Invalid base revision '$Base'." }
    # New files have no older blob. Avoid a failing git show under strict
    # native error handling and always select their complete owning area.
    foreach ($file in Get-GitPaths @('ls-tree', '--name-only', '-r', '-z', $revision, '--', 'RadixForge', 'RadixForge.Tests')) {
        $null = $tracked.Add($file)
    }
}

function Get-Changes {
    Get-GitPaths @('diff', '--no-renames', '--name-only', '-z', $revision, '--')
    Get-GitPaths @('ls-files', '--others', '--exclude-standard', '-z')
}

function Invoke-LocalTests([string[]] $Changes) {
    $originals = @{}
    if ($revision) {
        foreach ($path in $Changes) {
            $name = $path.Replace('\', '/')
            if (!$tracked.Contains($name) -or $name -notmatch '^RadixForge(\.Tests)?/[\w.]+\.cs$' -or
                !(Test-Path -LiteralPath (Join-Path $root $name) -PathType Leaf)) { continue }
            $old = & git -C $root show "$($revision):$name"
            if ($LASTEXITCODE) { throw "Could not read $name at $revision." }
            $originals[$name] = $old -join [char]10
        }
    }
    $plan = & "$PSScriptRoot/Get-TestPlan.ps1" -Paths $Changes -Before $originals
    if ($plan.CheckSelection) {
        if ($List) { Write-Host 'Test selector checks' } else { & "$PSScriptRoot/Test-Selection.ps1" }
    }
    if (!$plan.Methods.Count) {
        if (!$Watch -and !$plan.CheckSelection) { Write-Host 'No affected unit tests.' }
        return
    }
    $unit = if ($plan.Methods.Count -eq 1) { 'method' } else { 'methods' }
    Write-Host "$($plan.Areas -join ', ') | $($plan.Methods.Count) test $unit"
    if ($List) { $plan.Methods; return }
    if (!$plan.Filter) { throw 'A local test selection must have a filter.' }
    $previous = $env:TEMP, $env:TMP, $env:TMPDIR, $env:UseSharedCompilation
    $parent = if ($IsWindows -and $env:GITHUB_ACTIONS -ne 'true') { 'C:\Temp' } else { [IO.Path]::GetTempPath() }
    $scratch = [IO.Path]::GetFullPath((Join-Path $parent "RadixForge-Tests-$([guid]::NewGuid().ToString('N'))"))
    $null = [IO.Directory]::CreateDirectory($scratch)
    try {
        $env:TEMP = $env:TMP = $env:TMPDIR = $scratch
        $env:UseSharedCompilation = 'false'
        $log = Join-Path $scratch 'test.log'
        $argsList = @('test', "$root/RadixForge.Tests/RadixForge.Tests.csproj", '-c', 'Release', '--nologo', '-v:q')
        if ($NoBuild) { $argsList += '--no-build' }
        $argsList += '--filter', $plan.Filter, '--results-directory', $scratch, '--logger', 'trx;LogFileName=tests.trx'
        & dotnet @argsList -- RunConfiguration.TreatNoTestsAsError=true *> $log
        if ($LASTEXITCODE) {
            Get-Content -LiteralPath $log -Tail 40 | Out-Host
            throw 'RadixForge tests failed. Use -List for the selection.'
        }
        $trx = [xml](Get-Content -LiteralPath "$scratch/tests.trx" -Raw)
        $counts = $trx.TestRun.ResultSummary.Counters
        if (!$counts -or [int]$counts.total -eq 0 -or [int]$counts.failed -gt 0) {
            throw 'Test run did not produce a passing result.'
        }
        $ran = @($trx.TestRun.TestDefinitions.UnitTest | ForEach-Object {
            "$($_.TestMethod.className).$($_.TestMethod.name)".Replace('RadixForge.Tests.', '')
        } | Sort-Object -Unique)
        $difference = Compare-Object $plan.Methods $ran -CaseSensitive
        if ($difference) { throw "Test discovery did not match selection: $($difference.InputObject -join ', ')" }
        Write-Host "$($counts.passed) passed, $($counts.notExecuted) skipped"
    } finally {
        $env:TEMP, $env:TMP, $env:TMPDIR, $env:UseSharedCompilation = $previous
        $dir = Get-Item -LiteralPath $scratch -Force -ErrorAction SilentlyContinue
        if ($dir -and $dir.FullName -eq $scratch -and (Resolve-Path -LiteralPath $scratch).Path -eq $scratch -and
            !$dir.LinkType -and !$dir.Parent.LinkType -and
            $dir.Name -match '^RadixForge-Tests-[0-9a-f]{32}$') {
            [IO.Directory]::Delete($scratch, $true)
        }
    }
}

if ($PSCmdlet.ParameterSetName -eq 'Files') { Invoke-LocalTests $Paths; return }
if (!$Watch) { Invoke-LocalTests @(Get-Changes); return }

# Start listening before running tests, so saves during a run are queued.
$watcher = [IO.FileSystemWatcher]::new($root)
$watcher.IncludeSubdirectories = $true
$watcher.NotifyFilter = [IO.NotifyFilters]'LastWrite, FileName'
$watcher.InternalBufferSize = 65536
$prefix = "RadixForge-$([guid]::NewGuid())-"
try {
    foreach ($kind in 'Changed', 'Created', 'Deleted', 'Renamed', 'Error') {
        Register-ObjectEvent -InputObject $watcher -EventName $kind -SourceIdentifier "$prefix$kind"
    }
    $watcher.EnableRaisingEvents = $true
    Write-Host 'Watching RadixForge. Press Ctrl+C to stop.'
    $changes = @(Get-Changes)
    while ($true) {
        try { Invoke-LocalTests @($changes | Sort-Object -Unique) }
        catch { Write-Warning $_.Exception.Message }
        $changes = @()
        while (!$changes.Count) {
            $null = Wait-Event -SourceIdentifier "$prefix*"
            Start-Sleep -Milliseconds 350
            $changes = @(foreach ($event in Get-Event -SourceIdentifier "$prefix*") {
                Remove-Event -EventIdentifier $event.EventIdentifier
                if ($event.SourceIdentifier -eq "$($prefix)Error") {
                    Write-Warning 'Missed file events. Rechecking the current Git changes.'
                    Get-Changes
                } else {
                    $event.SourceEventArgs.Name
                    if ($event.SourceEventArgs -is [IO.RenamedEventArgs]) { $event.SourceEventArgs.OldName }
                }
            }) | Where-Object { $_ -and $_ -notmatch '(^|[\\/])(\.git|bin|obj|artifacts|TestResults|\.vs|BenchmarkDotNet\.Artifacts)([\\/]|$)' }
        }
    }
} finally {
    $watcher.Dispose()
    Unregister-Event -SourceIdentifier "$prefix*"
    Remove-Event -SourceIdentifier "$prefix*" -ErrorAction SilentlyContinue
}
