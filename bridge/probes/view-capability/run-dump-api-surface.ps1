<#
.SYNOPSIS
    Runs dump-api-surface.cs inside a disposable Revit through execute_raw,
    maps every view-taking member to the bridge handlers that call it, and
    writes a deterministic api-surface-<Year>.json next to this script.

.EXAMPLE
    pwsh -File run-dump-api-surface.ps1 -TargetPid 57272 -Year 2019
#>
param(
    [Parameter(Mandatory = $true)][int]$TargetPid,
    [Parameter(Mandatory = $true)][int]$Year
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path
$cli = Join-Path $repo 'client\skills\revit-cli\revit-cli.exe'
$handlers = Join-Path $repo 'bridge\RevitCliBridge\CliBridge\Handlers'

$raw = & $cli --pid $TargetPid execute_raw --file (Join-Path $PSScriptRoot 'dump-api-surface.cs') 2>&1 | Out-String
$exit = $LASTEXITCODE
$json = ($raw -split "`r?`n" | Where-Object { $_ -notmatch '^\s*(Progress:|task_id:)' }) -join "`n"
$response = $json | ConvertFrom-Json
if ($exit -ne 0 -or $response.status -ne 'success') {
    Write-Error "execute_raw failed (exit $exit): $($response.message)"
    exit 1
}

$index = $response.data.result | ConvertFrom-Json

$commandByFile = @{}
$callSites = @{}
foreach ($file in Get-ChildItem $handlers -Recurse -Filter *.cs) {
    $text = Get-Content $file.FullName -Raw
    $m = [regex]::Match($text, 'CommandName\s*=>\s*"([a-z0-9_]+)"')
    if (-not $m.Success) { continue }
    $commandByFile[$file.FullName] = $m.Groups[1].Value
    $callSites[$file.FullName] = $text
}

foreach ($member in $index.members) {
    $name = $member.member
    $short = ($member.type -split '\.')[-1]
    if ($name.StartsWith('set_')) {
        $mapping = 'property-assignment'
        $pattern = '\.' + [regex]::Escape($name.Substring(4)) + '\s*=[^=]'
    } elseif ($member.static) {
        $mapping = 'static-qualified'
        $pattern = '\b' + [regex]::Escape($short) + '\.' + [regex]::Escape($name) + '\s*\('
    } elseif ($member.type -eq 'Autodesk.Revit.Creation.Document' -or $short -eq 'ItemFactoryBase') {
        $mapping = 'create-factory'
        $pattern = '\.Create\.' + [regex]::Escape($name) + '\s*\('
    } elseif ($member.type -eq 'Autodesk.Revit.DB.Document') {
        $mapping = 'doc-instance'
        $pattern = '\b\w*[dD]oc\w*\.' + [regex]::Escape($name) + '\s*\('
    } else {
        $mapping = 'unqualified'
        $pattern = '\.' + [regex]::Escape($name) + '\s*\('
    }
    $rx = New-Object regex $pattern
    $member | Add-Member -NotePropertyName mapping -NotePropertyValue $mapping
    $member | Add-Member -NotePropertyName commands -NotePropertyValue @(
        $callSites.Keys | Sort-Object | Where-Object { $rx.IsMatch($callSites[$_]) } | ForEach-Object { $commandByFile[$_] }
    )
}

$out = [ordered]@{
    schema_version = 1
    revit_year     = $Year
    revit_version  = $index.revit_version
    revit_build    = $index.revit_build
    assembly       = $index.assembly
    assembly_ui    = $index.assembly_ui
    count          = $index.count
    members        = @($index.members)
}
$path = Join-Path $PSScriptRoot ("api-surface-{0}.json" -f $Year)
$text = (($out | ConvertTo-Json -Depth 8) -replace "`r`n", "`n") + "`n"
[System.IO.File]::WriteAllText($path, $text, (New-Object System.Text.UTF8Encoding $false))
Write-Output ("wrote {0} members ({1} mapped to commands) to {2}" -f $out.count, @($out.members | Where-Object { $_.commands.Count -gt 0 }).Count, $path)
