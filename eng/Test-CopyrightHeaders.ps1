#requires -Version 7.4
# Check repository sources, including new files that have not yet been staged.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$header = @'
// Copyright (c) 2026 Ernie Gunning. All rights reserved.
//
// Licensed under the RadixForge Source-Available License.
// See LICENSE.txt in the project root for license terms.
//
// https://github.com/ToolMaker/RadixForge
'@

$paths = @(git -C $root -c core.quotePath=false ls-files --cached --others --exclude-standard -- ':(icase)*.cs')
if ($LASTEXITCODE -ne 0 -or !$paths.Count) {
    throw 'Could not enumerate RadixForge C# sources.'
}

$lineCount = ($header -split '\r?\n').Count
$expected = $header.Replace("`r`n", "`n")
$invalid = foreach ($path in $paths) {
    $lines = Get-Content -LiteralPath (Join-Path $root $path) -TotalCount $lineCount -Encoding utf8
    if (($lines -join "`n") -cne $expected) {
        $path
    }
}

if ($invalid) {
    throw "Missing or incorrect copyright header. Use the template in eng/Test-CopyrightHeaders.ps1 for:`n$($invalid -join "`n")"
}
Write-Host "Verified copyright headers in $($paths.Count) C# files."
