# The ONE place the dev-build environment of the agent scripts is decided
# (Invoke-Gate.ps1 and Merge-Train.ps1 both import it, #153).

# The SDK's implicit SourceLink stamps HEAD's commit id into every project's
# AssemblyInformationalVersion (and its SourceLink file, a compiler input). Every
# new commit - a train's fresh merge commit, an agent's own commit in a worktree -
# changes HEAD, so with it on every project recompiles and the kept bin/obj save
# nothing (measured on #668: 187 s both cold and "incremental"). Off for dev builds
# only; product code reads the version with or without the `+sha` suffix
# (RscpFormatContract, AppVersionTests). Release publishes (New-Release.ps1) never
# go through here and keep the real stamp. A caller that already set the variable
# (to anything) keeps its value.
function Enable-IncrementalDevBuild {
    if ([string]::IsNullOrEmpty($env:SuppressImplicitGitSourceLink)) {
        $env:SuppressImplicitGitSourceLink = 'true'
    }
}

# ---- CPU plan (#171, #1619) ---------------------------------------------------
# Builds, gates and merge trains use EVERY logical processor at Normal priority by default
# (owner decision 2026-12-12; it replaces the #1535 plan of CPUs 16-31 at Idle). The process and
# its children are never lowered to BelowNormal or Idle. -HalfCores brings back the old
# half-PC plan for when the machine must stay free: on 32+ logical processors the second chiplet,
# CPUs 16-31 (mask 0xFFFF0000, 4 shards; a bare 0xFFFF0000 literal is a NEGATIVE int32 in
# PowerShell) at Idle; on 16-31 processors CPUs 8-15 (mask 0xFF00, 4 shards) at BelowNormal.
# -AllCores is kept as a no-op alias (scripts pass it). The decision is a pure function
# (Get-DevCpuPlan); Set-DevCpuPlan is the only part that touches the machine.

$script:HalfMask = [int64]0xFF00
$script:SecondChipletMask = [Convert]::ToInt64("FFFF0000", 16)

# Pure decision. Mask 0 = leave the affinity as the caller set it (fewer than 16
# logical processors: the half/all split does not exist). Shards: 8 on all cores, 4 on half.
# DOTCHARTER_CPU_MASK (hex, with or without 0x) is an opt-in session limit and wins over
# everything else, -HalfCores and the processor count included: that mask, and
# max(1, min(8, CPUs in the mask / 2)) shards, at Normal. Unset or blank = the default below.
function Get-DevCpuPlan {
    param([int]$Processors, [switch]$AllCores, [switch]$HalfCores)
    $raw = $env:DOTCHARTER_CPU_MASK
    if (-not [string]::IsNullOrWhiteSpace($raw)) {
        $hex = $raw.Trim() -replace '^0[xX]', ''
        $mask = [int64]0
        if ($hex -notmatch '^[0-9A-Fa-f]{1,15}$' -or -not [int64]::TryParse($hex, [Globalization.NumberStyles]::AllowHexSpecifier, [Globalization.CultureInfo]::InvariantCulture, [ref]$mask) -or $mask -le 0) {
            throw "DOTCHARTER_CPU_MASK must be a non-zero hex CPU mask such as FF0000, got '$raw'."
        }
        $cpus = 0
        for ($m = $mask; $m -ne 0; $m = $m -shr 1) { if ($m -band 1) { $cpus++ } }
        $shards = [Math]::Max(1, [Math]::Min(8, [int][Math]::Floor($cpus / 2)))
        return [pscustomobject]@{ Name = 'override'; Priority = 'Normal'; Mask = $mask; Shards = $shards; Reason = "DOTCHARTER_CPU_MASK=$raw ($cpus CPUs)" }
    }
    if ($Processors -lt 16) {
        return [pscustomobject]@{ Name = 'unchanged'; Priority = 'Normal'; Mask = [int64]0; Shards = 4; Reason = "$Processors logical processors (< 16), affinity left as set" }
    }
    if ($HalfCores) {
        if ($Processors -ge 32) {
            return [pscustomobject]@{ Name = 'chiplet2'; Priority = 'Idle'; Mask = $script:SecondChipletMask; Shards = 4; Reason = '-HalfCores (CPUs 16-31, Idle)' }
        }
        return [pscustomobject]@{ Name = 'half'; Priority = 'BelowNormal'; Mask = $script:HalfMask; Shards = 4; Reason = '-HalfCores (CPUs 8-15, BelowNormal)' }
    }
    return [pscustomobject]@{ Name = 'all'; Priority = 'Normal'; Mask = ([int64]1 -shl [Math]::Min($Processors, 62)) - 1; Shards = 8; Reason = 'default (all cores, Normal)' }
}

# The MAIN checkout, even from a worktree (worktrees live under it).
function Get-DevMainCheckout {
    $common = "$(git -C $PSScriptRoot rev-parse --path-format=absolute --git-common-dir)".Trim() -replace '/', '\'
    return Split-Path $common -Parent
}

# Decide from the machine, pin THIS process (children inherit) and put it at
# the plan's priority (Normal by default; a session started at a lower priority is raised,
# because every testhost inherits it and an Idle process on shared cores gets ~0.5 % of a
# core), print the choice. Returns the plan.
function Set-DevCpuPlan {
    param([switch]$AllCores, [switch]$HalfCores, [switch]$Quiet)
    $plan = Get-DevCpuPlan -Processors ([int]$env:NUMBER_OF_PROCESSORS) -AllCores:$AllCores -HalfCores:$HalfCores
    $self = [Diagnostics.Process]::GetCurrentProcess()
    if ($plan.Mask -ne 0) { $self.ProcessorAffinity = [IntPtr]$plan.Mask }
    if ([string]$self.PriorityClass -ne $plan.Priority) { $self.PriorityClass = $plan.Priority }
    if (-not $Quiet) { Write-Host ("cpus: {0} (mask {1:X}, {2} shards by default) - {3}" -f $plan.Name, $plan.Mask, $plan.Shards, $plan.Reason) }
    return $plan
}

# ---- the gate's result folder (#613) --------------------------------------------
# Pure: where a gate run writes its logs and TRX files. An explicit -ResultsDir is
# the caller's. Otherwise one folder per CHECKOUT under $TempRoot, keyed by the
# checkout's canonical path (two worktrees named alike, or two separate clones,
# never share one), holding one folder per RUN ($RunId), so two runs in one
# checkout never write over each other's logs and TRX files.
function Get-GateResultRoot {
    param(
        [Parameter(Mandatory)][string]$RepoRoot,
        [string]$ResultsDir = '',
        [Parameter(Mandatory)][string]$TempRoot,
        [Parameter(Mandatory)][string]$RunId
    )
    # Path.Combine, not Join-Path: an absolute -ResultsDir (another drive, as a
    # CI runner's temp folder is) must win, not be glued onto the repo root (#888).
    if ($ResultsDir) { return [System.IO.Path]::GetFullPath([System.IO.Path]::Combine($RepoRoot, $ResultsDir)) }
    return Join-Path (Get-GateCheckoutRoot -RepoRoot $RepoRoot -TempRoot $TempRoot) $RunId
}

# Pure: the per-checkout folder the run folders live in.
function Get-GateCheckoutRoot {
    param([Parameter(Mandatory)][string]$RepoRoot, [Parameter(Mandatory)][string]$TempRoot)
    $canonical = [System.IO.Path]::GetFullPath($RepoRoot).TrimEnd('\', '/').ToLowerInvariant()
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try { $bytes = $sha.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($canonical)) } finally { $sha.Dispose() }
    $hash = -join ($bytes[0..5] | ForEach-Object { $_.ToString('x2') })
    return Join-Path $TempRoot ("dotcharter-gate-{0}-{1}" -f (Split-Path -Leaf $canonical), $hash)
}

# Pure: a run id that sorts by start time and is unique per process.
function New-GateRunId {
    param([Parameter(Mandatory)][datetime]$Now, [Parameter(Mandatory)][int]$ProcessId)
    return '{0:yyyyMMdd-HHmmss}-{1}' -f $Now, $ProcessId
}

# Pure: the run folders to delete, oldest first, keeping the newest $Keep and never $Except (the current run).
function Select-StaleGateRuns {
    param([string[]]$Names = @(), [int]$Keep = 10, [string]$Except = '')
    $others = @($Names | Where-Object { $_ -and $_ -ne $Except } | Sort-Object -Descending)
    if ($others.Count -le $Keep) { return @() }
    return @($others[$Keep..($others.Count - 1)] | Sort-Object)
}

Export-ModuleMember -Function Enable-IncrementalDevBuild, Get-DevCpuPlan, Get-DevMainCheckout, Set-DevCpuPlan,
    Get-GateResultRoot, Get-GateCheckoutRoot, New-GateRunId, Select-StaleGateRuns
