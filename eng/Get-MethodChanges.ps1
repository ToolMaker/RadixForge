#requires -Version 7.4
# Only narrow a file selection when *all* differences are inside known method
# bodies. Signatures, fields, directives, added methods and parse errors keep
# the entire owning area. Compare both sides so deletions cannot disappear.
param(
    [Parameter(Mandatory)][AllowEmptyString()][string] $Before,
    [Parameter(Mandatory)][AllowEmptyString()][string] $After
)
$ErrorActionPreference = 'Stop'
function Get-MethodMap([string] $Text) {
    $text = $Text.ReplaceLineEndings([string][char]10).TrimEnd([char]10)
    if ($text -match '(?m)^\s*#(if|else|elif|define|undef)\b') { return }
    $syntax = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($text).GetRoot()
    if ($syntax.ContainsDiagnostics) { return }

    $parts = [Text.StringBuilder]::new()
    $bodies = [Collections.Generic.List[object]]::new()
    $start = 0
    foreach ($node in $syntax.DescendantNodes()) {
        if ($node -isnot [Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax]) { continue }
        $body = $node.Body ?? $node.ExpressionBody
        if (!$body) { continue }
        $span = $body.Span
        $null = $parts.Append($text, $start, $span.Start - $start)
        $null = $parts.Append([char]0)
        $bodies.Add([pscustomobject]@{
            Name = $node.Parent.Identifier.ValueText + '.' + $node.Identifier.ValueText
            Text = $text.Substring($span.Start, $span.Length)
        })
        $start = $span.End
    }
    $null = $parts.Append($text, $start, $text.Length - $start)
    [pscustomobject]@{ Outside = $parts.ToString(); Bodies = $bodies }
}

$old = Get-MethodMap $Before
$new = Get-MethodMap $After
if (!$old -or !$new -or $old.Bodies.Count -ne $new.Bodies.Count -or
    ![StringComparer]::Ordinal.Equals($old.Outside, $new.Outside)) { return }
for ($i = 0; $i -lt $new.Bodies.Count; $i++) {
    if (![StringComparer]::Ordinal.Equals($old.Bodies[$i].Text, $new.Bodies[$i].Text)) {
        $new.Bodies[$i].Name
    }
}
