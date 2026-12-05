#Requires -Version 7.0
<#
.SYNOPSIS
    Samples a running FloatingLyrics process and reports its memory and CPU.

.DESCRIPTION
    Every 5 seconds this samples WorkingSet64, PrivateMemorySize64, the private
    working set shown by Task Manager (Win32_PerfRawData_PerfProc_Process),
    the CPU time consumed since the previous sample and the handle count. When
    the run finishes it prints min/avg/max values and writes every sample to a
    CSV under the repository's artifacts directory.

    Memory acceptance gate: Task Manager private working set max <= 100MB.

.PARAMETER Minutes
    Sampling duration in minutes. Defaults to 10.

.PARAMETER ProcessName
    Process name without the .exe suffix. Defaults to FloatingLyrics.

.PARAMETER OutputPath
    Optional CSV path. Defaults to
    artifacts/memory-<process>-<timestamp>.csv in the repository root.
#>
[CmdletBinding()]
param(
    [ValidateRange(1, 120)]
    [int] $Minutes = 10,

    [ValidateNotNullOrEmpty()]
    [string] $ProcessName = 'FloatingLyrics',

    [string] $OutputPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$IntervalSeconds = 5
$samples = [System.Collections.Generic.List[object]]::new()

function Get-ProcessOrThrow {
    $process = Get-Process -Name $ProcessName -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($null -eq $process) {
        throw "Process '$ProcessName' is not running."
    }

    return $process
}

function Get-TaskManagerPrivateBytes {
    param([string] $Name)

    try {
        # The filter matches the exact instance name, so there is at most one
        # result; a second process would appear as "Name#1" and is ignored.
        $instance = Get-CimInstance Win32_PerfRawData_PerfProc_Process -Filter "Name='$Name'" -ErrorAction Stop |
            Select-Object -First 1
        if ($null -eq $instance) {
            return $null
        }

        return [long]$instance.WorkingSetPrivate
    }
    catch {
        Write-Warning "Could not read Task Manager private working set: $($_.Exception.Message)"
        return $null
    }
}

$process = Get-ProcessOrThrow
$startedAt = Get-Date
$deadline = $startedAt.AddMinutes($Minutes)
$lastCpuSeconds = $process.TotalProcessorTime.TotalSeconds
$lastSampleAt = Get-Date

Write-Host ("Sampling {0} (PID {1}) every {2}s for {3} minute(s)..." -f $process.ProcessName, $process.Id, $IntervalSeconds, $Minutes)

while ($true) {
    Start-Sleep -Seconds $IntervalSeconds

    $process = Get-Process -Id $process.Id -ErrorAction SilentlyContinue
    if ($null -eq $process) {
        Write-Warning "Process '$ProcessName' exited; stopping the measurement."
        break
    }

    $now = Get-Date
    $cpuSeconds = $process.TotalProcessorTime.TotalSeconds
    $elapsedSeconds = ($now - $lastSampleAt).TotalSeconds
    $cpuMsPerSecond = if ($elapsedSeconds -gt 0) {
        [Math]::Round(($cpuSeconds - $lastCpuSeconds) * 1000 / $elapsedSeconds, 1)
    }
    else {
        0
    }

    $sample = [pscustomobject]@{
        Timestamp                 = $now.ToString('yyyy-MM-dd HH:mm:ss')
        WorkingSet64Bytes         = [long]$process.WorkingSet64
        PrivateMemorySize64Bytes  = [long]$process.PrivateMemorySize64
        TaskManagerPrivateBytes   = Get-TaskManagerPrivateBytes -Name $ProcessName
        CpuMsPerSecond            = $cpuMsPerSecond
        HandleCount               = [int]$process.HandleCount
    }
    $samples.Add($sample)

    Write-Host ("{0}  WS {1,7:N1} MB  Private {2,7:N1} MB  TM private {3,7:N1} MB  CPU {4,6:N1} ms/s" -f
        $sample.Timestamp,
        ($sample.WorkingSet64Bytes / 1MB),
        ($sample.PrivateMemorySize64Bytes / 1MB),
        (($sample.TaskManagerPrivateBytes ?? 0) / 1MB),
        $sample.CpuMsPerSecond)

    $lastCpuSeconds = $cpuSeconds
    $lastSampleAt = $now

    if ($now -ge $deadline) {
        break
    }
}

if ($samples.Count -eq 0) {
    throw 'No samples were collected.'
}

if (-not $OutputPath) {
    $repositoryRoot = Split-Path -Parent $PSScriptRoot
    $outputDirectory = Join-Path $repositoryRoot 'artifacts'
    New-Item -ItemType Directory -Force -Path $outputDirectory | Out-Null
    $OutputPath = Join-Path $outputDirectory ("memory-{0}-{1}.csv" -f $ProcessName, $startedAt.ToString('yyyyMMdd-HHmmss'))
}

$samples | Export-Csv -Path $OutputPath -NoTypeInformation -Encoding utf8

function Get-Statistics {
    param([object[]] $Values, [string] $Label, [string] $Unit, [double] $Divisor)

    $numbers = @($Values | Where-Object { $null -ne $_ } | ForEach-Object { [double]$_ })
    if ($numbers.Count -eq 0) {
        Write-Host ("{0,-28} unavailable" -f $Label)
        return
    }

    $min = ($numbers | Measure-Object -Minimum).Minimum / $Divisor
    $max = ($numbers | Measure-Object -Maximum).Maximum / $Divisor
    $avg = ($numbers | Measure-Object -Average).Average / $Divisor

    Write-Host ("{0,-28} min {1,7:N1} {2}   avg {3,7:N1} {2}   max {4,7:N1} {2}" -f $Label, $min, $Unit, $avg, $max)
}

Write-Host ''
Write-Host ("Samples: {0}  ({1:HH:mm:ss} - {2:HH:mm:ss})" -f $samples.Count, $startedAt, (Get-Date))
Get-Statistics -Values $samples.WorkingSet64Bytes -Label 'WorkingSet64' -Unit 'MB' -Divisor 1MB
Get-Statistics -Values $samples.PrivateMemorySize64Bytes -Label 'PrivateMemorySize64' -Unit 'MB' -Divisor 1MB
Get-Statistics -Values $samples.TaskManagerPrivateBytes -Label 'Task Manager private WS' -Unit 'MB' -Divisor 1MB
Get-Statistics -Values $samples.CpuMsPerSecond -Label 'CPU' -Unit 'ms/s' -Divisor 1
Get-Statistics -Values $samples.HandleCount -Label 'HandleCount' -Unit 'handles' -Divisor 1

$tmMax = @($samples.TaskManagerPrivateBytes | Where-Object { $null -ne $_ } | ForEach-Object { [double]$_ }) |
    Measure-Object -Maximum
if ($null -ne $tmMax -and $tmMax.Count -gt 0) {
    $verdict = if ($tmMax.Maximum / 1MB -le 100) { 'PASS (<= 100MB)' } else { 'OVER BUDGET (> 100MB)' }
    Write-Host ("Gate: Task Manager private WS max {0:N1} MB  ->  {1}" -f ($tmMax.Maximum / 1MB), $verdict)
}

Write-Host ("CSV: {0}" -f $OutputPath)
