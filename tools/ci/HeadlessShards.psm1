<#
.SYNOPSIS
    Splits the headless-UI suite (`*UiPerfSmokeTests`) across N concurrent
    `dotnet test` processes and merges what they report. Shared by
    tools/agent/Invoke-Gate.ps1 (-Headless), tools/ci/Invoke-HeadlessUiCi.ps1
    and tools/release/New-Release.ps1 (Invoke-HeadlessUiGate), so the three
    cannot drift on how the suite is cut.

.DESCRIPTION
    WHY PROCESSES. Every case runs on Avalonia.Headless's ONE process-global
    dispatcher, in the serialized `HeadlessUI` collection, so a single testhost
    uses one core of sixteen (measured 2026-10-04: 991 cases, 578 s of summed
    case time == the wall span). A second dispatcher needs a second PROCESS.

    THE PARTITION (New-HeadlessShardPlan) is deterministic and whole-class:
      * the unit is a test CLASS - a class's cases share fixtures, cached
        windows and ordering assumptions, so they always run together;
      * each class weighs its measured seconds from headless-shard-weights.json
        (summed TRX case durations of a full run). A class that file does not
        know yet - a NEW class - weighs its discovered case count times the
        suite's mean seconds per case, so it is assigned on the day it compiles
        without anybody editing a list;
      * longest-processing-time first: heaviest class to the lightest shard,
        ties broken by ordinal class name and lowest shard index. Same inputs,
        same plan, on every machine and culture.

    THE INPUT is the runner's own discovery (`--list-tests` with the suite's
    filter), so the set of classes the shards are given is exactly the set the
    plain filter selects. Each shard then names its classes with one exact
    `--filter-class` per class.

    THE MERGE (Merge-HeadlessTrx) folds the shards' TRX files into one TRX -
    results, definitions, entries, summed counters - that the callers' existing
    TRX readers grade unchanged. A shard that wrote NO TRX contributes nothing,
    so its classes are absent from the merged file and every caller's
    discovered-vs-reported check names them. That is the safety net for a
    crashed shard: absence, never silence.

    Runs under Windows PowerShell 5.1 and pwsh 7.
#>

Set-StrictMode -Off

# "Namespace.Class.Method(args)" -> "Namespace.Class". Theory arguments can
# contain dots, so the parameter list is cut off first.
function Get-HeadlessClassName([string]$TestName) {
    $bare = ($TestName -split '\(', 2)[0]
    if ($bare -match '^(.*)\.[^.]+$') { return $Matches[1] }
    return $bare
}

# One argument for a Windows command line (CommandLineToArgvW rules).
function ConvertTo-CommandLineArgument([string]$Value) {
    if ($Value -ne '' -and $Value -notmatch '[\s"]') { return $Value }
    $escaped = [regex]::Replace($Value, '(\\*)"', '$1$1\"')
    $escaped = [regex]::Replace($escaped, '(\\+)$', '$1$1')
    return '"' + $escaped + '"'
}

<#
    Parses a `dotnet test --list-tests` log into class -> discovered case count.
    The runner prints a (localized!) banner and then one indented fully
    qualified name per line; this keys on the SHAPE of the line, not the banner,
    so a German shell lists the same set.
#>
function Read-HeadlessTestListing([string]$LogPath) {
    $counts = @{}
    foreach ($line in (Get-Content -LiteralPath $LogPath)) {
        $name = $line.Trim()
        if ($name -notmatch '^[A-Za-z_][\w.]*\.[A-Za-z_]\w*(\(.*\))?$' -or $name -notlike 'DotCharter.Tests.*') { continue }
        $class = Get-HeadlessClassName $name
        if ($counts.ContainsKey($class)) { $counts[$class]++ } else { $counts[$class] = 1 }
    }
    return $counts
}

<#
    The argument list of a `dotnet test` discovery run: `--list-tests` goes LAST.
    SDK 11's `dotnet test` reads an optional format value after it
    (`--list-tests [text|json]`), so any flag that followed it was parsed as that
    value and discovery exited 1 (#888). Older SDKs accept the same order.
#>
function New-TestListingArgs([string[]]$DotnetTestArgs, [string[]]$Filter) {
    return [string[]](@($DotnetTestArgs) + @($Filter) + @('--list-tests'))
}

<#
    The argument list of one shard: the caller's prefix, the shard's filter,
    its TRX report and results folder; -ListTests appends `--list-tests` last
    (New-TestListingArgs says why). A $HangDumpTimeout (MTP's format, `20m`)
    adds the HangDump extension's flags to a run (never to a listing): a case
    still running after that long gets the testhost dumped (a heap dump in the
    results folder) and killed, and MTP prints the names of the tests that were
    running into the shard's log (#1127).
#>
function New-TestShardArgs([string[]]$DotnetTestArgs, [string[]]$Filter, [string]$TrxName, [string]$ResultsDirectory, [switch]$ListTests, [string]$HangDumpTimeout = '') {
    $argv = @($DotnetTestArgs) + @($Filter) + @('--report-xunit-trx', '--report-xunit-trx-filename', $TrxName, '--results-directory', $ResultsDirectory)
    if ($HangDumpTimeout -and -not $ListTests) { $argv += @('--hangdump', '--hangdump-timeout', $HangDumpTimeout, '--hangdump-type', 'Heap') }
    if ($ListTests) { $argv += '--list-tests' }
    return [string[]]$argv
}

<#
    Whether the test project named by `--project` in $DotnetTestArgs references
    the MTP HangDump extension. A project without it rejects `--hangdump` as an
    unknown option, so only a project that has it gets the flags.
#>
function Test-ShardHangDumpSupported([string[]]$DotnetTestArgs, [string]$WorkingDirectory) {
    $argv = @($DotnetTestArgs)
    $at = [Array]::IndexOf($argv, '--project')
    if ($at -lt 0 -or $at + 1 -ge $argv.Count) { return $false }
    $project = $argv[$at + 1]
    if (-not [IO.Path]::IsPathRooted($project)) { $project = Join-Path $WorkingDirectory $project }
    if (-not (Test-Path -LiteralPath $project -PathType Leaf)) { return $false }
    return (Get-Content -LiteralPath $project -Raw).Contains('Microsoft.Testing.Extensions.HangDump')
}

<#
    Runs discovery for $Filter and returns class -> case count. $DotnetTestArgs is
    the caller's `test --project ... --no-build [-c ...] [-r ...]` prefix.
#>
function Get-HeadlessDiscovery([string[]]$DotnetTestArgs, [string[]]$Filter, [string]$LogPath) {
    $argv = New-TestListingArgs $DotnetTestArgs $Filter
    & dotnet @argv *> $LogPath
    $code = $LASTEXITCODE
    # A listing that failed part-way still prints the classes it reached (#611):
    # accepting it would shrink both the run plan and the coverage check.
    if ($code -ne 0) {
        $tail = @(Get-Content -LiteralPath $LogPath -ErrorAction SilentlyContinue | Select-Object -Last 15) -join "`n"
        throw "Test discovery exited $code, so its class list may be partial and is not used. Log kept: $LogPath`n$tail"
    }
    return Read-HeadlessTestListing $LogPath
}

<#
    The process start info for one `dotnet` child of a headless run (the CI
    script's retry and isolated runs): no shell, no console window of its own
    (#611; a local run must not pop one), both streams redirected. The
    arguments are one command line (ConvertTo-CommandLineArgument), which
    Windows PowerShell 5.1's .NET Framework needs: it has no ArgumentList.
#>
function New-HeadlessProcessStartInfo([string]$FileName, [string[]]$Arguments, [string]$WorkingDirectory) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $FileName
    $psi.Arguments = (@($Arguments) | ForEach-Object { ConvertTo-CommandLineArgument $_ }) -join ' '
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    if ($WorkingDirectory) { $psi.WorkingDirectory = $WorkingDirectory }
    return $psi
}

# class -> seconds, from the committed weights file. Missing file = no weights.
function Read-HeadlessShardWeights([string]$Path) {
    $weights = @{}
    if (-not $Path -or -not (Test-Path -LiteralPath $Path)) { return $weights }
    $json = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json
    foreach ($p in $json.classes.PSObject.Properties) { $weights[$p.Name] = [double]$p.Value }
    return $weights
}

<#
    The deterministic whole-class partition. $CaseCounts: class -> discovered
    cases (the set to run). $Weights: class -> measured seconds (may be empty or
    stale). Returns one object per NON-EMPTY shard:
    Index (1-based), Classes (ordinal order), Weight (estimated seconds),
    Estimated (classes whose weight was estimated from their case count).
#>
function New-HeadlessShardPlan([System.Collections.IDictionary]$CaseCounts, [System.Collections.IDictionary]$Weights, [int]$ShardCount) {
    if ($ShardCount -lt 1) { throw "ShardCount must be at least 1 (got $ShardCount)." }

    # Mean seconds per case over the classes that are BOTH discovered and measured.
    $knownSeconds = 0.0; $knownCases = 0
    foreach ($class in @($CaseCounts.Keys)) {
        if ($Weights.Contains($class)) { $knownSeconds += $Weights[$class]; $knownCases += $CaseCounts[$class] }
    }
    $perCase = if ($knownCases -gt 0) { $knownSeconds / $knownCases } else { 1.0 }

    $items = New-Object 'System.Collections.Generic.List[object]'
    foreach ($class in @($CaseCounts.Keys)) {
        $estimated = -not $Weights.Contains($class)
        $w = if ($estimated) { $perCase * [double]$CaseCounts[$class] } else { [double]$Weights[$class] }
        $items.Add([pscustomobject]@{ Name = [string]$class; Weight = $w; Estimated = $estimated })
    }
    # Heaviest first; ties by ORDINAL name so the plan does not depend on the culture.
    $items.Sort([System.Comparison[object]] {
        param($a, $b)
        $c = $b.Weight.CompareTo($a.Weight)
        if ($c -ne 0) { return $c }
        return [string]::CompareOrdinal($a.Name, $b.Name)
    })

    $shards = @()
    for ($i = 0; $i -lt $ShardCount; $i++) {
        $shards += [pscustomobject]@{
            Index = $i + 1; Weight = 0.0
            Classes = (New-Object 'System.Collections.Generic.List[string]')
            Estimated = (New-Object 'System.Collections.Generic.List[string]')
        }
    }
    foreach ($item in $items) {
        $target = $shards[0]
        foreach ($s in $shards) { if ($s.Weight -lt $target.Weight) { $target = $s } }  # strict: lowest index wins a tie
        $target.Classes.Add($item.Name)
        if ($item.Estimated) { $target.Estimated.Add($item.Name) }
        $target.Weight += $item.Weight
    }

    $plan = @()
    foreach ($s in $shards) {
        if ($s.Classes.Count -eq 0) { continue }
        $sorted = $s.Classes.ToArray(); [Array]::Sort($sorted, [StringComparer]::Ordinal)
        $plan += [pscustomobject]@{
            Index = $s.Index; Classes = [string[]]$sorted; Weight = $s.Weight; Estimated = [string[]]$s.Estimated.ToArray()
        }
    }
    return $plan
}

# Every process id below (and including) $RootId, from one Win32_Process snapshot.
function Get-ProcessTreeIds([int]$RootId, $Snapshot) {
    $children = @{}
    foreach ($p in $Snapshot) {
        $parent = [int]$p.ParentProcessId
        if (-not $children.ContainsKey($parent)) { $children[$parent] = New-Object 'System.Collections.Generic.List[int]' }
        $children[$parent].Add([int]$p.ProcessId)
    }
    $ids = New-Object 'System.Collections.Generic.List[int]'
    $queue = New-Object 'System.Collections.Generic.Queue[int]'
    $queue.Enqueue($RootId)
    while ($queue.Count -gt 0) {
        $id = $queue.Dequeue()
        if ($ids.Contains($id)) { continue }
        $ids.Add($id)
        if ($children.ContainsKey($id)) { foreach ($c in $children[$id]) { $queue.Enqueue($c) } }
    }
    return $ids.ToArray()
}

function Stop-ProcessTree([int]$RootId) {
    $snapshot = @(Get-CimInstance Win32_Process -Property ProcessId, ParentProcessId -ErrorAction SilentlyContinue)
    $ids = Get-ProcessTreeIds $RootId $snapshot
    [Array]::Reverse($ids)
    foreach ($id in $ids) { try { Stop-Process -Id $id -Force -ErrorAction Stop } catch { } }
}

<#
    Starts one `dotnet test` per shard, all at once, samples each shard's process
    tree (`dotnet test` and the testhost it spawns) for its PEAK working set
    (WorkingSet64), and waits for all of them. Returns one object per shard:
    Index, Classes, Weight, ExitCode, Elapsed, PeakBytes, TrxPath, LogPath,
    TimedOut. The caller
    merges with Merge-HeadlessTrx.

    $ShardTimeout is a DEADLOCK DETECTOR for a hung testhost (the suite used to
    hang forever), never a budget: it is far above any run ever measured, and
    a shard it kills reports no TRX, so its classes are named as absent.

    Invoke-HeadlessShards is Start-TestShards followed by Wait-TestShards. A
    caller that runs two suites at once (Invoke-Gate.ps1 -Gate -Headless)
    starts both and waits on all their shards together.
#>
function Invoke-HeadlessShards {
    param(
        [object[]]$Plan,
        [string[]]$DotnetTestArgs,
        [string]$ResultsDir,
        [string]$Label,
        [string]$Culture = '',
        [string]$WorkingDirectory = (Get-Location).Path,
        [TimeSpan]$ShardTimeout = [TimeSpan]::FromMinutes(60),
        [int]$SampleSeconds = 2,
        [double]$MinFreeGB = 16,
        [int]$HostBatch = 20
    )
    $runs = @(Start-TestShards -Plan $Plan -DotnetTestArgs $DotnetTestArgs -ResultsDir $ResultsDir -Label $Label `
        -Culture $Culture -WorkingDirectory $WorkingDirectory -MinFreeGB $MinFreeGB -HostBatch $HostBatch)
    return Wait-TestShards -Runs $runs -ShardTimeout $ShardTimeout -SampleSeconds $SampleSeconds
}

<#
    Starts one `dotnet test` per plan item and returns the runs, not waiting.
    A plan item names its classes (one exact --filter-class each) or, when it
    carries CommandArgs, gives its filter arguments itself (GateShards.psm1).
    Each shard folder gets classes.txt (the plan's classes, one per line; a
    remainder shard also runs every class its filter in args.txt leaves in) and
    args.txt (the full `dotnet` command line), so a shard that hangs or dies
    can be rebuilt and run alone (#1127). $HangDumpTimeout: see New-TestShardArgs;
    it is applied only when the project has the HangDump extension.
    $MinFreeGB (default 16, #1694; 0 = off): the memory floor, Wait-ShardMemoryFloor before every shard.
    $HostBatch (#1659; default 20, #1694, so every caller batches; 0 = off): a shard that lists more than this many classes runs them
    in batches of at most that many, one after the other, each in a FRESH testhost
    (Get-ShardBatches), because one host's memory piles up over many classes. The
    next batch starts inside Wait-TestShards; the batch TRX files are merged into
    the shard's TRX there. A shard with its own CommandArgs (a remainder) and
    -ListTests are never batched.
#>
function Start-TestShards {
    param(
        [object[]]$Plan,
        [string[]]$DotnetTestArgs,
        [string]$ResultsDir,
        [string]$Label,
        [string]$Culture = '',
        [string]$WorkingDirectory = (Get-Location).Path,
        [switch]$ListTests,
        [string]$HangDumpTimeout = '20m',
        [double]$MinFreeGB = 16,
        [int]$HostBatch = 20,
        [switch]$MemLog
    )
    New-Item -ItemType Directory -Force -Path $ResultsDir | Out-Null
    if ($HangDumpTimeout -and -not (Test-ShardHangDumpSupported $DotnetTestArgs $WorkingDirectory)) { $HangDumpTimeout = '' }
    $runs = @()
    $previousCulture = $env:DOTCHARTER_HEADLESS_CULTURE
    if ($Culture) { $env:DOTCHARTER_HEADLESS_CULTURE = $Culture }
    try {
        foreach ($shard in $Plan) {
            if ($MinFreeGB -gt 0) { Wait-ShardMemoryFloor $MinFreeGB $runs $WorkingDirectory "$Label shard $($shard.Index)" }
            $dir = Join-Path $ResultsDir ("{0}-shard{1}" -f $Label, $shard.Index)
            if (Test-Path -LiteralPath $dir) { Remove-Item -LiteralPath $dir -Recurse -Force }
            New-Item -ItemType Directory -Force -Path $dir | Out-Null
            $trxName = "{0}-shard{1}.trx" -f $Label, $shard.Index
            $filter = @()
            if ($shard.PSObject.Properties['CommandArgs'] -and $null -ne $shard.CommandArgs) { $filter = @($shard.CommandArgs) }
            else { foreach ($c in $shard.Classes) { $filter += @('--filter-class', $c) } }
            $batches = @()
            if ($HostBatch -gt 0 -and -not $ListTests -and -not ($shard.PSObject.Properties['CommandArgs'] -and $null -ne $shard.CommandArgs)) {
                $batches = Get-ShardBatches @($shard.Classes | Where-Object { $_ }) $HostBatch
            }
            $batched = $batches.Count -gt 1
            $pending = New-Object 'System.Collections.Generic.List[object]'
            $batchTrx = @()
            if ($batched) {
                for ($k = 0; $k -lt $batches.Count; $k++) {
                    $bTrx = "{0}-shard{1}-b{2}.trx" -f $Label, $shard.Index, ($k + 1)
                    $bFilter = @(); foreach ($c in $batches[$k]) { $bFilter += @('--filter-class', $c) }
                    $bArgv = New-TestShardArgs $DotnetTestArgs $bFilter $bTrx $dir -HangDumpTimeout $HangDumpTimeout
                    $bLine = ($bArgv | ForEach-Object { ConvertTo-CommandLineArgument $_ }) -join ' '
                    $item = [pscustomobject]@{ Line = $bLine; Out = (Join-Path $dir "stdout-b$($k + 1).log"); Err = (Join-Path $dir "stderr-b$($k + 1).log"); Trx = (Join-Path $dir $bTrx); MemLog = $(if ($MemLog) { Join-Path $dir "memlog-b$($k + 1).tsv" } else { '' }) }
                    $batchTrx += $item.Trx
                    if ($k -gt 0) { $pending.Add($item) }
                }
                $trxArgs = $batches[0]
                $first = @(); foreach ($c in $trxArgs) { $first += @('--filter-class', $c) }
                $argv = New-TestShardArgs $DotnetTestArgs $first ("{0}-shard{1}-b1.trx" -f $Label, $shard.Index) $dir -HangDumpTimeout $HangDumpTimeout
            }
            else { $argv = New-TestShardArgs $DotnetTestArgs $filter $trxName $dir -ListTests:$ListTests -HangDumpTimeout $HangDumpTimeout }
            $line = ($argv | ForEach-Object { ConvertTo-CommandLineArgument $_ }) -join ' '
            Set-Content -LiteralPath (Join-Path $dir 'classes.txt') -Value ([string[]]@($shard.Classes | Where-Object { $_ }))
            Set-Content -LiteralPath (Join-Path $dir 'args.txt') -Value "dotnet $line"
            $out = Join-Path $dir 'stdout.log'; $err = Join-Path $dir 'stderr.log'
            if ($batched) { $out = Join-Path $dir 'stdout-b1.log'; $err = Join-Path $dir 'stderr-b1.log' }
            $memLogPath = ''
            if ($MemLog) { $memLogPath = Join-Path $dir $(if ($batched) { 'memlog-b1.tsv' } else { 'memlog.tsv' }) }
            $previousMemLog = $env:DOTCHARTER_HEADLESS_MEMLOG
            if ($memLogPath) { $env:DOTCHARTER_HEADLESS_MEMLOG = $memLogPath }
            try {
                $proc = Start-Process -FilePath 'dotnet' -ArgumentList $line -WorkingDirectory $WorkingDirectory `
                    -RedirectStandardOutput $out -RedirectStandardError $err -NoNewWindow -PassThru
            }
            finally { $env:DOTCHARTER_HEADLESS_MEMLOG = $previousMemLog }
            $null = $proc.Handle  # Windows PowerShell 5.1 loses ExitCode unless the handle is cached now
            $runs += [pscustomobject]@{
                Index = $shard.Index; Classes = $shard.Classes; Weight = $shard.Weight; Process = $proc
                Started = Get-Date; Elapsed = [TimeSpan]::Zero; PeakBytes = [long]0; ExitCode = $null; TimedOut = $false
                TrxPath = Join-Path $dir $trxName; LogPath = Join-Path $dir 'shard.log'; StdOut = $out; StdErr = $err
                Pending = $pending; BatchTrx = $batchTrx; Batches = [Math]::Max(1, $batches.Count); BatchPeaks = @(); BatchSeconds = [double]0
                BatchExitCode = [int]0; BatchOuts = @($out); BatchErrs = @($err); BatchCurrentPeak = [long]0; BatchNumber = 1; WorkDir = $WorkingDirectory
                MemLogs = @($(if ($memLogPath) { $memLogPath }))
            }
        }
    }
    finally { $env:DOTCHARTER_HEADLESS_CULTURE = $previousCulture }
    return $runs
}

<#
    HOST BATCHES (#1659). The classes split, in order, into groups of at most
    $Size (the last group the rest): 45 classes at 20 are 20, 20 and 5. Each
    group runs in a fresh testhost. $Size 0 or less = one group.
#>
function Get-ShardBatches([string[]]$Classes, [int]$Size) {
    $all = @($Classes | Where-Object { $_ })
    $out = New-Object 'System.Collections.Generic.List[string[]]'
    if ($all.Count -eq 0) { return ,$out }
    if ($Size -le 0) { $Size = $all.Count }
    for ($i = 0; $i -lt $all.Count; $i += $Size) { $out.Add([string[]]@($all[$i..([Math]::Min($i + $Size, $all.Count) - 1)])) }
    return ,$out
}

# True while a batched run still has a batch to start.
function Test-ShardHasPending($Run) {
    return [bool]($Run.PSObject.Properties['Pending'] -and $Run.Pending -and $Run.Pending.Count -gt 0)
}

# A run's current host has ended: books its peak, exit code and time, then starts the next batch
# in a fresh host (or drops the rest when the shard was killed as hung).
function Step-ShardBatch($Run) {
    $Run.Process.WaitForExit()
    $Run.BatchPeaks += [long]$Run.BatchCurrentPeak
    $Run.BatchSeconds += ($Run.Process.ExitTime - $Run.Process.StartTime).TotalSeconds
    if ($Run.BatchExitCode -eq 0 -and $Run.Process.ExitCode -ne 0) { $Run.BatchExitCode = [int]$Run.Process.ExitCode }
    if ($Run.TimedOut) { $Run.Pending.Clear(); return }
    $next = $Run.Pending[0]
    $Run.Pending.RemoveAt(0)
    $previousMemLog = $env:DOTCHARTER_HEADLESS_MEMLOG
    if ($next.MemLog) { $env:DOTCHARTER_HEADLESS_MEMLOG = $next.MemLog; $Run.MemLogs += $next.MemLog }
    try {
        $proc = Start-Process -FilePath 'dotnet' -ArgumentList $next.Line -WorkingDirectory $Run.WorkDir `
            -RedirectStandardOutput $next.Out -RedirectStandardError $next.Err -NoNewWindow -PassThru
    }
    finally { $env:DOTCHARTER_HEADLESS_MEMLOG = $previousMemLog }
    $null = $proc.Handle
    $Run.Process = $proc
    $Run.Started = Get-Date
    $Run.BatchCurrentPeak = [long]0
    $Run.BatchNumber++
    $Run.BatchOuts += $next.Out
    $Run.BatchErrs += $next.Err
}

<#
    THE MEMORY FLOOR (#1656). A testhost starts only while at least $FloorGB of
    physical memory is free. Under it the next one waits while a testhost of
    this checkout is still running, since that one frees its memory when it
    ends; with none running it starts anyway, as waiting could never end.
    Pure: the caller passes the free bytes and the running count.
#>
function Get-ShardStartDecision([long]$FreeBytes, [double]$FloorGB, [int]$Running) {
    if ($FloorGB -le 0 -or ($FreeBytes / 1GB) -ge $FloorGB) { return 'start' }
    if ($Running -gt 0) { return 'wait' }
    return 'start-anyway'
}

# The testhosts of the checkout at $Root still running: $Runs' own processes and
# every DotCharter.Tests / testhost process whose executable lies under $Root
# (another lane's shards in the same run).
function Get-RunningTestHostCount([object[]]$Runs, [string]$Root) {
    $count = @($Runs | Where-Object { $_ -and -not $_.Process.HasExited }).Count
    $prefix = [IO.Path]::GetFullPath($Root).TrimEnd('\') + '\'
    foreach ($p in @(Get-Process -Name 'DotCharter.Tests', 'testhost' -ErrorAction SilentlyContinue)) {
        $path = $null
        try { $path = $p.Path } catch { }
        if ($path -and $path.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { $count++ }
    }
    return $count
}

# Free physical memory in bytes. DOTCHARTER_FREE_MEMORY_GB overrides the reading (a test probe, #1829):
# a test sets it to force "low memory" or "plenty" without depending on the machine. Trains never set it.
function Get-ShardFreeMemoryBytes {
    $probe = $env:DOTCHARTER_FREE_MEMORY_GB
    $gb = 0.0
    if ($probe -and [double]::TryParse($probe, [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$gb)) { return [long]($gb * 1GB) }
    return [long](Get-CimInstance Win32_OperatingSystem -Property FreePhysicalMemory).FreePhysicalMemory * 1KB
}

# Blocks until Get-ShardStartDecision says start (polls every $PollSeconds, at most $MaxMinutes).
function Wait-ShardMemoryFloor([double]$FloorGB, [object[]]$Runs, [string]$Root, [string]$What, [int]$PollSeconds = 5, [int]$MaxMinutes = 30) {
    $deadline = (Get-Date).AddMinutes($MaxMinutes)
    $waited = $false
    while ($true) {
        $free = Get-ShardFreeMemoryBytes
        $decision = Get-ShardStartDecision $free $FloorGB (Get-RunningTestHostCount $Runs $Root)
        $freeText = '{0:0.0} GB free, floor {1:0.#} GB' -f ($free / 1GB), $FloorGB
        if ($decision -eq 'start-anyway') { Write-Host "  memory floor: $What starts anyway ($freeText, no testhost of this checkout left to wait for)"; return }
        if ($decision -eq 'start') { if ($waited) { Write-Host "  memory floor: $What starts ($freeText)" }; return }
        if ((Get-Date) -gt $deadline) { Write-Host "  memory floor: $What starts after waiting $MaxMinutes min ($freeText)"; return }
        if (-not $waited) { Write-Host "  memory floor: $What waits for a testhost to finish ($freeText)"; $waited = $true }
        Start-Sleep -Seconds $PollSeconds
    }
}

# The dotnet-stack global tool, or $null when it is not installed.
function Get-ShardStackTool {
    $command = Get-Command 'dotnet-stack' -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($command) { return $command.Source }
    $tool = Join-Path $env:USERPROFILE '.dotnet\tools\dotnet-stack.exe'
    if (Test-Path -LiteralPath $tool) { return $tool }
    return $null
}

<#
    The DotCharter.Tests methods on the managed stacks in $StackText (dotnet-stack
    report output), as Namespace.Class.Method, in first-seen order. An async
    state machine frame (Class+<Method>d__7.MoveNext) is named by its method.
    The suite's own entry point (TestEntryPoint) is left out.
#>
function Get-ShardStackTestFrames([string]$StackText) {
    $names = New-Object 'System.Collections.Generic.List[string]'
    $pattern = '!(?<type>DotCharter\.Tests\.[\w\.\+]+?)(?:\+<(?<async>\w+)>d__\d+\.MoveNext|\.(?<method>\w+))\('
    foreach ($m in [regex]::Matches([string]$StackText, $pattern)) {
        $method = if ($m.Groups['async'].Success) { $m.Groups['async'].Value } else { $m.Groups['method'].Value }
        $name = $m.Groups['type'].Value + '.' + $method
        if ($name.StartsWith('DotCharter.Tests.TestEntryPoint.')) { continue }
        if (-not $names.Contains($name)) { $names.Add($name) }
    }
    return [string[]]$names.ToArray()
}

<#
    Writes stacks.txt into a hung shard's folder before it is killed: every
    process under the shard (the testhost and anything it started) reported by
    dotnet-stack. All the calls together are bounded by twice $ToolSeconds (a
    process past that budget is listed, not sampled), so a loaded box cannot
    hold the shard past its kill for minutes, and each call by $ToolSeconds.
    dotnet-stack samples for only 10 ms by default, and on a loaded box that
    window often catches no thread at all (an empty report, exit 0, #1162) or
    not the hanging test's thread (#1218). Each call therefore asks for a
    longer window (its hidden --duration: 1 s, doubling per call up to 8 s),
    an empty report is asked for again, and so is a report with managed
    stacks but no DotCharter.Tests method until some process has named a test;
    only the last report of a process is kept. A call that gives no report in
    time is killed, waited for, and asked again too. The shard's root (the
    dotnet test CLI, which never runs a test) is sampled last, and each
    process may use whatever is left of the shared budget, so the test host
    gets it first instead of a fixed half. Error text with no managed frame
    (not a .NET process) is not asked for again. Without dotnet-stack the file
    says so and points at the MTP hang dump the shard's --hangdump-timeout
    leaves in the same folder. Returns Path and Tests
    (Get-ShardStackTestFrames). $Clock is the only time source for the bounds
    (Get-Date; a test hands in its own so what it sees never depends on how
    fast a loaded box starts processes, #1170): each call's wait is fixed from
    the clock before the call starts.
#>
function Save-ShardHangStacks($Run, [string]$StackTool, [int]$ToolSeconds = 60, [scriptblock]$Clock = { Get-Date }) {
    $dir = Split-Path -Parent $Run.StdOut
    $path = Join-Path $dir 'stacks.txt'
    $snapshot = @(Get-CimInstance Win32_Process -Property ProcessId, ParentProcessId, Name -ErrorAction SilentlyContinue)
    $root = [int]$Run.Process.Id
    $ids = @(@(Get-ProcessTreeIds $root $snapshot | Where-Object { $_ -ne $root }) + $root)
    $named = $false
    $window = $true
    $text = New-Object 'System.Collections.Generic.List[string]'
    $deadline = (& $Clock).AddSeconds(2 * $ToolSeconds)
    if (-not $StackTool) {
        $text.Add('dotnet-stack is not installed (dotnet tool install -g dotnet-stack), so no stacks were taken.')
        $text.Add('The MTP hang dump (*.dmp) in this folder, written at the shard''s --hangdump-timeout, holds them instead.')
    }
    foreach ($id in $ids) {
        if (-not $StackTool) { break }
        $name = ($snapshot | Where-Object { [int]$_.ProcessId -eq $id } | Select-Object -First 1).Name
        $text.Add("=== process $id ($name) ===")
        if ((& $Clock) -ge $deadline) { $text.Add('Not sampled: the stack budget was spent.'); continue }
        $calls = 0
        $outs = New-Object 'System.Collections.Generic.List[string]'
        try {
            while ($true) {
                $calls++
                # A call killed below may still hold its files for a moment, so every call writes its own.
                $out = Join-Path $dir "stack-$id-$calls.tmp"
                $outs.Add($out)
                $wait = [Math]::Max(1, [Math]::Min(1000.0 * $ToolSeconds, ($deadline - (& $Clock)).TotalMilliseconds))
                $arguments = "report -p $id"
                if ($window) { $arguments += ' --duration ' + [TimeSpan]::FromSeconds([Math]::Min(8, [Math]::Pow(2, $calls - 1))).ToString('c') }
                $p = Start-Process -FilePath $StackTool -ArgumentList $arguments -RedirectStandardOutput $out `
                    -RedirectStandardError "$out.err" -NoNewWindow -PassThru
                $answered = $p.WaitForExit([int]$wait)
                if (-not $answered) {
                    # The diagnostics port serves one client at a time: the next call must not meet this one.
                    Stop-ProcessTree $p.Id
                    $null = $p.WaitForExit(10000)
                    $text.Add("dotnet-stack gave no report in time (call $calls).")
                }
                $report = @(foreach ($f in @($out, "$out.err")) { if (Test-Path -LiteralPath $f) { Get-Content -LiteralPath $f } })
                $joined = $report -join "`n"
                $empty = -not $joined.Trim()
                $testless = -not $empty -and -not $named -and $joined -match '(?m)^\s*\S+!\S+\(' -and @(Get-ShardStackTestFrames $joined).Count -eq 0
                # A dotnet-stack too old for --duration says so; ask again with its default window.
                $unknown = $window -and $joined -match 'Unrecognized command or argument'
                if ($unknown) { $window = $false }
                if ($answered -and -not ($empty -or $testless -or $unknown)) { break }
                if ($answered) { Start-Sleep -Milliseconds 500 }
                if ((& $Clock) -ge $deadline) {
                    if ($answered) { $text.Add($(if ($empty) { "dotnet-stack printed nothing in $calls call(s)." } else { "dotnet-stack named no test method in $calls call(s)." })) }
                    break
                }
            }
            foreach ($l in $report) { $text.Add([string]$l) }
            if (@(Get-ShardStackTestFrames $joined).Count -gt 0) { $named = $true }
        }
        catch { $text.Add("dotnet-stack failed: $($_.Exception.Message)") }
        finally { foreach ($o in $outs) { Remove-Item -LiteralPath $o, "$o.err" -Force -ErrorAction SilentlyContinue } }
    }
    Set-Content -LiteralPath $path -Value $text.ToArray()
    return [pscustomobject]@{ Path = $path; Tests = [string[]]@(Get-ShardStackTestFrames ($text.ToArray() -join "`n")) }
}

<#
    Samples every run's process tree for its peak working set, waits for all
    of them, and fills in ExitCode, Elapsed, PeakBytes, LogPath and TrxPath
    ($null when the shard wrote none). PeakSumBytes, on every run, is the
    peak of all of them together. A shard that passes $ShardTimeout gets its
    stacks saved (Save-ShardHangStacks, with $StackTool) before it is killed,
    and the DotCharter.Tests methods on those stacks are printed and logged.
#>
function Wait-TestShards {
    param(
        [object[]]$Runs,
        [TimeSpan]$ShardTimeout = [TimeSpan]::FromMinutes(60),
        [int]$SampleSeconds = 2,
        [string]$StackTool = (Get-ShardStackTool)
    )
    $runs = @($Runs)
    $peakSum = [long]0
    $finished = $false
    try {
    while (@($runs | Where-Object { -not $_.Process.HasExited -or (Test-ShardHasPending $_) }).Count -gt 0) {
        Start-Sleep -Seconds $SampleSeconds
        # A batched shard whose host ended gets its next batch in a fresh host (#1659).
        foreach ($r in $runs) { if ($r.Process.HasExited -and (Test-ShardHasPending $r)) { Step-ShardBatch $r } }
        $snapshot = @(Get-CimInstance Win32_Process -Property ProcessId, ParentProcessId -ErrorAction SilentlyContinue)
        $sum = [long]0
        foreach ($r in $runs) {
            if ($r.Process.HasExited) { continue }
            $bytes = [long]0
            foreach ($id in (Get-ProcessTreeIds $r.Process.Id $snapshot)) {
                try { $bytes += (Get-Process -Id $id -ErrorAction Stop).WorkingSet64 } catch { }
            }
            if ($bytes -gt $r.PeakBytes) { $r.PeakBytes = $bytes }
            if ($r.PSObject.Properties['BatchCurrentPeak'] -and $bytes -gt $r.BatchCurrentPeak) { $r.BatchCurrentPeak = $bytes }
            $sum += $bytes
            # Stacks once; a shard whose kill did not take is killed again on the next sample, never sampled again.
            if ($r.TimedOut) { Stop-ProcessTree $r.Process.Id; try { $r.Process.Kill() } catch { } }
            elseif (((Get-Date) - $r.Started) -gt $ShardTimeout) {
                $r.TimedOut = $true
                $hang = Save-ShardHangStacks $r $StackTool
                $tests = if (@($hang.Tests).Count -gt 0) { @($hang.Tests) -join ', ' } else { '(none on a thread; see the hang dump)' }
                $note = "[HeadlessShards] shard $($r.Index) hung. Test methods on its stacks: $tests. Stacks: $($hang.Path)"
                Add-Member -InputObject $r -NotePropertyName HangNote -NotePropertyValue $note -Force
                Write-Host $note
                Stop-ProcessTree $r.Process.Id
            }
        }
        if ($sum -gt $peakSum) { $peakSum = $sum }
    }
    $finished = $true
    }
    finally {
        # Ctrl+C or a throw while waiting: never leave a shard's testhost behind
        # holding the output DLLs (MSB3027 on the next build).
        if (-not $finished) { foreach ($r in $runs) { if (-not $r.Process.HasExited) { Stop-ProcessTree $r.Process.Id } } }
    }

    foreach ($r in $runs) {
        $r.Process.WaitForExit()
        $r.ExitCode = $r.Process.ExitCode
        if ($r.TimedOut -and ($null -eq $r.ExitCode -or $r.ExitCode -eq 0)) { $r.ExitCode = 124 }
        $r.Elapsed = $r.Process.ExitTime - $r.Process.StartTime
        $text = @()
        if ($r.PSObject.Properties['BatchPeaks'] -and $r.Batches -gt 1) {
            # Fold the batches: every host's peak, the worst exit code, the summed time, one TRX (#1659).
            $r.BatchPeaks += [long]$r.BatchCurrentPeak
            $r.BatchSeconds += ($r.Process.ExitTime - $r.Process.StartTime).TotalSeconds
            if ($r.BatchExitCode -ne 0 -and $r.ExitCode -eq 0) { $r.ExitCode = $r.BatchExitCode }
            $r.Elapsed = [TimeSpan]::FromSeconds($r.BatchSeconds)
            $r.PeakBytes = [long](($r.BatchPeaks | Measure-Object -Maximum).Maximum)
            $text += ("[HeadlessShards] shard {0}: {1} hosts; peak per host GB: {2}" -f $r.Index, $r.BatchPeaks.Count, `
                (($r.BatchPeaks | ForEach-Object { '{0:0.00}' -f ($_ / 1GB) }) -join ' '))
            $merged = Merge-HeadlessTrx @($r.BatchTrx) $r.TrxPath
        }
        $files = if ($r.PSObject.Properties['BatchOuts']) { @($r.BatchOuts) + @($r.BatchErrs) } else { @($r.StdOut, $r.StdErr) }
        foreach ($f in $files) { if (Test-Path -LiteralPath $f) { $text += Get-Content -LiteralPath $f } }
        if ($r.PSObject.Properties['HangNote']) { $text += $r.HangNote }
        # The MTP hang dump lists the cases still running in <exe>_<pid>_hang.log, not on stdout.
        foreach ($hangLog in @(Get-ChildItem -LiteralPath (Split-Path -Parent $r.StdOut) -Recurse -Filter '*_hang.log' -ErrorAction SilentlyContinue)) {
            $running = @(Get-Content -LiteralPath $hangLog.FullName | Where-Object { $_ })
            $note = "[HeadlessShards] shard $($r.Index) hang dump fired. Tests still running: $($running -join '; '). Dump and list: $($hangLog.DirectoryName)"
            Write-Host $note
            $text += $note
        }
        if ($r.TimedOut) { $text += "[HeadlessShards] shard $($r.Index) passed the $($ShardTimeout.TotalMinutes)-minute deadlock detector and was KILLED." }
        Set-Content -LiteralPath $r.LogPath -Value $text
        if (-not (Test-Path -LiteralPath $r.TrxPath)) { $r.TrxPath = $null }
    }
    # The concurrent peak across all shards rides on every element so callers can report it.
    foreach ($r in $runs) { Add-Member -InputObject $r -NotePropertyName PeakSumBytes -NotePropertyValue $peakSum -Force }
    return $runs
}

<#
    Folds several xunit TRX files into one: UnitTestResult / UnitTest /
    TestEntry nodes are appended, every numeric Counters attribute is summed,
    the run window is the earliest start to the latest finish, and the outcome
    is Failed if any input failed. Inputs that are $null or missing are skipped
    - their cases are then simply ABSENT, which the callers' coverage checks
    report by class.
#>
function Merge-HeadlessTrx([string[]]$Paths, [string]$OutPath) {
    $ns = 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'
    $existing = @($Paths | Where-Object { $_ -and (Test-Path -LiteralPath $_) })
    if ($existing.Count -eq 0) { return $null }

    [xml]$base = Get-Content -LiteralPath $existing[0] -Raw
    $nsm = New-Object System.Xml.XmlNamespaceManager($base.NameTable)
    $nsm.AddNamespace('t', $ns)
    $root = $base.DocumentElement

    function Get-OrAdd([System.Xml.XmlNode]$Parent, [string]$Name) {
        $node = $Parent.SelectSingleNode("t:$Name", $nsm)
        if (-not $node) { $node = $Parent.AppendChild($base.CreateElement($Name, $ns)) }
        return $node
    }

    $counters = $base.SelectSingleNode('//t:ResultSummary/t:Counters', $nsm)
    $summary = $base.SelectSingleNode('//t:ResultSummary', $nsm)
    $times = $base.SelectSingleNode('t:Times', $nsm)

    for ($i = 1; $i -lt $existing.Count; $i++) {
        [xml]$doc = Get-Content -LiteralPath $existing[$i] -Raw
        $docNs = New-Object System.Xml.XmlNamespaceManager($doc.NameTable)
        $docNs.AddNamespace('t', $ns)
        foreach ($section in @('Results', 'TestDefinitions', 'TestEntries')) {
            $from = $doc.DocumentElement.SelectSingleNode("t:$section", $docNs)
            if (-not $from) { continue }
            $to = Get-OrAdd $root $section
            foreach ($child in @($from.ChildNodes)) { $null = $to.AppendChild($base.ImportNode($child, $true)) }
        }
        $c = $doc.SelectSingleNode('//t:ResultSummary/t:Counters', $docNs)
        if ($c -and $counters) {
            foreach ($a in $c.Attributes) {
                $n = 0L
                if ([long]::TryParse($a.Value, [ref]$n)) {
                    $cur = 0L; [void][long]::TryParse($counters.GetAttribute($a.Name), [ref]$cur)
                    $counters.SetAttribute($a.Name, [string]($cur + $n))
                }
            }
        }
        $s = $doc.SelectSingleNode('//t:ResultSummary', $docNs)
        if ($s -and $summary -and $s.GetAttribute('outcome') -eq 'Failed') { $summary.SetAttribute('outcome', 'Failed') }
        $t = $doc.DocumentElement.SelectSingleNode('t:Times', $docNs)
        if ($t -and $times) {
            foreach ($attr in @('creation', 'queuing', 'start')) {
                $mine = $times.GetAttribute($attr); $theirs = $t.GetAttribute($attr)
                if ($theirs -and (-not $mine -or [datetime]$theirs -lt [datetime]$mine)) { $times.SetAttribute($attr, $theirs) }
            }
            $mine = $times.GetAttribute('finish'); $theirs = $t.GetAttribute('finish')
            if ($theirs -and (-not $mine -or [datetime]$theirs -gt [datetime]$mine)) { $times.SetAttribute('finish', $theirs) }
        }
    }
    $dir = Split-Path -Parent $OutPath
    if ($dir) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
    $base.Save($OutPath)
    return $OutPath
}

<#
    Rewrites the weights file from TRX results: class -> summed case duration in
    seconds. Run after a full headless run whose classes moved a lot; a stale
    file only costs balance, never coverage (an unknown class is estimated).
#>
function Write-HeadlessShardWeights([string[]]$TrxPaths, [string]$OutPath) {
    $ns = @{ t = 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010' }
    $seconds = @{}
    foreach ($path in $TrxPaths) {
        if (-not $path -or -not (Test-Path -LiteralPath $path)) { continue }
        [xml]$doc = Get-Content -LiteralPath $path -Raw
        foreach ($node in @((Select-Xml -Xml $doc -XPath '//t:UnitTestResult' -Namespace $ns) | ForEach-Object { $_.Node })) {
            $class = Get-HeadlessClassName ([string]$node.testName)
            $d = [TimeSpan]::Zero
            if ($node.duration) { [void][TimeSpan]::TryParse([string]$node.duration, [ref]$d) }
            if ($seconds.ContainsKey($class)) { $seconds[$class] += $d.TotalSeconds } else { $seconds[$class] = $d.TotalSeconds }
        }
    }
    $names = [string[]]@($seconds.Keys); [Array]::Sort($names, [StringComparer]::Ordinal)
    $lines = @()
    for ($i = 0; $i -lt $names.Count; $i++) {
        $sep = if ($i -lt $names.Count - 1) { ',' } else { '' }
        $lines += ('    "{0}": {1}{2}' -f $names[$i], [math]::Round($seconds[$names[$i]], 1).ToString([Globalization.CultureInfo]::InvariantCulture), $sep)
    }
    $header = @(
        '{',
        '  "_comment": "Measured seconds per headless-UI class (summed TRX case durations). Balances tools/ci/HeadlessShards.psm1; a class missing here is estimated from its case count. Regenerate: tools/agent/Invoke-Gate.ps1 -Headless -UpdateShardWeights",',
        '  "classes": {'
    )
    $text = (($header + $lines + @('  }', '}')) -join "`n") + "`n"
    [System.IO.File]::WriteAllText($OutPath, $text, (New-Object System.Text.UTF8Encoding($false)))
}

<#
    THE HARNESS-FAULT NEEDLES - the ONE list. A failed case whose message or
    stack contains one of these died inside Avalonia's headless session, before
    or after the test body, not on a product assertion:
      * "You've caused dispatcher loop" - Avalonia's per-test teardown drain
        overran its hard-coded 5 s (Dispatcher.ResetForUnitTests);
      * "EnsureIsolatedApplication" - the per-dispatch app setup threw, which is
        the setup race of #192 ("The calling thread cannot access this object"
        from ServerCompositor..ctor; DotCharter.Tests/Perf/HeadlessUiThreadClaim
        closes it).
    Invoke-Gate.ps1 -Headless (and so Merge-Train.ps1), tools/ci/Invoke-HeadlessUiCi.ps1
    and the release preflight in tools/release/New-Release.ps1 all read it from
    here; Infrastructure/CiWorkflowLintTests fails a script that keeps its own.
#>
$script:HeadlessHarnessFaults = @(
    "You've caused dispatcher loop",
    'EnsureIsolatedApplication'
)

function Get-HeadlessHarnessFaults { return , [string[]]@($script:HeadlessHarnessFaults) }

function Test-HeadlessHarnessFault([string]$Message, [string]$StackTrace) {
    $text = "$Message`n$StackTrace"
    foreach ($needle in $script:HeadlessHarnessFaults) { if ($text.Contains($needle)) { return $true } }
    return $false
}

# Every failed case in a TRX: Name, Class, Message (first non-empty line) and
# IsHarness (Test-HeadlessHarnessFault over the message and the stack).
function Read-HeadlessTrxFailures([string]$TrxPath) {
    $ns = @{ t = 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010' }
    [xml]$doc = Get-Content -LiteralPath $TrxPath -Raw
    $nodes = @((Select-Xml -Xml $doc -XPath "//t:UnitTestResult[@outcome='Failed']" -Namespace $ns) | ForEach-Object { $_.Node })
    foreach ($n in $nodes) {
        $message = ''; $stack = ''
        if ($n.Output -and $n.Output.ErrorInfo) {
            $message = ([string]$n.Output.ErrorInfo.Message).Trim()
            $stack = [string]$n.Output.ErrorInfo.StackTrace
        }
        [pscustomobject]@{
            Name      = [string]$n.testName
            Class     = Get-HeadlessClassName ([string]$n.testName)
            Message   = [string]($message -split "`r?`n" | Where-Object { $_.Trim() } | Select-Object -First 1)
            IsHarness = Test-HeadlessHarnessFault $message $stack
        }
    }
}

<#
    THE RACE RE-RUN DECISION, pure: what to do with a headless run's failures.
      * nothing failed and nothing is absent      -> Pass;
      * a discovered class reported NOTHING       -> Stop (a crashed shard is not the race);
      * any failure WITHOUT a harness-fault needle -> Stop (a product failure is never re-run away);
      * every failure carries a needle            -> Rerun, naming the classes to run
                                                     again, alone, in a fresh process.
    Returns Action ('Pass' | 'Rerun' | 'Stop'), Classes (sorted, unique) and a
    one-line Reason. Invoke-Gate.ps1 -Headless acts on it (Merge-Train.ps1 goes
    through Invoke-Gate); Infrastructure/HeadlessRaceRerunDecisionTests pins it.
#>
function Get-HeadlessRaceRerunDecision([object[]]$Failures, [string[]]$Absent) {
    $failures = @($Failures | Where-Object { $_ })
    $absent = [string[]]@($Absent | Where-Object { $_ })
    if ($failures.Count -eq 0 -and $absent.Count -eq 0) {
        return [pscustomobject]@{ Action = 'Pass'; Classes = [string[]]@(); Reason = 'no failure' }
    }
    if ($absent.Count -gt 0) {
        [Array]::Sort($absent, [StringComparer]::Ordinal)
        return [pscustomobject]@{ Action = 'Stop'; Classes = $absent
            Reason = "$($absent.Count) discovered class(es) reported nothing - not the setup race" }
    }
    $product = @($failures | Where-Object { -not $_.IsHarness })
    if ($product.Count -gt 0) {
        $names = [string[]]@($product | ForEach-Object { [string]$_.Name })
        return [pscustomobject]@{ Action = 'Stop'; Classes = [string[]]@($product | ForEach-Object { [string]$_.Class } | Sort-Object -Unique)
            Reason = "$($product.Count) failure(s) without the harness-fault signature: $($names -join ', ')" }
    }
    $classes = [string[]]@($failures | ForEach-Object { [string]$_.Class } | Sort-Object -Unique)
    [Array]::Sort($classes, [StringComparer]::Ordinal)
    return [pscustomobject]@{ Action = 'Rerun'; Classes = $classes
        Reason = "all $($failures.Count) failure(s) carry the harness-fault signature" }
}

<#
    GRADING WHAT A PROCESS LEFT BEHIND (#611), shared by tools/ci/Invoke-HeadlessUiCi.ps1
    and tools/release/New-Release.ps1 (Invoke-HeadlessUiPass) so the two cannot drift;
    pinned by Infrastructure/HeadlessGradingTests.

    A testhost can exit non-zero after writing a TRX that holds only passes (it
    crashed after its last result, or the session aborted); the TRX alone then reads
    green. Test-HeadlessExitAccepted says whether an exit code is EXPLAINED by the
    results the process wrote, with Microsoft.Testing.Platform's codes: 0 (every test
    passed) yes; 2 (a test failed) only when the results hold a failure, which is
    graded; 8 (zero tests ran) only when results were written and none failed (all
    skipped). Anything else (3 aborted, 7 the host crashed, 124 our deadlock
    detector, no exit code) means the results are incomplete.
#>
function Test-HeadlessExitAccepted($ExitCode, [int]$Total, [int]$Failed) {
    if ($null -eq $ExitCode -or "$ExitCode" -eq '') { return $false }
    $code = [int]$ExitCode
    if ($code -eq 0) { return $true }
    if ($code -eq 2) { return $Failed -gt 0 }
    if ($code -eq 8) { return $Total -gt 0 -and $Failed -eq 0 }
    return $false
}

# Total and Failed of a TRX's counters; 0 and 0 for a missing file.
function Read-HeadlessTrxCounts([string]$TrxPath) {
    if (-not $TrxPath -or -not (Test-Path -LiteralPath $TrxPath)) { return [pscustomobject]@{ Total = 0; Failed = 0 } }
    $ns = @{ t = 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010' }
    [xml]$doc = Get-Content -LiteralPath $TrxPath -Raw
    $counters = (Select-Xml -Xml $doc -XPath '//t:ResultSummary/t:Counters' -Namespace $ns | Select-Object -First 1)
    if (-not $counters) { return [pscustomobject]@{ Total = 0; Failed = 0 } }
    return [pscustomobject]@{ Total = [int]$counters.Node.total; Failed = [int]$counters.Node.failed }
}

<#
    The classes of a first run whose process did not end cleanly: every class of
    a shard (Start-TestShards / Wait-TestShards: Classes, ExitCode, TrxPath) whose
    exit its own TRX does not explain. They are re-run in the fresh retry process
    like an absent class, and each must report there. A run with no Shards (one
    process) names all of $Discovered when its ExitCode is not explained.
#>
function Get-HeadlessIncompleteClasses($Run, [string[]]$Discovered) {
    $classes = @()
    if ($Run.PSObject.Properties['Shards'] -and $null -ne $Run.Shards) {
        foreach ($shard in @($Run.Shards | Where-Object { $_ })) {
            $counts = Read-HeadlessTrxCounts ([string]$shard.TrxPath)
            if (-not (Test-HeadlessExitAccepted $shard.ExitCode $counts.Total $counts.Failed)) { $classes += @($shard.Classes) }
        }
    }
    elseif ($Run.PSObject.Properties['ExitCode']) {
        if (-not (Test-HeadlessExitAccepted $Run.ExitCode $Run.Total $Run.Failed)) { $classes += @($Discovered) }
    }
    return [string[]]@($classes | Where-Object { $_ } | Sort-Object -Unique)
}

# One blocking entry in the shape of a failure that the isolated re-run leaves alone (Name = Class, no Frame).
function New-HeadlessBlockingEntry([string]$Name, [string]$Message) {
    return [pscustomobject]@{ Name = $Name; Class = $Name; Message = $Message; Frame = ''; IsHarness = $false }
}

<#
    The retry's grade. $Retry: the retry run (Failures, RanClasses, ExitCode, Total,
    Failed). $Harness: the first run's harness-fault failures. $MustReport: the
    classes that reported nothing usable in the first run (absent, or from a process
    that did not end cleanly). Returns:
      Product    - the retry's failures without a needle, one entry per MustReport
                   class still silent, and one when the retry's own exit is not
                   explained by its results;
      Unverified - the names of cases that hit a harness fault again, and of first-run
                   harness cases that produced neither a pass nor a failure in the retry.
#>
function Resolve-HeadlessRetry($Retry, [object[]]$Harness, [string[]]$MustReport) {
    $ran = [string[]]@($Retry.RanClasses)
    $product = @($Retry.Failures | Where-Object { $_ -and -not $_.IsHarness })
    $unverified = @($Retry.Failures | Where-Object { $_ -and $_.IsHarness } | ForEach-Object { [string]$_.Name })
    $passed = [string[]]@($Retry.PassedTests)
    $failed = [string[]]@($Retry.Failures | Where-Object { $_ } | ForEach-Object { [string]$_.Name })
    # Another case reporting in the same class says nothing about the original case.
    $unverified += @($Harness | Where-Object { $_ -and $passed -notcontains [string]$_.Name -and $failed -notcontains [string]$_.Name } |
        ForEach-Object { [string]$_.Name })
    foreach ($class in @($MustReport | Where-Object { $_ -and $ran -notcontains $_ } | Sort-Object -Unique)) {
        $product += New-HeadlessBlockingEntry $class ('DISCOVERED but never graded: nothing usable from the full run, and no result in its own retry process. ' +
            'Nothing in this class was graded.')
    }
    if (-not (Test-HeadlessExitAccepted $Retry.ExitCode $Retry.Total $Retry.Failed)) {
        $product += New-HeadlessBlockingEntry "retry process (exit $($Retry.ExitCode))" ('The retry process exited ' +
            "$($Retry.ExitCode), which its results do not explain: they may be incomplete.")
    }
    return [pscustomobject]@{ Product = @($product); Unverified = [string[]]@($unverified | Sort-Object -Unique) }
}

# The blocking failures that go to the isolated re-run: those with a frame in our code
# or a case name (not the class-level entries New-HeadlessBlockingEntry makes).
function Get-HeadlessIsolationCandidates([object[]]$Product) {
    return @($Product | Where-Object { $_ -and ($_.Frame -ne '' -or $_.Class -ne $_.Name) })
}

<#
    The isolated re-run's grade. $Product: the blocking failures so far; $Isolated:
    the isolated run (Failures, PassedTests, RanClasses, ExitCode, Total, Failed).
    A candidate is ORDER-DEPENDENT (dropped from the blocking set, reported) only
    when the isolated process ended cleanly AND that very case passed in it. Every
    OTHER case that fails in isolation joins the blocking set, even one that passed
    in the full run (it depends on state an earlier class left), and one that hit a
    harness fault there is unverified. An exit the isolated results do not explain
    clears nothing and blocks. Returns Product, OrderDependent and Unverified.
#>
function Resolve-HeadlessIsolatedRun([object[]]$Product, $Isolated) {
    $product = @($Product | Where-Object { $_ })
    $accepted = Test-HeadlessExitAccepted $Isolated.ExitCode $Isolated.Total $Isolated.Failed
    $failedNames = [string[]]@($Isolated.Failures | Where-Object { $_ } | ForEach-Object { [string]$_.Name })
    $passed = [string[]]@($Isolated.PassedTests)
    $orderDependent = @()
    if ($accepted) {
        $orderDependent = @(Get-HeadlessIsolationCandidates $product | Where-Object {
                $passed -contains [string]$_.Name -and $failedNames -notcontains [string]$_.Name })
    }
    $cleared = [string[]]@($orderDependent | ForEach-Object { [string]$_.Name })
    $known = [string[]]@($product | ForEach-Object { [string]$_.Name })
    $result = @($product | Where-Object { $cleared -notcontains [string]$_.Name })
    $unverified = @()
    foreach ($f in @($Isolated.Failures | Where-Object { $_ })) {
        if ($known -contains [string]$f.Name) { continue }
        if ($f.IsHarness) { $unverified += [string]$f.Name } else { $result += $f }
    }
    if (-not $accepted) {
        $result += New-HeadlessBlockingEntry "isolated process (exit $($Isolated.ExitCode))" ('The isolated re-run exited ' +
            "$($Isolated.ExitCode), which its results do not explain: no failure is cleared by it.")
    }
    return [pscustomobject]@{ Product = @($result); OrderDependent = @($orderDependent); Unverified = [string[]]@($unverified) }
}

<#
    FAILURE EVIDENCE (#55). A flaky headless case that fails once and leaves no
    message cannot be diagnosed, so every failed run keeps what it printed.

    Get-HeadlessFailureEvidenceRoot: $env:DOTCHARTER_HEADLESS_FAILURES_DIR (CI
    points it at a folder the workflow uploads), else
    %TEMP%\dotcharter-headless-failures.

    Save-HeadlessFailureEvidence copies the given TRX files and logs into a
    timestamped folder under the root, plus failures.txt: for every failed case
    its name, message, stack trace and captured stdout. It saves NOTHING (and
    returns $null) when no TRX holds a failed case, unless -Always is given (a
    crashed shard or a class that never reported leaves no failed case, only a
    log). -Folder adds a later capture (a re-run's) to the same run's folder, so
    the ORIGINAL failure's evidence survives a re-run that passes. A new folder
    prunes the root down to the newest -Keep (default 20) timestamped folders.
    Returns the folder path.
#>
function Get-HeadlessFailureEvidenceRoot {
    if ($env:DOTCHARTER_HEADLESS_FAILURES_DIR) { return [System.IO.Path]::GetFullPath($env:DOTCHARTER_HEADLESS_FAILURES_DIR) }
    return Join-Path ([System.IO.Path]::GetTempPath()) 'dotcharter-headless-failures'
}

function Remove-OldHeadlessFailureFolders([string]$Root, [int]$Keep = 20) {
    if (-not (Test-Path -LiteralPath $Root)) { return }
    $folders = @(Get-ChildItem -LiteralPath $Root -Directory | Where-Object { $_.Name -match '^\d{8}-\d{6}' } |
        Sort-Object Name -Descending)
    if ($folders.Count -le $Keep) { return }
    foreach ($old in ($folders | Select-Object -Skip $Keep)) { Remove-Item -LiteralPath $old.FullName -Recurse -Force -ErrorAction SilentlyContinue }
}

function Save-HeadlessFailureEvidence {
    param(
        [string[]]$TrxPath,
        [string[]]$LogPath,
        [string]$Label = 'run',
        [string]$Root = '',
        [string]$Folder = '',
        [int]$Keep = 20,
        [switch]$Always
    )
    $ns = @{ t = 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010' }
    $trxs = @($TrxPath | Where-Object { $_ -and (Test-Path -LiteralPath $_) })
    $failed = @()
    foreach ($trx in $trxs) {
        [xml]$doc = Get-Content -LiteralPath $trx -Raw
        foreach ($n in @((Select-Xml -Xml $doc -XPath "//t:UnitTestResult[@outcome='Failed']" -Namespace $ns) | ForEach-Object { $_.Node })) {
            $failed += [pscustomobject]@{ Trx = $trx; Node = $n }
        }
    }
    if ($failed.Count -eq 0 -and -not $Always) { return $null }

    $created = $false
    if (-not $Folder) {
        if (-not $Root) { $Root = Get-HeadlessFailureEvidenceRoot }
        New-Item -ItemType Directory -Force -Path $Root | Out-Null
        $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
        $Folder = Join-Path $Root $stamp
        $n = 1
        while (Test-Path -LiteralPath $Folder) { $n++; $Folder = Join-Path $Root ("{0}-{1}" -f $stamp, $n) }
        $created = $true
    }
    New-Item -ItemType Directory -Force -Path $Folder | Out-Null

    foreach ($trx in $trxs) { Copy-Item -LiteralPath $trx -Destination (Join-Path $Folder ("{0}-{1}" -f $Label, (Split-Path $trx -Leaf))) -Force }
    foreach ($log in @($LogPath | Where-Object { $_ -and (Test-Path -LiteralPath $_) })) {
        $parent = Split-Path (Split-Path $log -Parent) -Leaf
        Copy-Item -LiteralPath $log -Destination (Join-Path $Folder ("{0}-{1}-{2}" -f $Label, $parent, (Split-Path $log -Leaf))) -Force
    }

    $text = New-Object System.Text.StringBuilder
    [void]$text.AppendLine("[$Label] $($failed.Count) failed case(s)")
    foreach ($f in $failed) {
        $node = $f.Node
        $message = ''; $stack = ''; $stdout = ''
        if ($node.Output) {
            if ($node.Output.ErrorInfo) { $message = [string]$node.Output.ErrorInfo.Message; $stack = [string]$node.Output.ErrorInfo.StackTrace }
            if ($node.Output.StdOut) { $stdout = [string]$node.Output.StdOut }
        }
        [void]$text.AppendLine('')
        [void]$text.AppendLine("=== FAILED $($node.testName)  (from $(Split-Path $f.Trx -Leaf))")
        [void]$text.AppendLine('--- message'); [void]$text.AppendLine($message.Trim())
        [void]$text.AppendLine('--- stack trace'); [void]$text.AppendLine($stack.Trim())
        [void]$text.AppendLine('--- stdout'); [void]$text.AppendLine($stdout.Trim())
    }
    [System.IO.File]::AppendAllText((Join-Path $Folder 'failures.txt'), $text.ToString())

    if ($created) { Remove-OldHeadlessFailureFolders (Split-Path $Folder -Parent) $Keep }
    return $Folder
}

<#
    RETAINED-HEAP GROWTH PER CLASS (#1697). HeadlessMemoryProbe appends one
    tab-separated line per released app: class, method, working set (MB), managed
    heap after a full GC (MB). A class "keeps memory" when the heap after its LAST
    case sits above the heap after the previous class's last case, in the SAME
    host (one log file = one testhost; the first class of a host has no
    predecessor, so its growth is 0). Each line is measured when the NEXT dispatch
    starts, once the case's app is no longer Avalonia's current one (#1721), so
    the last case of a host has no line. Pure: takes the lines of ONE log,
    returns one row per class in run order.
#>
function Get-HeadlessMemoryGrowth([string[]]$Lines) {
    $order = New-Object 'System.Collections.Generic.List[string]'
    $heap = @{}
    foreach ($line in @($Lines)) {
        if (-not $line) { continue }
        $f = $line.TrimEnd("`r").Split("`t")
        if ($f.Count -lt 4) { continue }
        $mb = 0.0
        if (-not [double]::TryParse($f[3], [System.Globalization.NumberStyles]::Float, [System.Globalization.CultureInfo]::InvariantCulture, [ref]$mb)) { continue }
        if (-not $heap.ContainsKey($f[0])) { $order.Add($f[0]) }
        $heap[$f[0]] = $mb
    }
    $rows = @(); $previous = $null
    foreach ($class in $order) {
        $growth = if ($null -eq $previous) { 0.0 } else { $heap[$class] - $previous }
        $rows += [pscustomobject]@{ Class = $class; HeapMB = [double]$heap[$class]; GrowthMB = [double]$growth }
        $previous = $heap[$class]
    }
    return $rows
}

<#
    THE REPORT DECISION (#1697). Rows from Get-HeadlessMemoryGrowth (any number of
    hosts, concatenated): the $Top classes by growth (growth above 0 only; ties by
    class name), and which of them pass $ThresholdMB (0 = no threshold). The
    headless lane fails when Exceeds is above 0 (#1721).
#>
function Get-HeadlessMemoryReport([object[]]$Rows, [int]$Top = 10, [double]$ThresholdMB = 50) {
    $worst = @(@($Rows) | Where-Object { $_ -and $_.GrowthMB -gt 0 } | Sort-Object @{ Expression = { $_.GrowthMB }; Descending = $true }, Class | Select-Object -First $Top)
    $over = @(if ($ThresholdMB -gt 0) { $worst | Where-Object { $_.GrowthMB -gt $ThresholdMB } })
    return [pscustomobject]@{
        Top = @($worst | ForEach-Object { [pscustomobject]@{ Class = $_.Class; HeapMB = $_.HeapMB; GrowthMB = $_.GrowthMB; Exceeds = ($ThresholdMB -gt 0 -and $_.GrowthMB -gt $ThresholdMB) } })
        Exceeds = $over.Count
        ThresholdMB = $ThresholdMB
    }
}

# Reads every memlog of the runs (one file per host batch); returns the report lines to print and how many classes passed the threshold.
function Format-HeadlessMemoryReport([object[]]$Runs, [int]$Top = 10, [double]$ThresholdMB = 50) {
    $rows = @()
    foreach ($r in @($Runs)) {
        foreach ($p in @($r.MemLogs)) {
            if ($p -and (Test-Path -LiteralPath $p)) { $rows += @(Get-HeadlessMemoryGrowth @(Get-Content -LiteralPath $p)) }
        }
    }
    if ($rows.Count -eq 0) { return [pscustomobject]@{ Lines = @('  retained heap per class: no memory log was written (probe off or no app released).'); Exceeds = 0 } }
    $report = Get-HeadlessMemoryReport $rows $Top $ThresholdMB
    $out = @("  retained heap growth per class, top $Top of $($rows.Count) (full GC; fails above $ThresholdMB MB):")
    if ($report.Top.Count -eq 0) { $out += '    no class grew the retained heap.' }
    foreach ($t in $report.Top) { $out += ('    {0,8:0.0} MB  (heap {1:0} MB)  {2}{3}' -f $t.GrowthMB, $t.HeapMB, $t.Class, $(if ($t.Exceeds) { '  <- OVER THRESHOLD' } else { '' })) }
    if ($report.Exceeds -gt 0) { $out += "    $($report.Exceeds) class(es) over $ThresholdMB MB." }
    return [pscustomobject]@{ Lines = $out; Exceeds = $report.Exceeds }
}

Export-ModuleMember -Function Get-HeadlessClassName, Read-HeadlessTestListing, New-TestListingArgs, New-TestShardArgs, Get-HeadlessDiscovery, `
    Read-HeadlessShardWeights, New-HeadlessShardPlan, Invoke-HeadlessShards, Start-TestShards, Wait-TestShards, Merge-HeadlessTrx, `
    Write-HeadlessShardWeights, Stop-ProcessTree, ConvertTo-CommandLineArgument, `
    Test-ShardHangDumpSupported, Get-ShardStackTool, Get-ShardStackTestFrames, Save-ShardHangStacks, `
    Get-HeadlessHarnessFaults, Test-HeadlessHarnessFault, Read-HeadlessTrxFailures, Get-HeadlessRaceRerunDecision, `
    New-HeadlessProcessStartInfo, Test-HeadlessExitAccepted, Read-HeadlessTrxCounts, Get-HeadlessIncompleteClasses, `
    New-HeadlessBlockingEntry, Resolve-HeadlessRetry, Get-HeadlessIsolationCandidates, Resolve-HeadlessIsolatedRun, `
    Get-HeadlessFailureEvidenceRoot, Remove-OldHeadlessFailureFolders, Save-HeadlessFailureEvidence, `
    Get-ShardStartDecision, Get-RunningTestHostCount, Wait-ShardMemoryFloor, Get-ShardBatches, `
    Get-HeadlessMemoryGrowth, Get-HeadlessMemoryReport, Format-HeadlessMemoryReport
