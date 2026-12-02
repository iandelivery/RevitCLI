<#
.SYNOPSIS
    Renders the live before/after tables (live-table.ps1 output) as a Markdown
    report: one row per command and view type, with the status change and the
    rejection kind after the generated guard.
.EXAMPLE
    pwsh -File live-report.ps1 -Before dist\...\before.json -After dist\...\after.json -Out dist\...\before-after.md
#>
param(
    [Parameter(Mandatory = $true)][string]$Before,
    [Parameter(Mandatory = $true)][string]$After,
    [Parameter(Mandatory = $true)][string]$Out
)

$ErrorActionPreference = 'Stop'
$b = (Get-Content $Before -Raw | ConvertFrom-Json).rows
$a = (Get-Content $After -Raw | ConvertFrom-Json).rows
$bmap = @{}
foreach ($r in $b) { $bmap["$($r.command)|$($r.view)"] = $r }

function Classify($r) {
    if ($null -eq $r.status) { return 'unreachable' }
    if ($r.status -eq 'success') { return 'success' }
    if ($r.rejection_kind) { return "rejected ($($r.rejection_kind))" }
    if ($r.message -match 'not found') { return 'error: not found' }
    if ($r.message -match 'Parameter name:') { return "error: Revit raw text" }
    return 'error'
}

$types = @('FloorPlan', 'CeilingPlan', 'EngineeringPlan', 'AreaPlan', 'Section', 'Detail', 'Elevation', 'ThreeD', 'DraftingView', 'DrawingSheet', 'Schedule', 'PanelSchedule', 'Rendering')
$commands = @($a | ForEach-Object { $_.command } | Select-Object -Unique)
$lines = New-Object System.Collections.Generic.List[string]
$lines.Add('# Live before/after: every view-taking command x every fixture view type (Revit 2019)')
$lines.Add('')
$lines.Add("Before: bridge 2019.2.1.0 (hand-written guard). After: $((Get-Content (Join-Path (Split-Path -Parent $After) 'after-deployed-version.txt'))). Each cell lists the outcomes for the views of that type: view name = before -> after.")
$lines.Add('')
foreach ($command in $commands) {
    $lines.Add("## $command")
    $lines.Add('')
    $lines.Add('| view | before | after | rejection kind |')
    $lines.Add('|---|---|---|---|')
    foreach ($r in ($a | Where-Object { $_.command -eq $command })) {
        $o = $bmap["$($r.command)|$($r.view)"]
        $before = Classify $o
        $after = Classify $r
        $mark = if ($before -ne $after) { ' **changed**' } else { '' }
        $lines.Add("| $($r.view) ($($r.view_type)$(if ($r.is_template) { ', template' }))$(if ($r.is_template) { '' }) | $before | $after$mark | $($r.rejection_kind) |")
    }
    $lines.Add('')
}
$leaksAfter = @($a | Where-Object { $_.message -match 'Parameter name:' })
$lines.Add('## Leaks after the change')
$lines.Add('')
$lines.Add("- raw `"Parameter name:`" text in messages: $($leaksAfter.Count)")
foreach ($r in $leaksAfter) { $lines.Add("  - $($r.command) | $($r.view) [$($r.view_type)] | $($r.message -replace "`n", ' ')") }
$lines.Add("- AccessViolationException: $(@($a | Where-Object { "$($_.message) $($_.raw)" -match 'AccessViolation' }).Count)")
$lines.Add("- templates reported as `"not found`": $(@($a | Where-Object { $_.is_template -and $_.message -match 'not found' }).Count) (before: $(@($b | Where-Object { $_.is_template -and $_.message -match 'not found' }).Count))")
$lines.Add("- exit codes before: $((($b | Group-Object { $_.exit } | ForEach-Object { "$($_.Name)=$($_.Count)" }) -join ' ')); after: $((($a | Group-Object { $_.exit } | ForEach-Object { "$($_.Name)=$($_.Count)" }) -join ' '))")
$text = ($lines -join "`n") + "`n"
[System.IO.File]::WriteAllText($Out, $text, (New-Object System.Text.UTF8Encoding $false))
Write-Output "wrote $Out"
