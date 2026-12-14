<#
.SYNOPSIS
    Checks that two new MCP tools added to two different tool groups on separate branches merge without a conflict.

.DESCRIPTION
    Builds two throwaway commits on top of -Base, each adding one dummy tool the way a real MCP change does: a row in
    the group's file (DotCharter.Mcp/ToolGroups/Mcp<Group>Group.cs), a row (with its own budget) in the group's pin file
    (DotCharter.Tests/Mcp/ToolGroups/<group>.txt), a row in the group's section of docs/agents/services/mcp.md and a note
    on the group's line of docs/agents/MAP.md. Then `git merge-tree --write-tree` merges the two. It also merges two
    tools added to the SAME group, which must conflict, so a green run is not a check that passes whatever it is given.

    The commits are built with a temporary index and never touch the working tree, the real index or any branch; their
    objects are left unreferenced for git gc. Exit code 0: the two groups merge cleanly and the same-group pair conflicts.

.EXAMPLE
    pwsh -NoProfile -File tools/agent/Test-McpGroupMerge.ps1
    pwsh -NoProfile -File tools/agent/Test-McpGroupMerge.ps1 -First tone-reads -Second project-reads
#>
param(
    [string]$Base = 'HEAD',
    [string]$First = 'tone-reads',
    [string]$Second = 'project-reads'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
# git's output is UTF-8; read it as such so the docs' non-ASCII characters survive the round trip.
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
$repo = (git rev-parse --show-toplevel).Trim()
Push-Location $repo
try {
    $baseCommit = (git rev-parse --verify "$Base^{commit}").Trim()

    function Get-BaseText([string]$path) {
        $text = git show "${baseCommit}:$path" | Out-String
        if ($LASTEXITCODE -ne 0) { throw "no $path at $Base" }
        return ($text -replace "`r`n", "`n").TrimEnd("`n") + "`n"
    }

    function Get-GroupClassPath([string]$group) {
        $all = Get-BaseText 'DotCharter.Mcp/ToolGroups/McpToolGroups.cs'
        $m = [regex]::Match($all, '\("' + [regex]::Escape($group) + '",\s*(\w+)\.Entries\)')
        if (-not $m.Success) { throw "no tool group named $group in McpToolGroups.All" }
        return "DotCharter.Mcp/ToolGroups/$($m.Groups[1].Value).cs"
    }

    # The edits one new tool makes in its group's files.
    function Get-ToolEdits([string]$group, [string]$tool) {
        $edits = @{}

        $path = Get-GroupClassPath $group
        $lines = [System.Collections.Generic.List[string]]((Get-BaseText $path).TrimEnd("`n") -split "`n")
        $close = $lines.FindIndex({ param($l) $l -match '^\s*\];\s*$' })
        $indent = ' ' * (($lines[$close] -replace '\S.*$', '').Length + 4)
        $lines[$close - 1] = $lines[$close - 1] + ','
        $lines.Insert($close, "$indent    (_, _) => Task.FromResult<object>(0))")
        $lines.Insert($close, "$indent" + "Read<NoArgs>(`"$tool`", `"A dummy tool for the merge check.`",")
        $edits[$path] = ($lines -join "`n") + "`n"

        $path = "DotCharter.Tests/Mcp/ToolGroups/$group.txt"
        $text = Get-BaseText $path
        $edits[$path] = $text + "$tool read any 64 {}`n"

        $path = 'docs/agents/services/mcp.md'
        $lines = [System.Collections.Generic.List[string]]((Get-BaseText $path).TrimEnd("`n") -split "`n")
        $header = $lines.FindIndex({ param($l) $l.StartsWith("### ``$group``:") })
        if ($header -lt 0) { throw "mcp.md has no section for $group" }
        $row = $lines.FindIndex($header, { param($l) $l.StartsWith('| `') })
        while ($row + 1 -lt $lines.Count -and $lines[$row + 1].StartsWith('|')) { $row++ }
        $lines.Insert($row + 1, "| ``$tool`` | a dummy tool for the merge check |")
        $edits[$path] = ($lines -join "`n") + "`n"

        $path = 'docs/agents/MAP.md'
        $lines = (Get-BaseText $path).TrimEnd("`n") -split "`n"
        $at = [array]::FindIndex($lines, [Predicate[string]]{ param($l) $l.StartsWith("- $group (") })
        if ($at -lt 0) { throw "MAP.md has no line for $group" }
        $lines[$at] = $lines[$at] + " ``$tool`` is a dummy."
        $edits[$path] = ($lines -join "`n") + "`n"
        return $edits
    }

    function New-ToolCommit([hashtable[]]$editSets, [string]$message) {
        $index = Join-Path ([IO.Path]::GetTempPath()) "mcp-merge-$([guid]::NewGuid().ToString('N')).index"
        $env:GIT_INDEX_FILE = $index
        try {
            git read-tree $baseCommit
            foreach ($edits in $editSets) {
                foreach ($path in $edits.Keys) {
                    $file = Join-Path ([IO.Path]::GetTempPath()) "mcp-merge-$([guid]::NewGuid().ToString('N')).txt"
                    [IO.File]::WriteAllText($file, $edits[$path], [Text.UTF8Encoding]::new($false))
                    $blob = (git hash-object -w --no-filters $file).Trim()
                    Remove-Item $file
                    git update-index --cacheinfo "100644,$blob,$path"
                    if ($LASTEXITCODE -ne 0) { throw "update-index failed for $path" }
                }
            }
            $tree = (git write-tree).Trim()
            return (git commit-tree $tree -p $baseCommit -m $message).Trim()
        }
        finally {
            Remove-Item Env:GIT_INDEX_FILE
            Remove-Item $index -ErrorAction SilentlyContinue
        }
    }

    function Test-Merge([string]$left, [string]$right) {
        $output = git merge-tree --write-tree --name-only $left $right 2>&1 | Out-String
        return @{ Clean = ($LASTEXITCODE -eq 0); Output = $output.Trim() }
    }

    $a = New-ToolCommit @(Get-ToolEdits $First 'dummy_first') "dummy tool in $First"
    $b = New-ToolCommit @(Get-ToolEdits $Second 'dummy_second') "dummy tool in $Second"
    $different = Test-Merge $a $b
    $c = New-ToolCommit @(Get-ToolEdits $First 'dummy_third') "another dummy tool in $First"
    $same = Test-Merge $a $c

    Write-Host "dummy commits (git show <id> to see them): $First $a, $Second $b, $First again $c"
    Write-Host "two groups ($First + $Second): $(if ($different.Clean) { 'merge cleanly' } else { "CONFLICT`n$($different.Output)" })"
    Write-Host "one group ($First + $First): $(if ($same.Clean) { 'merge cleanly (the check cannot see a conflict)' } else { 'conflict, as it must' })"
    if (-not $different.Clean -or $same.Clean) { exit 1 }
}
finally {
    Pop-Location
}
