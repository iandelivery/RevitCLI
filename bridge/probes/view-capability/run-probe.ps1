<#
.SYNOPSIS
    Builds the view capability matrix for one disposable Revit instance: runs
    fixture.cs, then probe.cs once per operation (crash-class operations last),
    and writes view-capability-<version>.json with LF line endings and no
    timestamps so two runs can be compared byte for byte.

.EXAMPLE
    pwsh -File run-probe.ps1 -TargetPid 57272
#>
param(
    [Parameter(Mandatory = $true)][int]$TargetPid,
    [string]$OutDir = $PSScriptRoot,
    [switch]$SkipFixture
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path
$cli = Join-Path $repo 'client\skills\revit-cli\revit-cli.exe'
$exportDir = Join-Path $env:TEMP 'viewcap-export'

$ops = @(
    'TextNote.Create', 'TextNote.AddLeader', 'NewDetailCurve', 'FilledRegion.Create', 'NewDimension', 'NewRoomTag', 'IndependentTag.Create',
    'Viewport.Create', 'get_BoundingBox', 'FilteredElementCollector(viewId)', 'View.Duplicate',
    'ActiveView.set', 'ZoomToFit', 'ExportImage', 'IsolateElementsTemporary', 'HideElements', 'ClearTemporaryHideIsolate',
    'NewSpotCoordinate', 'NewSpotElevation'
)

function Invoke-Raw([string]$Path) {
    $raw = & $cli --pid $TargetPid execute_raw --file $Path 2>&1 | Out-String
    $exit = $LASTEXITCODE
    $json = ($raw -split "`r?`n" | Where-Object { $_ -notmatch '^\s*(Progress:|task_id:)' }) -join "`n"
    $response = $null
    try { $response = $json | ConvertFrom-Json } catch { }
    [pscustomobject]@{ Exit = $exit; Response = $response; Raw = $raw }
}

$fixture = $null
if (-not $SkipFixture) {
    $r = Invoke-Raw (Join-Path $PSScriptRoot 'fixture.cs')
    if ($r.Exit -ne 0 -or $r.Response.status -ne 'success') { Write-Error "fixture failed (exit $($r.Exit)): $($r.Response.message) $($r.Raw)"; exit 1 }
    $fixture = $r.Response.data.result | ConvertFrom-Json
}
else {
    $fixture = [pscustomobject]@{ revit_version = $null; revit_build = $null; template = $null; fixture = @() }
}

if (Test-Path $exportDir) { Remove-Item $exportDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $exportDir | Out-Null

$cells = New-Object System.Collections.ArrayList
$dead = $false
foreach ($op in $ops) {
    $code = (Get-Content (Join-Path $PSScriptRoot 'probe.cs') -Raw)
    $code = $code.Replace('__OP__', '"' + $op + '"').Replace('__EXPORT_DIR__', '"' + ($exportDir -replace '\\', '\\\\') + '"')
    $tmp = Join-Path $env:TEMP ('viewcap-probe-' + ($op -replace '[^A-Za-z0-9]', '_') + '.cs')
    [System.IO.File]::WriteAllText($tmp, $code, (New-Object System.Text.UTF8Encoding $false))
    $r = Invoke-Raw $tmp
    $alive = [bool](Get-Process -Id $TargetPid -ErrorAction SilentlyContinue)
    if ($r.Exit -ne 0 -or $r.Response.status -ne 'success') {
        [void]$cells.Add([ordered]@{ op = $op; view_type = '*'; view_name = '*'; outcome = $(if ($alive) { 'harness_error' } else { 'process_died' }); message = ("exit {0}: {1}" -f $r.Exit, $r.Response.message) })
        if (-not $alive) { $dead = $true; break }
        continue
    }
    $result = $r.Response.data.result | ConvertFrom-Json
    foreach ($c in $result.cells) { [void]$cells.Add($c) }
    if ($result.dialogs.Count -gt 0) { [void]$cells.Add([ordered]@{ op = $op; view_type = '*'; view_name = '*'; outcome = 'dialog'; message = ($result.dialogs -join ' | ') }) }
    Write-Output ("{0,-34} {1,2} cells  {2}" -f $op, @($result.cells).Count, ((@($result.cells) | Group-Object outcome | ForEach-Object { "$($_.Name)=$($_.Count)" }) -join ' '))
}

$sorted = @($cells | Sort-Object op, view_type, view_name)
$matrix = [ordered]@{
    schema_version = 2
    generated_by   = 'bridge/probes/view-capability/run-probe.ps1'
    revit_version  = $fixture.revit_version
    revit_build    = $fixture.revit_build
    view_types     = $(if ($fixture.view_types) { @($fixture.view_types) } else { @() })
    fixture        = @($fixture.fixture)
    template       = $fixture.template
    templates      = $(if ($fixture.templates) { @($fixture.templates) } else { @() })
    cells          = $sorted
}
$name = if ($fixture.revit_version) { $fixture.revit_version } else { 'unknown' }
$path = Join-Path $OutDir ("view-capability-{0}.json" -f $name)
$text = (($matrix | ConvertTo-Json -Depth 8) -replace "`r`n", "`n") + "`n"
[System.IO.File]::WriteAllText($path, $text, (New-Object System.Text.UTF8Encoding $false))
Write-Output ("wrote {0} cells to {1}" -f $sorted.Count, $path)
if ($dead) { Write-Output "PROCESS DIED during $ops[-1]"; exit 2 }
