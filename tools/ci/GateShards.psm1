<#
.SYNOPSIS
    The default gate's per-class durations, and its split across N concurrent
    `dotnet test` processes. Used by tools/agent/Invoke-Gate.ps1 (-Gate, and so
    Merge-Train.ps1 and CI's gate job). The process machinery - start, sample,
    wait, merge the TRX files - is tools/ci/HeadlessShards.psm1's; this module
    only decides WHAT each process runs and reads the durations back.

.DESCRIPTION
    DURATIONS (Read-TrxClassDurations, Get-ClassDurationSummary). A TRX's
    UnitTestResult carries a duration and a testId; its TestDefinitions map the
    id to the class (TestMethod/@className), which is right even for a nested
    class or a case with a custom DisplayName. The summary is the top N classes
    with their seconds and share of the SUMMED case time.

    THE PARTITION (New-GateShardPlan) is an EXACT cover of the gate by
    construction, with no discovery run and no reliance on how a case's name
    lists:
      * shards 1..N-1 each run an explicit list of classes from the weights
        file: `--filter-not-class <the gate's exclusion>` plus one
        `--filter-class` per class;
      * shard N, the REMAINDER, runs the gate's own filter minus every class
        listed for shards 1..N-1 (one `--filter-not-class` each).
    The listed sets are disjoint, so the union of the shards is the gate's case
    set, each case exactly once - whatever classes were added, renamed or
    deleted since the weights were measured (a new class simply runs in the
    remainder; a deleted one matches nothing). Invoke-Gate.ps1 -SelfTest
    proves it against the runner's own listing.

    Balance: longest-processing-time first over the measured class seconds,
    the remainder pre-loaded with the seconds of every class too small to list
    (`otherSeconds` in the weights file). Deterministic: ties by ordinal name
    and lowest shard index.

    The filters go on the command line, plain `--filter-class` /
    `--filter-not-class` the test executable reads like any other (no hook in
    DotCharter.Tests/TestEntryPoint.cs). The remainder's line is the longest -
    it names every listed class - and Windows caps a command line at 32,767
    characters, which `dotnet test` must then pass on to the testhost. So the
    plan lists only the heaviest classes whose names fit -MaxListChars
    (default 20,000); a lighter class beyond it joins the remainder. That is
    a cost in balance only, never in coverage.

    THE RELEASE LANE (Read-ReleaseLane, Get-TestLaneFilter,
    New-ReleaseLaneShardPlan): the heaviest corpus / integration / determinism
    classes are declared in tools/ci/release-lane.json, run by
    `Invoke-Gate.ps1 -ReleaseLane` (always in the merge train, the release
    preflight and CI) and left out of the default gate. See the section below.

    LINT CLASSES (Get-LintClassPatterns, Test-LintClassName) and THE FLAKE
    RETRY (Get-FlakeRetryDecision, Get-FlakeRetryVerdict, #1432): which classes
    only read source, and when a red lane's failing classes run again alone.
    See their sections below.

    Runs under Windows PowerShell 5.1 and pwsh 7.
#>

Set-StrictMode -Off
Import-Module (Join-Path $PSScriptRoot 'HeadlessShards.psm1')

$script:TrxNs = 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'
$script:Invariant = [Globalization.CultureInfo]::InvariantCulture
# A lane with no measured per-testhost peak in tools/ci/lane-weights.json plans this much (GB):
# the biggest idle headless testhost seen when a train filled 64 GB (#1656).
$script:DefaultLanePeakGB = 9.0

function Format-Seconds([double]$Value) { return [math]::Round($Value, 1).ToString($script:Invariant) }

<#
    Class -> summed case seconds and case count over one or more TRX files.
    Returns objects Class, Seconds, Cases sorted heaviest first (ties ordinal).
#>
function Read-TrxClassDurations([string[]]$TrxPaths) {
    $seconds = @{}; $cases = @{}
    foreach ($path in $TrxPaths) {
        if (-not $path -or -not (Test-Path -LiteralPath $path)) { continue }
        [xml]$doc = Get-Content -LiteralPath $path -Raw
        $nsm = New-Object System.Xml.XmlNamespaceManager($doc.NameTable)
        $nsm.AddNamespace('t', $script:TrxNs)
        $classOf = @{}
        foreach ($u in @($doc.SelectNodes('//t:TestDefinitions/t:UnitTest', $nsm))) {
            $m = $u.SelectSingleNode('t:TestMethod', $nsm)
            if ($m -and $m.GetAttribute('className')) { $classOf[$u.GetAttribute('id')] = $m.GetAttribute('className') }
        }
        foreach ($r in @($doc.SelectNodes('//t:Results/t:UnitTestResult', $nsm))) {
            $id = $r.GetAttribute('testId')
            $class = if ($id -and $classOf.ContainsKey($id)) { $classOf[$id] } else { Get-HeadlessClassName $r.GetAttribute('testName') }
            $d = [TimeSpan]::Zero
            $text = $r.GetAttribute('duration')
            if ($text) { [void][TimeSpan]::TryParse($text, $script:Invariant, [ref]$d) }
            if ($seconds.ContainsKey($class)) { $seconds[$class] += $d.TotalSeconds; $cases[$class]++ }
            else { $seconds[$class] = $d.TotalSeconds; $cases[$class] = 1 }
        }
    }
    $list = New-Object 'System.Collections.Generic.List[object]'
    foreach ($k in $seconds.Keys) { $list.Add([pscustomobject]@{ Class = [string]$k; Seconds = [double]$seconds[$k]; Cases = [int]$cases[$k] }) }
    $list.Sort([System.Comparison[object]] {
        param($a, $b)
        $c = $b.Seconds.CompareTo($a.Seconds)
        if ($c -ne 0) { return $c }
        return [string]::CompareOrdinal($a.Class, $b.Class)
    })
    return , $list.ToArray()
}

<#
    The top $Top classes: Rank, Class, Cases, Seconds, Share (percent of the
    summed time), plus the totals. Pure.
#>
function Get-ClassDurationSummary([object[]]$Durations, [int]$Top = 20) {
    $all = @($Durations | Where-Object { $_ })
    $total = 0.0; $caseCount = 0
    foreach ($d in $all) { $total += $d.Seconds; $caseCount += $d.Cases }
    $rows = @()
    $topSeconds = 0.0
    for ($i = 0; $i -lt [math]::Min($Top, $all.Count); $i++) {
        $d = $all[$i]
        $topSeconds += $d.Seconds
        $share = if ($total -gt 0) { 100.0 * $d.Seconds / $total } else { 0.0 }
        $rows += [pscustomobject]@{ Rank = $i + 1; Class = $d.Class; Cases = $d.Cases; Seconds = [math]::Round($d.Seconds, 1); Share = [math]::Round($share, 1) }
    }
    return [pscustomobject]@{
        Classes = $all.Count; Cases = $caseCount; TotalSeconds = [math]::Round($total, 1)
        TopShare = $(if ($total -gt 0) { [math]::Round(100.0 * $topSeconds / $total, 1) } else { 0.0 })
        Top = $rows
    }
}

# The summary as console lines (invariant numbers; the class without the
# DotCharter.Tests. prefix).
function Format-ClassDurationSummary($Summary) {
    $lines = @(('  slowest classes: top {0} of {1} = {2} % of {3} s summed case time ({4} cases)' -f `
        $Summary.Top.Count, $Summary.Classes, (Format-Seconds $Summary.TopShare), (Format-Seconds $Summary.TotalSeconds), $Summary.Cases))
    foreach ($r in $Summary.Top) {
        $name = ([string]$r.Class) -replace '^DotCharter\.Tests\.', ''
        $lines += ('    {0,2}. {1,7} s {2,5} %  {3} ({4})' -f $r.Rank, (Format-Seconds $r.Seconds), (Format-Seconds $r.Share), $name, $r.Cases)
    }
    return , $lines
}

# The summary and EVERY class's duration, as JSON (invariant numbers).
function Write-ClassDurationJson($Summary, [object[]]$Durations, [string]$Path) {
    $doc = [ordered]@{
        classes = $Summary.Classes; cases = $Summary.Cases; totalSeconds = $Summary.TotalSeconds; topShare = $Summary.TopShare
        top = @($Summary.Top | ForEach-Object { [ordered]@{ rank = $_.Rank; class = $_.Class; cases = $_.Cases; seconds = $_.Seconds; share = $_.Share } })
        all = @($Durations | Where-Object { $_ } | ForEach-Object { [ordered]@{ class = $_.Class; cases = $_.Cases; seconds = [math]::Round($_.Seconds, 2) } })
    }
    $json = ConvertTo-Json -InputObject $doc -Depth 4
    [System.IO.File]::WriteAllText($Path, $json, (New-Object System.Text.UTF8Encoding($false)))
}

<#
    The committed weights: Classes (class -> seconds) and OtherSeconds (the
    summed seconds of the classes too small to list). Missing file = none.
#>
function Read-GateShardWeights([string]$Path) {
    $classes = @{}; $other = 0.0
    if ($Path -and (Test-Path -LiteralPath $Path)) {
        $json = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json
        foreach ($p in $json.classes.PSObject.Properties) { $classes[$p.Name] = [double]$p.Value }
        if ($json.otherSeconds) { $other = [double]$json.otherSeconds }
    }
    return [pscustomobject]@{ Classes = $classes; OtherSeconds = $other }
}

<#
    Rewrites the weights file from Read-TrxClassDurations output: every class
    of at least $MinSeconds listed, the rest summed into otherSeconds. A stale
    file costs balance, never coverage (see New-GateShardPlan).
#>
function Write-GateShardWeights([object[]]$Durations, [string]$OutPath, [double]$MinSeconds = 1.0) {
    $listed = @{}; $other = 0.0
    foreach ($d in @($Durations | Where-Object { $_ })) {
        if ($d.Seconds -ge $MinSeconds) { $listed[$d.Class] = $d.Seconds } else { $other += $d.Seconds }
    }
    $names = [string[]]@($listed.Keys); [Array]::Sort($names, [StringComparer]::Ordinal)
    $lines = @()
    for ($i = 0; $i -lt $names.Count; $i++) {
        $sep = if ($i -lt $names.Count - 1) { ',' } else { '' }
        $lines += ('    "{0}": {1}{2}' -f $names[$i], (Format-Seconds $listed[$names[$i]]), $sep)
    }
    $header = @(
        '{',
        ('  "_comment": "Measured seconds per default-gate class (summed TRX case durations of a gate run), classes of at least {0} s; otherSeconds sums the rest. Balances tools/ci/GateShards.psm1; a stale file costs balance, never coverage. Regenerate, best as one process: tools/agent/Invoke-Gate.ps1 -Gate -Shards 1 -UpdateShardWeights",' -f (Format-Seconds $MinSeconds)),
        ('  "otherSeconds": {0},' -f (Format-Seconds $other)),
        '  "classes": {'
    )
    $text = (($header + $lines + @('  }', '}')) -join "`n") + "`n"
    [System.IO.File]::WriteAllText($OutPath, $text, (New-Object System.Text.UTF8Encoding($false)))
}

<#
    The exact-cover partition (see the module help). $Weights: class ->
    seconds. $OtherSeconds: the unlisted classes' seconds, pre-loaded on the
    remainder. $Exclude: the gate's own --filter-not-class patterns. Returns
    one object per non-empty shard: Index, Remainder, Classes (the classes it
    was dealt; for the remainder informational - it runs by exclusion), Weight
    (estimated seconds) and CommandArgs (its filter arguments). $MaxListChars
    caps the characters of the listed class names together (see the help).
#>
function New-GateShardPlan([System.Collections.IDictionary]$Weights, [double]$OtherSeconds, [int]$ShardCount, [string[]]$Exclude,
        [int]$MaxListChars = 20000) {
    if ($ShardCount -lt 1) { throw "ShardCount must be at least 1 (got $ShardCount)." }
    $excludeArgs = @(); foreach ($p in $Exclude) { $excludeArgs += @('--filter-not-class', $p) }
    if ($ShardCount -eq 1) {
        return @([pscustomobject]@{ Index = 1; Remainder = $true; Classes = [string[]]@(); Weight = [double]$OtherSeconds; CommandArgs = [string[]]$excludeArgs })
    }

    $items = New-Object 'System.Collections.Generic.List[object]'
    foreach ($class in @($Weights.Keys)) {
        $name = [string]$class
        $excluded = $false
        foreach ($p in $Exclude) { if ($name -like $p) { $excluded = $true } }
        # A class the gate leaves out is never listed: a listed shard must stay inside the gate.
        if (-not $excluded) { $items.Add([pscustomobject]@{ Name = $name; Weight = [double]$Weights[$class] }) }
    }
    $items.Sort([System.Comparison[object]] {
        param($a, $b)
        $c = $b.Weight.CompareTo($a.Weight)
        if ($c -ne 0) { return $c }
        return [string]::CompareOrdinal($a.Name, $b.Name)
    })

    $shards = @()
    for ($i = 0; $i -lt $ShardCount; $i++) {
        $shards += [pscustomobject]@{ Index = $i + 1; Weight = 0.0; Classes = (New-Object 'System.Collections.Generic.List[string]') }
    }
    $remainder = $shards[$ShardCount - 1]
    $remainder.Weight = [math]::Max(0.0, $OtherSeconds)
    # Heaviest first until the names no longer fit one command line; the rest
    # run in the remainder, by exclusion.
    $chars = 0; $fit = New-Object 'System.Collections.Generic.List[object]'
    foreach ($item in $items) {
        $cost = $item.Name.Length + ' --filter-not-class '.Length
        if ($chars + $cost -le $MaxListChars) { $fit.Add($item); $chars += $cost } else { $remainder.Weight += $item.Weight }
    }
    $items = $fit
    foreach ($item in $items) {
        $target = $shards[0]
        foreach ($s in $shards) { if ($s.Weight -lt $target.Weight) { $target = $s } }  # strict: lowest index wins a tie
        $target.Classes.Add($item.Name)
        $target.Weight += $item.Weight
    }

    $plan = @()
    $listed = New-Object 'System.Collections.Generic.List[string]'
    foreach ($s in $shards) {
        if ($s -eq $remainder -or $s.Classes.Count -eq 0) { continue }
        $sorted = $s.Classes.ToArray(); [Array]::Sort($sorted, [StringComparer]::Ordinal)
        $filter = @($excludeArgs); foreach ($c in $sorted) { $filter += @('--filter-class', $c); $listed.Add($c) }
        $plan += [pscustomobject]@{ Index = $s.Index; Remainder = $false; Classes = [string[]]$sorted; Weight = $s.Weight; CommandArgs = [string[]]$filter }
    }
    $sortedListed = $listed.ToArray(); [Array]::Sort($sortedListed, [StringComparer]::Ordinal)
    $filter = @($excludeArgs); foreach ($c in $sortedListed) { $filter += @('--filter-not-class', $c) }
    $own = $remainder.Classes.ToArray(); [Array]::Sort($own, [StringComparer]::Ordinal)
    $plan += [pscustomobject]@{ Index = $remainder.Index; Remainder = $true; Classes = [string[]]$own; Weight = $remainder.Weight; CommandArgs = [string[]]$filter }
    return $plan
}

<#
    THE RELEASE LANE (tools/ci/release-lane.json). The slow corpus / integration
    / determinism classes leave the default gate and run in their own lane,
    which the merge train, the release preflight and CI always run. The JSON is
    the ONE declared list; the two lanes' filters are both derived from it here,
    so a class is in exactly one of them whatever the file says:
      * default lane  = `--filter-not-class *UiPerfSmokeTests` plus one
        `--filter-not-class` per release class (what a plain `dotnet test`
        runs too, DotCharter.Tests/TestEntryPoint.cs);
      * release lane  = one `--filter-class` per release class.
    Infrastructure/ReleaseLaneLintTests replays both over every test class of
    the assembly (with the headless and golden lanes) and fails a class that
    runs in none or in two.
#>

# The list: Classes (class -> measured seconds, ordinal order) and Why (class ->
# reason). A missing or unreadable file THROWS: a lane nobody can read is never
# "empty", and the gate must not silently run the old, longer set.
function Read-ReleaseLane([string]$Path) {
    if (-not $Path -or -not (Test-Path -LiteralPath $Path)) { throw "The release lane list is missing: $Path" }
    $json = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json
    $names = [string[]]@($json.classes.PSObject.Properties | ForEach-Object { $_.Name })
    [Array]::Sort($names, [StringComparer]::Ordinal)
    $classes = [ordered]@{}; $why = @{}
    foreach ($n in $names) {
        $entry = $json.classes.$n
        $classes[$n] = [double]$entry.seconds
        $why[$n] = [string]$entry.why
    }
    return [pscustomobject]@{ Classes = $classes; Why = $why }
}

# The filter arguments of one lane: 'default' (the default gate) or 'release'.
function Get-TestLaneFilter([ValidateSet('default', 'release')][string]$Lane, [string[]]$ReleaseClasses, [string]$HeadlessPattern = '*UiPerfSmokeTests') {
    $args2 = @()
    if ($Lane -eq 'default') {
        $args2 += @('--filter-not-class', $HeadlessPattern)
        foreach ($c in $ReleaseClasses) { $args2 += @('--filter-not-class', $c) }
    }
    else { foreach ($c in $ReleaseClasses) { $args2 += @('--filter-class', $c) } }
    return , [string[]]$args2
}

<#
    The release lane's shards: every class named by an exact `--filter-class`,
    dealt longest-processing-time first (ties by ordinal name and lowest shard
    index); an empty shard is not returned. Same plan object shape as
    New-GateShardPlan (Index, Remainder = $false, Classes, Weight, CommandArgs).
#>
function New-ReleaseLaneShardPlan([System.Collections.IDictionary]$Weights, [int]$ShardCount) {
    if ($ShardCount -lt 1) { throw "ShardCount must be at least 1 (got $ShardCount)." }
    $items = New-Object 'System.Collections.Generic.List[object]'
    foreach ($class in @($Weights.Keys)) { $items.Add([pscustomobject]@{ Name = [string]$class; Weight = [double]$Weights[$class] }) }
    $items.Sort([System.Comparison[object]] {
        param($a, $b)
        $c = $b.Weight.CompareTo($a.Weight)
        if ($c -ne 0) { return $c }
        return [string]::CompareOrdinal($a.Name, $b.Name)
    })
    $shards = @()
    for ($i = 0; $i -lt $ShardCount; $i++) {
        $shards += [pscustomobject]@{ Index = $i + 1; Weight = 0.0; Classes = (New-Object 'System.Collections.Generic.List[string]') }
    }
    foreach ($item in $items) {
        $target = $shards[0]
        foreach ($s in $shards) { if ($s.Weight -lt $target.Weight) { $target = $s } }
        $target.Classes.Add($item.Name)
        $target.Weight += $item.Weight
    }
    $plan = @()
    foreach ($s in $shards) {
        if ($s.Classes.Count -eq 0) { continue }
        $sorted = $s.Classes.ToArray(); [Array]::Sort($sorted, [StringComparer]::Ordinal)
        $plan += [pscustomobject]@{ Index = $s.Index; Remainder = $false; Classes = [string[]]$sorted; Weight = $s.Weight
            CommandArgs = (Get-TestLaneFilter 'release' $sorted) }
    }
    return $plan
}

# Rewrites the `seconds` of every class a run measured; the reasons and the
# set of classes are the file's own and never change here.
function Write-ReleaseLaneWeights([object[]]$Durations, [string]$Path) {
    $measured = @{}
    foreach ($d in @($Durations | Where-Object { $_ })) { $measured[$d.Class] = $d.Seconds }
    $doc = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json
    $lane = Read-ReleaseLane $Path
    $lines = @()
    $names = @($lane.Classes.Keys)
    for ($i = 0; $i -lt $names.Count; $i++) {
        $n = $names[$i]
        $seconds = if ($measured.ContainsKey($n)) { $measured[$n] } else { $lane.Classes[$n] }
        $sep = if ($i -lt $names.Count - 1) { ',' } else { '' }
        $lines += ('    {0}: {{' -f (ConvertTo-Json -InputObject $n -Compress))
        $lines += ('      "seconds": {0},' -f (Format-Seconds $seconds))
        $lines += ('      "why": {0}' -f (ConvertTo-Json -InputObject $lane.Why[$n] -Compress))
        $lines += ('    }}{0}' -f $sep)
    }
    $head = @('{', ('  "_comment": {0},' -f (ConvertTo-Json -InputObject ([string]$doc._comment) -Compress)), '  "classes": {')
    $text = (($head + $lines + @('  }', '}')) -join "`n") + "`n"
    [System.IO.File]::WriteAllText($Path, $text, (New-Object System.Text.UTF8Encoding($false)))
}

# The names a `dotnet test --list-tests` log lists (the runner indents each by
# two spaces; the banners around them are localized and are not).
function Read-TestListingNames([string]$LogPath) {
    $names = @()
    foreach ($line in (Get-Content -LiteralPath $LogPath)) { if ($line -match '^  (\S.*)$') { $names += $Matches[1].TrimEnd() } }
    return , [string[]]$names
}

<#
    The parity check, pure: do the shards' listings together equal the whole
    gate's listing, case for case (a multiset - a theory lists one name per
    row)? Returns Equal, WholeCount, PartsCount, Missing (in the gate, in no
    shard), Extra (in a shard, not in the gate) and Duplicated (more often in
    the shards than in the gate).
#>
function Compare-TestListings([string[]]$Whole, [object[]]$Parts) {
    $count = @{}
    foreach ($n in $Whole) { if ($count.ContainsKey($n)) { $count[$n]++ } else { $count[$n] = 1 } }
    $partsCount = 0
    $seen = @{}
    foreach ($part in $Parts) {
        foreach ($n in @($part)) {
            if (-not $n) { continue }
            $partsCount++
            if ($seen.ContainsKey($n)) { $seen[$n]++ } else { $seen[$n] = 1 }
        }
    }
    $missing = @(); $extra = @(); $dup = @()
    foreach ($n in $count.Keys) {
        $got = if ($seen.ContainsKey($n)) { $seen[$n] } else { 0 }
        if ($got -eq 0) { $missing += $n } elseif ($got -gt $count[$n]) { $dup += $n } elseif ($got -lt $count[$n]) { $missing += $n }
    }
    foreach ($n in $seen.Keys) { if (-not $count.ContainsKey($n)) { $extra += $n } }
    $sort = { param($a) $x = [string[]]@($a); [Array]::Sort($x, [StringComparer]::Ordinal); , $x }
    return [pscustomobject]@{
        Equal = ($missing.Count -eq 0 -and $extra.Count -eq 0 -and $dup.Count -eq 0 -and $partsCount -eq $Whole.Count)
        WholeCount = $Whole.Count; PartsCount = $partsCount
        Missing = (& $sort $missing); Extra = (& $sort $extra); Duplicated = (& $sort $dup)
    }
}

<#
    Run the lanes at the same time, or one after the other (#1656)? Concurrent
    only when the PLANNED memory (Get-LaneMemoryPlanGB: every testhost at its
    lane's measured peak) fits in $Share - half - of the physical memory free
    before they start. The old rule was a fixed guess (12 GB per two lanes), and
    a merge train ran 12 testhosts at up to 9 GB each on a 64 GB machine, twice.
    Pure: the caller passes the free bytes.
#>
function Get-GateConcurrencyDecision([long]$FreeBytes, [double]$PlannedGB, [double]$Share = 0.5) {
    $free = $FreeBytes / 1GB
    $allowed = $free * $Share
    $text = '{0} GB free, plan {1} GB, {2} GB allowed' -f (Format-Seconds $free), (Format-Seconds $PlannedGB), (Format-Seconds $allowed)
    if ($PlannedGB -le $allowed) { return [pscustomobject]@{ Concurrent = $true; Reason = "concurrent: $text" } }
    return [pscustomobject]@{ Concurrent = $false; Reason = "sequential: $text" }
}

# The lanes' testhosts together, each at its lane's measured peak (PeakGB, Read-LaneWeights).
function Get-LaneMemoryPlanGB([object[]]$Lanes, [System.Collections.IDictionary]$Counts) {
    $sum = 0.0
    foreach ($l in $Lanes) { if ($Counts.Contains($l.Name)) { $sum += [double]$l.PeakGB * [int]$Counts[$l.Name] } }
    return $sum
}

# A lane's per-testhost peak (GB) from its finished shards (Wait-TestShards' PeakBytes).
function Get-ShardsPeakGB([object[]]$Runs) {
    $peak = [long]0
    foreach ($r in $Runs) { if ($r -and [long]$r.PeakBytes -gt $peak) { $peak = [long]$r.PeakBytes } }
    return $peak / 1GB
}

function Get-FreePhysicalMemoryBytes {
    $os = Get-CimInstance Win32_OperatingSystem -Property FreePhysicalMemory
    return [long]$os.FreePhysicalMemory * 1KB
}

<#
    THE LANES AT ONCE (#325). A merge train runs the default gate, the headless
    suite and the release lane side by side, out of ONE budget of testhosts.
    The lanes do not weigh alike - a headless testhost runs its classes one
    after the other, a gate testhost runs them in parallel - so the split is
    measured per lane, in tools/ci/lane-weights.json: Seconds, the lane's
    testhost-seconds (its shards' wall times summed, in one run of all the
    lanes together), and Longest, its longest class (one serial chain, a floor
    no shard count beats).

    Get-LaneShardCounts gives every lane one shard, then deals each further
    shard to the lane whose estimate max(Seconds / n, Longest) is the highest
    AND drops by the extra shard (ties: the earlier lane). A shard that cannot
    shorten its lane is not dealt, so fewer than $Testhosts may come back.
    Returns an ordered name -> shard count.
#>
function Get-LaneShardCounts([object[]]$Lanes, [int]$Testhosts) {
    if ($Testhosts -lt $Lanes.Count) { throw "Testhosts ($Testhosts) must be at least the lane count ($($Lanes.Count))." }
    $counts = [ordered]@{}
    foreach ($l in $Lanes) { $counts[$l.Name] = 1 }
    for ($left = $Testhosts - $Lanes.Count; $left -gt 0; $left--) {
        $best = $null; $bestEstimate = -1.0
        foreach ($l in $Lanes) {
            $n = $counts[$l.Name]
            $estimate = [math]::Max([double]$l.Seconds / $n, [double]$l.Longest)
            $next = [math]::Max([double]$l.Seconds / ($n + 1), [double]$l.Longest)
            if ($next -lt $estimate -and $estimate -gt $bestEstimate) { $best = $l; $bestEstimate = $estimate }
        }
        if (-not $best) { break }
        $counts[$best.Name]++
    }
    return $counts
}

# The measured lanes (name -> Seconds, Longest, PeakGB). A missing file or lane weighs
# every lane alike (Seconds 1, Longest 0): an even split, never a lost lane. A lane
# with no measured peak plans $DefaultLanePeakGB per testhost: the worst seen (#1656).
#
# A peak counts only with a "peakMeasured" date (yyyy-MM-dd) no older than $MaxPeakAgeDays: only a
# measured -UpdateShardWeights run writes one (#1695). A hand-typed, undated or stale peak is
# ignored and the lane plans the default, so the lanes then run one after the other.
function Read-LaneWeights([string]$Path, [string[]]$Names, [datetime]$Now = (Get-Date), [int]$MaxPeakAgeDays = 60) {
    $json = $null
    if ($Path -and (Test-Path -LiteralPath $Path)) { $json = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json }
    $lanes = @()
    foreach ($n in $Names) {
        $entry = if ($json -and $json.lanes) { $json.lanes.$n } else { $null }
        $seconds = if ($entry) { [double]$entry.seconds } else { 1.0 }
        $longest = if ($entry) { [double]$entry.longest } else { 0.0 }
        $peak = $script:DefaultLanePeakGB
        $stamp = $null
        if ($entry -and $entry.PSObject.Properties['peakGB'] -and $entry.PSObject.Properties['peakMeasured']) {
            $when = [datetime]::MinValue
            if ([datetime]::TryParseExact([string]$entry.peakMeasured, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::None, [ref]$when) -and ($Now - $when).TotalDays -le $MaxPeakAgeDays) {
                $peak = [double]$entry.peakGB
                $stamp = [string]$entry.peakMeasured
            }
        }
        $lanes += [pscustomobject]@{ Name = $n; Seconds = $seconds; Longest = $longest; PeakGB = $peak; PeakMeasured = $stamp }
    }
    return , $lanes
}

# Rewrites the file: $Lanes = Name, Seconds, Longest and PeakGB (per testhost; missing = the default).
function Write-LaneWeights([object[]]$Lanes, [string]$Path) {
    $sorted = @($Lanes | Sort-Object Name)
    $lines = @()
    for ($i = 0; $i -lt $sorted.Count; $i++) {
        $sep = if ($i -lt $sorted.Count - 1) { ',' } else { '' }
        $peakText = ''
        if ($sorted[$i].PSObject.Properties['PeakMeasured'] -and $sorted[$i].PeakMeasured -and $sorted[$i].PSObject.Properties['PeakGB']) {
            $peakText = ', "peakGB": {0}, "peakMeasured": "{1}"' -f (Format-Seconds ([double]$sorted[$i].PeakGB)), $sorted[$i].PeakMeasured
        }
        $lines += ('    "{0}": {{ "seconds": {1}, "longest": {2}{3} }}{4}' -f $sorted[$i].Name, (Format-Seconds $sorted[$i].Seconds), (Format-Seconds $sorted[$i].Longest), $peakText, $sep)
    }
    $header = @(
        '{',
        '  "_comment": "Per lane, from ONE run of the lanes together (tools/agent/Invoke-Gate.ps1 -Gate -Headless -ReleaseLane -UpdateShardWeights, as Merge-Train.ps1 runs them): seconds = the shards'' wall times summed, longest = the longest class; peakGB + peakMeasured = the biggest testhost peak working set, written ONLY by a measured -UpdateShardWeights run and dated (a hand-typed, undated or stale peak is ignored: 9 GB a testhost, #1695). Splits the testhosts between the lanes (tools/ci/GateShards.psm1 Get-LaneShardCounts) and plans their memory (Get-LaneMemoryPlanGB: the lanes run together only when the plan fits in half the free RAM, #1656); a stale file costs balance, never coverage.",',
        '  "lanes": {'
    )
    $text = (($header + $lines + @('  }', '}')) -join "`n") + "`n"
    [System.IO.File]::WriteAllText($Path, $text, (New-Object System.Text.UTF8Encoding($false)))
}

<#
    LINT CLASSES (#1432, #1433): the test classes that read the repository's
    files (source, XAML, guides, scripts, resx) or reflect over the built
    assemblies, and time nothing - a rule written as a test. This is the ONE
    place that says which classes they are: the merge train's flake retry never
    re-runs them, and `Invoke-Gate.ps1 -Lints` (#1433) runs exactly them.

    Two ways, so a new lint joins on its own:
      1. BY NAME: a class whose name ends in a suffix of $script:LintClassSuffixes
         (reflection lints such as AssemblyLayeringTests read no file).
      2. BY WHAT IT DOES: a class whose code reads repo files through the repo
         root - it calls `TestPaths.RepoRoot()` (or `FindRepoRoot(`), or uses a
         helper type of DotCharter.Tests whose own code does (GuideManifest,
         MainWindowSource ...) - AND waits on nothing. Found by reading the
         test sources (tools/agent/AffectedTests.psm1 New-AffectedTestIndex),
         once per module load.
    Resolving a repo path is not enough (#1439 review). Not a lint:
      * a class that waits or times anything ($script:LintWaitPattern: threads,
        events, Task.Run/Delay, Stopwatch, a started process). It can time out
        under load even if one of its tests also reads a source file
        (ClosableProgressTests reads one .cs file and races two threads);
      * a repo-root call that names a fixture folder (`Fixtures`, `TestData`);
      * a helper whose own code waits or starts a process (HeadlessShardsModule
        runs a script, PcmDecoderFixture runs ffmpeg, UiSweep drives the app):
        a class that only uses such a helper runs things, it does not read source.
    Get-LintClassPatterns returns both as `--filter-class` patterns (wildcard
    at the start only, as the runner wants): the suffixes, then `*<Class>` for
    every class found by what it does. Plain text matching errs wide: a class
    that runs needlessly costs a fraction of a second, a class left out lets a
    red lint reach the train. Infrastructure/LintSetCoverageTests finds the
    source-reading classes again, independently (a Roslyn parse), and fails when
    one is missing here.

    Get-LintClassSelection is the -Lints run: every lint class by full name,
    minus the headless suite (`*UiPerfSmokeTests`, never in a testhost with the
    rest; -Headless runs it) and the release lane (the slow corpus classes; the
    merge train always runs it), each left out with its reason.
#>
$script:LintClassSuffixes = @('LintTests', 'RatchetTests', 'BudgetTests', 'LayeringTests', 'HygieneTests')
$script:RepoRootCall = '\bTestPaths\s*\.\s*RepoRoot\s*\(|\bFindRepoRoot\s*\('
# Waiting on a thread, an event, a timer or a process: such a class can time out under load.
$script:LintWaitPattern = '\b(?:Thread\s*\.\s*Sleep|new\s+Thread|Task\s*\.\s*(?:Delay|Run|WhenAll|WhenAny)|ManualResetEvent(?:Slim)?|AutoResetEvent|SemaphoreSlim|CountdownEvent|Barrier|TaskCompletionSource|Stopwatch|WaitAsync|Process\s*\.\s*Start|ProcessStartInfo)\b|\.Wait\s*\('
# String and char literals, removed before looking for waits: a lint that checks the source for
# "Task.Run" or "Stopwatch" names them in a string and waits on nothing.
$script:LintLiteral = New-Object System.Text.RegularExpressions.Regex('"""[\s\S]*?"""|@"(?:[^"]|"")*"|"(?:[^"\\\r\n]|\\.)*"|''(?:[^''\\\r\n]|\\.)+''')
# A repo-root call on a line that names a fixture folder reads test data, not source.
$script:LintFixtureLine = '["/\\](?:Fixtures|TestData)["/\\]'
$script:LintFactPattern = '\[(?:\w+\.)*\w*(?:Fact|Theory)\b'
# A top-level type (file-scoped namespace): nested rows and records stay private to their file.
$script:LintTypeDeclaration = '(?m)^(?:(?:public|internal|static|sealed|partial|abstract|file)\s+)*(?:class|struct|record|interface)\s+(?<name>[A-Z]\w*)'
$script:LintScan = @{}

# The helper types of DotCharter.Tests whose own code calls the repo root: the top-level types
# of a file without tests (GuideManifest, MainWindowSource ...). Not transitive: a helper of a
# helper would pull in every fake and temp-folder type. Sorted names. -Runners returns the other
# half: the helpers whose own code waits or starts a process (HeadlessShardsModule runs a script,
# PcmDecoderFixture runs ffmpeg, UiSweep drives the app). They run things and read no source, and
# a class that uses one waits through it.
function Get-RepoRootHelperTypes([string]$RepoRoot, [hashtable]$TestClassNames = @{}, [switch]$Runners) {
    $comment = New-Object System.Text.RegularExpressions.Regex('//[^\r\n]*')
    $helpers = @{}
    foreach ($file in (Get-ChildItem -LiteralPath (Join-Path $RepoRoot 'DotCharter.Tests') -Recurse -Filter '*.cs' -File)) {
        if ($file.FullName -match '[\/](obj|bin)[\/]') { continue }
        $text = $comment.Replace([System.IO.File]::ReadAllText($file.FullName), '')
        # A file with tests is a test file: its classes are judged by their own text.
        if ($text -match $script:LintFactPattern -or -not (Test-LintReadsSource $text)) { continue }
        if ((Test-LintWaits $text) -ne [bool]$Runners) { continue }
        foreach ($m in [regex]::Matches($text, $script:LintTypeDeclaration)) {
            $n = $m.Groups['name'].Value
            # TestPaths is the root itself; a partial test class's other part is judged with the class.
            if ($n -ne 'TestPaths' -and -not $TestClassNames.ContainsKey($n)) { $helpers[$n] = $true }
        }
    }
    $sorted = [string[]]@($helpers.Keys); [Array]::Sort($sorted, [StringComparer]::Ordinal)
    return , $sorted
}

# Does $Text wait on a thread, an event, a clock or a process (string contents aside)?
function Test-LintWaits([string]$Text) { return $script:LintLiteral.Replace($Text, '""') -cmatch $script:LintWaitPattern }

# Does $Text call the repo root other than to reach a fixture folder?
function Test-LintReadsSource([string]$Text) {
    foreach ($line in ($Text -split "`n")) {
        if ($line -match $script:RepoRootCall -and $line -cnotmatch $script:LintFixtureLine) { return $true }
    }
    return $false
}

# Is $Text (a test class with its comments removed) a lint by what it does: it reads repo source
# directly or through a helper in $HelperPattern, and waits on nothing, itself or through a runner
# helper in $RunnerPattern?
function Test-LintClassText([string]$Text, $HelperPattern = $null, $RunnerPattern = $null) {
    if (Test-LintWaits $Text) { return $false }
    if ($null -ne $RunnerPattern -and $RunnerPattern.IsMatch($Text)) { return $false }
    if (Test-LintReadsSource $Text) { return $true }
    return $null -ne $HelperPattern -and $HelperPattern.IsMatch($Text)
}

function New-LintNamePattern([string[]]$Names) {
    if (@($Names).Count -eq 0) { return $null }
    return New-Object System.Text.RegularExpressions.Regex('\b(?:' + ($Names -join '|') + ')\b')
}

# The source scan, once per repo root per module load: Classes = the test-class index entries,
# Reading = full names of the lint classes found by what they do, Helpers = the source helper
# types, Runners = the helper types that wait or start a process.
function Get-LintSourceScan([string]$RepoRoot) {
    if (-not $RepoRoot) { $RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path }
    if ($script:LintScan.ContainsKey($RepoRoot)) { return $script:LintScan[$RepoRoot] }
    Import-Module (Join-Path $PSScriptRoot '..\agent\AffectedTests.psm1') -Scope Local
    $index = New-AffectedTestIndex $RepoRoot
    $testNames = @{}; foreach ($c in $index.Classes.Values) { $testNames[(Get-LintBareName $c.FullName)] = $true }
    $helpers = [string[]](Get-RepoRootHelperTypes $RepoRoot $testNames)
    $runners = [string[]](Get-RepoRootHelperTypes $RepoRoot $testNames -Runners)
    $helperPattern = New-LintNamePattern $helpers
    $runnerPattern = New-LintNamePattern $runners
    $reading = @{}
    foreach ($c in $index.Classes.Values) { if (Test-LintClassText $c.Text $helperPattern $runnerPattern) { $reading[$c.FullName] = $true } }
    $scan = [pscustomobject]@{ Classes = @($index.Classes.Values); Reading = $reading; Helpers = $helpers; Runners = $runners }
    $script:LintScan[$RepoRoot] = $scan
    return $scan
}

# The simple name the runner's patterns match: the outer class of a nested one.
function Get-LintBareName([string]$Class) { return (($Class -split '\.')[-1] -split '\+')[0] }

function Get-LintClassPatterns([string]$RepoRoot = '') {
    $patterns = [System.Collections.Generic.List[string]]::new()
    foreach ($s in $script:LintClassSuffixes) { $patterns.Add("*$s") }
    $bare = @((Get-LintSourceScan $RepoRoot).Reading.Keys | ForEach-Object { Get-LintBareName $_ } | Where-Object { -not (Test-LintClassSuffix $_) } | Sort-Object -Unique)
    foreach ($b in $bare) { $patterns.Add("*$b") }
    return , [string[]]$patterns.ToArray()
}

function Test-LintClassSuffix([string]$Bare) {
    foreach ($s in $script:LintClassSuffixes) { if ($Bare.EndsWith($s, [StringComparison]::Ordinal)) { return $true } }
    return $false
}

# Is $Class (bare or namespace-qualified, nested as Outer+Inner) a lint class by Get-LintClassPatterns?
function Test-LintClassName([string]$Class, [string]$RepoRoot = '') {
    $bare = Get-LintBareName $Class
    if (Test-LintClassSuffix $bare) { return $true }
    foreach ($r in @((Get-LintSourceScan $RepoRoot).Reading.Keys)) { if ((Get-LintBareName $r) -eq $bare) { return $true } }
    return $false
}

<#
    The -Lints run. Returns
      Classes     runner full names to run, sorted
      Excluded    { Class, Reason } for each lint left out ('headless', 'release lane')
      ByName      how many classes a suffix found; ByReading how many read repo files
      Helpers     the helper type names that reach the repo root
    $ReleaseLaneClasses defaults to tools/ci/release-lane.json.
#>
function Get-LintClassSelection([string]$RepoRoot, [string[]]$ReleaseLaneClasses = $null) {
    if ($null -eq $ReleaseLaneClasses) { $ReleaseLaneClasses = @((Read-ReleaseLane (Join-Path $RepoRoot 'tools\ci\release-lane.json')).Classes.Keys) }
    $scan = Get-LintSourceScan $RepoRoot
    $lane = @{}; foreach ($c in $ReleaseLaneClasses) { $lane[$c] = $true }
    $classes = @(); $excluded = @(); $byName = 0
    foreach ($c in $scan.Classes) {
        $named = Test-LintClassSuffix (Get-LintBareName $c.FullName)
        if ($named) { $byName++ }
        if (-not ($named -or $scan.Reading.ContainsKey($c.FullName))) { continue }
        if ($c.FullName.EndsWith('UiPerfSmokeTests', [StringComparison]::Ordinal)) { $excluded += [pscustomobject]@{ Class = $c.FullName; Reason = 'headless' }; continue }
        if ($lane.ContainsKey($c.FullName)) { $excluded += [pscustomobject]@{ Class = $c.FullName; Reason = 'release lane' }; continue }
        $classes += $c.FullName
    }
    $sorted = [string[]]@($classes); [Array]::Sort($sorted, [StringComparer]::Ordinal)
    return [pscustomobject]@{ Classes = $sorted; Excluded = @($excluded | Sort-Object Class); ByName = $byName; ByReading = $scan.Reading.Count; Helpers = $scan.Helpers }
}

<#
    THE FLAKE RETRY (#1432), pure. Half of one day's red merge trains were
    timing tests that timed out under CPU load and passed alone. When a lane
    (gate, headless, release) is red, Invoke-Gate.ps1 -FlakeRetry runs its
    failing classes again, alone, in ONE fresh process, ONCE.

    Get-FlakeRetryDecision($Failures, $Blocked, $MaxClasses): $Failures are
    HeadlessShards.psm1 Read-HeadlessTrxFailures entries (Name, Class, Message);
    $Blocked is the reason the lane is red apart from its failed cases (a
    crashed or silent shard, an absent class) or ''. Returns Action
    ('Rerun' | 'Stop'), Classes (the ones to re-run), Lints and Reason:
      * no failed case                -> Stop (a crash is not a load flake);
      * $Blocked                      -> Stop (cases nobody graded are not retried away);
      * more than $MaxClasses classes -> Stop (a broad failure is not load);
      * only lint classes failed      -> Stop (source does not flake; never retried);
      * otherwise                     -> Rerun the classes that are not lints.
    A failed lint class is never retried and keeps the lane red (Lints), but it
    does not stop the retry of the other classes (#1439 review): the log still
    shows which of them were load flakes.
#>
function Get-FlakeRetryDecision([object[]]$Failures, [string]$Blocked = '', [int]$MaxClasses = 10) {
    $failures = @($Failures | Where-Object { $_ })
    if ($failures.Count -eq 0) { return [pscustomobject]@{ Action = 'Stop'; Classes = [string[]]@(); Lints = [string[]]@(); Reason = 'no failed case in the results - a crash or an empty run is not a flake' } }
    $classes = [string[]]@($failures | ForEach-Object { [string]$_.Class } | Sort-Object -Unique)
    [Array]::Sort($classes, [StringComparer]::Ordinal)
    if ($Blocked) { return [pscustomobject]@{ Action = 'Stop'; Classes = $classes; Lints = [string[]]@(); Reason = $Blocked } }
    if ($classes.Count -gt $MaxClasses) {
        return [pscustomobject]@{ Action = 'Stop'; Classes = $classes; Lints = [string[]]@(); Reason = "$($classes.Count) classes failed, more than $MaxClasses - not a load flake" }
    }
    $lints = [string[]]@($classes | Where-Object { Test-LintClassName $_ })
    $rest = [string[]]@($classes | Where-Object { $lints -notcontains $_ })
    $lintNote = "lint class(es) failed, never retried: $($lints -join ', ')"
    if ($rest.Count -eq 0) { return [pscustomobject]@{ Action = 'Stop'; Classes = $classes; Lints = $lints; Reason = $lintNote } }
    $count = @($failures | Where-Object { $rest -contains [string]$_.Class }).Count
    $reason = "$count failure(s) in $($rest.Count) class(es)"
    if ($lints.Count -gt 0) { $reason += "; $lintNote - the lane stays red" }
    return [pscustomobject]@{ Action = 'Rerun'; Classes = $rest; Lints = $lints; Reason = $reason }
}

<#
    The retry's grade. $Classes: what was re-run; $First: the first run's
    failures; $RetryFailures: the retry's; $RanClasses: every class the retry
    reported a result for; $RetryExit: its process exit. Green only when every
    class reported, nothing failed and the process exited 0. Returns Passed,
    Reason and Flakes: one Class + Text (the first run's first failure, "test:
    message") per class, for the log and the train summary.
#>
function Get-FlakeRetryVerdict([string[]]$Classes, [object[]]$First, [object[]]$RetryFailures, [string[]]$RanClasses, [int]$RetryExit) {
    $failed = @($RetryFailures | Where-Object { $_ })
    $missing = @($Classes | Where-Object { $RanClasses -notcontains $_ })
    $flakes = @()
    foreach ($c in $Classes) {
        $f = @($First | Where-Object { $_ -and [string]$_.Class -eq $c } | Select-Object -First 1)
        $text = if ($f.Count -gt 0) { "$($f[0].Name): $($f[0].Message)".Trim() } else { '' }
        $flakes += [pscustomobject]@{ Class = $c; Text = $text }
    }
    $reason = if ($failed.Count -gt 0) { "failed again alone: $((@($failed | ForEach-Object { [string]$_.Name })) -join ', ')" } `
        elseif ($missing.Count -gt 0) { "reported nothing alone: $($missing -join ', ')" } `
        elseif ($RetryExit -ne 0) { "the retry process exited $RetryExit" } else { '' }
    if ($reason) { return [pscustomobject]@{ Passed = $false; Reason = $reason; Flakes = @() } }
    return [pscustomobject]@{ Passed = $true; Reason = "$($Classes.Count) class(es) green alone"; Flakes = $flakes }
}

Export-ModuleMember -Function Read-TrxClassDurations, Get-ClassDurationSummary, Format-ClassDurationSummary, `
    Write-ClassDurationJson, Read-GateShardWeights, Write-GateShardWeights, New-GateShardPlan, `
    Read-TestListingNames, Compare-TestListings, Get-GateConcurrencyDecision, Get-FreePhysicalMemoryBytes, `
    Get-LaneMemoryPlanGB, Get-ShardsPeakGB, `
    Read-ReleaseLane, Get-TestLaneFilter, New-ReleaseLaneShardPlan, Write-ReleaseLaneWeights, `
    Get-LaneShardCounts, Read-LaneWeights, Write-LaneWeights, Get-LintClassPatterns, Test-LintClassName, `
    Get-RepoRootHelperTypes, Get-LintClassSelection, `
    Get-FlakeRetryDecision, Get-FlakeRetryVerdict
