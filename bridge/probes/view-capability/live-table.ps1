<#
.SYNOPSIS
    Drives every view-taking bridge command against every fixture view on one
    disposable Revit instance and records exit code, status, message and the
    view rejection fields as JSON, so the bridge before and after the generated
    guard can be compared cell by cell.

.EXAMPLE
    pwsh -File live-table.ps1 -TargetPid 79840 -Out dist\verify-bridge-evidence\viewcap\before.json
#>
param(
    [Parameter(Mandatory = $true)][int]$TargetPid,
    [Parameter(Mandatory = $true)][string]$Out
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path
$cli = Join-Path $repo 'client\skills\revit-cli\revit-cli.exe'
$exportDir = Join-Path $env:TEMP 'viewcap-live'
New-Item -ItemType Directory -Force -Path $exportDir | Out-Null

function Invoke-Raw([string]$Path) {
    $raw = & $cli --pid $TargetPid execute_raw --file $Path 2>&1 | Out-String
    $json = ($raw -split "`r?`n" | Where-Object { $_ -notmatch '^\s*(Progress:|task_id:)' }) -join "`n"
    $response = $null
    try { $response = $json | ConvertFrom-Json } catch { }
    [pscustomobject]@{ Exit = $LASTEXITCODE; Response = $response; Raw = $raw }
}

$fixture = Invoke-Raw (Join-Path $PSScriptRoot 'fixture.cs')
if ($fixture.Exit -ne 0 -or $fixture.Response.status -ne 'success') { Write-Error "fixture failed: $($fixture.Raw)"; exit 1 }
$ids = (Invoke-Raw (Join-Path $PSScriptRoot 'live-ids.cs')).Response.data.result | ConvertFrom-Json

function Invoke-Cli([string]$Label, [string[]]$Arguments) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $raw = & $cli --pid $TargetPid @Arguments 2>&1 | Out-String
    $exit = $LASTEXITCODE
    $lines = $raw -split "`r?`n"
    $json = ($lines | Where-Object { $_ -notmatch '^\s*(Progress:|task_id:)' -and $_ -notmatch '^View rejected' }) -join "`n"
    $response = $null
    try { $response = $json | ConvertFrom-Json } catch { }
    [ordered]@{
        command         = $Label
        exit            = $exit
        status          = $response.status
        message         = $response.message
        rejection_kind  = $response.rejection_kind
        rejection_line  = ($lines | Where-Object { $_ -match '^View rejected' }) -join ' '
        ms              = [int]$sw.Elapsed.TotalMilliseconds
        raw             = $(if ($response) { $null } else { $raw.Trim() })
    }
}

$wall = $ids.wall
$grids = $ids.grids -join ','
$symbol = $ids.symbol
$restoreView = if ($ids.active) { $ids.active } else { $ids.drafting }

$commands = [ordered]@{
    'create_text_note'         = { param($v) @('create_text_note', '--view_id', $v.id, '--text', 'VIEWCAP', '--x', '1000', '--y', '1000', '--dry-run') }
    'create_detail_lines'      = { param($v) @('create_detail_lines', '--view_id', $v.id, '--points', '0,0,0,1000,0,0', '--dry-run') }
    'create_filled_region'     = { param($v) @('raw', '-j', ('{"command":"create_filled_region","parameters":{"view_id":' + $v.id + ',"loops":[[[0,0,0],[1000,0,0],[1000,1000,0],[0,1000,0]]]},"dry_run":true}')) }
    'create_dimensions'        = { param($v) @('create_dimensions', '--view_id', $v.id, '--element_ids', $grids, '--dry-run') }
    'create_spot_elevation'    = { param($v) @('create_spot_elevation', '--view_id', $v.id, '--element_id', $wall, '--dry-run') }
    'create_spot_coordinate'   = { param($v) @('create_spot_coordinate', '--view_id', $v.id, '--element_id', $wall, '--dry-run') }
    'tag_rooms'                = { param($v) @('tag_rooms', '--view_id', $v.id, '--dry-run') }
    'get_element_boxes'        = { param($v) @('get_element_boxes', '--element_ids', $wall, '--view_id', $v.id) }
    'get_symbol_instances'     = { param($v) @('get_symbol_instances', '--symbol_id', $symbol, '--view_id', $v.id) }
    'duplicate_view'           = { param($v) @('duplicate_view', '--view_id', $v.id, '--dry-run') }
    'export_view'              = { param($v) @('export_view', '--view_name', $v.name, '--output_path', (Join-Path $exportDir 'view.png'), '--dpi', '72') }
    'export_element_snapshot'  = { param($v) @('raw', '-j', ('{"command":"export_element_snapshot","parameters":{"element_ids":[' + $wall + '],"view_id":' + $v.id + ',"output_path":"' + ((Join-Path $exportDir 'snapshot.png') -replace '\\', '\\\\') + '","dpi":"72"}}')) }
    'set_active_view'          = { param($v) @('set_active_view', '--view_id', $v.id) }
    'isolate_elements'         = { param($v) @('isolate_elements', '--view_id', $v.id, '--element_ids', $wall, '--dry-run') }
    'hide_elements'            = { param($v) @('hide_elements', '--view_id', $v.id, '--element_ids', $wall, '--dry-run') }
    'clear_temporary_isolate'  = { param($v) @('clear_temporary_isolate', '--view_id', $v.id) }
}

$rows = New-Object System.Collections.ArrayList
foreach ($v in $ids.views) {
    foreach ($name in $commands.Keys) {
        $row = Invoke-Cli $name (& $commands[$name] $v)
        $row['view'] = $v.name
        $row['view_type'] = $v.type
        $row['is_template'] = $v.is_template
        [void]$rows.Add($row)
        if ($name -eq 'set_active_view' -or $name -eq 'export_element_snapshot') {
            $restore = Invoke-Cli 'restore_active_view' @('set_active_view', '--view_id', $restoreView)
            $row['restore_exit'] = $restore.exit
        }
    }
    $zoomTarget = Invoke-Cli 'set_active_view' @('set_active_view', '--view_id', $v.id)
    if ($zoomTarget.exit -eq 0) {
        $zoom = Invoke-Cli 'zoom_to_fit' @('zoom_to_fit')
    }
    else {
        $zoom = [ordered]@{ command = 'zoom_to_fit'; exit = $null; status = 'unreachable'; message = $zoomTarget.message; rejection_kind = $null; rejection_line = ''; ms = 0; raw = $null }
    }
    $zoom['view'] = $v.name
    $zoom['view_type'] = $v.type
    $zoom['is_template'] = $v.is_template
    [void]$rows.Add($zoom)
    $null = Invoke-Cli 'restore_active_view' @('set_active_view', '--view_id', $restoreView)
    Write-Output ("{0,-40} {1}" -f $v.name, ((@($rows | Where-Object { $_.view -eq $v.name }) | Group-Object { $_.exit } | ForEach-Object { "exit$($_.Name)=$($_.Count)" }) -join ' '))
}

$report = [ordered]@{
    schema_version = 1
    generated_by   = 'bridge/probes/view-capability/live-table.ps1'
    revit_pid      = $TargetPid
    recorded_at    = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    rows           = $rows
}
$dir = Split-Path -Parent $Out
if ($dir) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
$text = (($report | ConvertTo-Json -Depth 6) -replace "`r`n", "`n") + "`n"
[System.IO.File]::WriteAllText($Out, $text, (New-Object System.Text.UTF8Encoding $false))
Write-Output ("wrote {0} rows to {1}" -f $rows.Count, $Out)
