<#
.SYNOPSIS
    Print the thread stacks in the loopback stall dumps the selftest host took (issue #1718).

.DESCRIPTION
    When REACTOR_SELFTEST_DIAG_DIR is set, the selftest host (SelfTest/LoopbackHttp.cs,
    StallDump) takes one heap dump of itself if its loopback warm-up has been running for
    more than 10 s. This script prints what the stalled threads were doing: managed stacks
    through dotnet-dump, native stacks through cdb when the runner has it.

    The dumps never leave the runner. Process memory published as an artifact can carry
    whatever the process held, so, as with the packaged host's crash dumps in ci.yml, only
    the text report is printed.

    Diagnostic only: always exits 0, so it can't change a job's result.

.EXAMPLE
    pwsh tests/Reactor.AppTests.Host/Show-LoopbackStallDumps.ps1 -DumpDir $env:RUNNER_TEMP/loopback-stall-dumps
#>
[CmdletBinding()]
param([Parameter(Mandatory)][string]$DumpDir)

$ErrorActionPreference = 'Continue'

$dumps = @(Get-ChildItem -LiteralPath $DumpDir -Filter *.dmp -ErrorAction SilentlyContinue)
if ($dumps.Count -eq 0) {
    Write-Host 'The selftest host took no loopback stall dump.'
    exit 0
}

Write-Host "::warning title=Loopback stall (issue #1718)::The selftest host took $($dumps.Count) stall dump(s); their stacks are printed below."

$dotnetDump = Get-Command dotnet-dump -ErrorAction SilentlyContinue
if (-not $dotnetDump) {
    # Pinned, as release.yml pins its tools: this runs against a dump of process memory.
    dotnet tool install --global dotnet-dump --version 10.0.750501 2>&1 | Write-Host
    $toolDir = Join-Path $HOME '.dotnet/tools'
    $dotnetDump = Get-Command (Join-Path $toolDir 'dotnet-dump') -ErrorAction SilentlyContinue
}

$cdb = @("${env:ProgramFiles(x86)}\Windows Kits\10\Debuggers\x64\cdb.exe",
         "$env:ProgramFiles\Windows Kits\10\Debuggers\x64\cdb.exe") |
    Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1

foreach ($dump in $dumps) {
    Write-Host "::group::Managed stacks in $($dump.Name)"
    if ($dotnetDump) {
        & $dotnetDump.Source analyze $dump.FullName -c 'clrthreads' -c 'clrstack -all' -c 'exit' 2>&1 | Write-Host
    } else {
        Write-Host 'dotnet-dump is unavailable; no managed stacks.'
    }
    Write-Host '::endgroup::'

    Write-Host "::group::Native stacks in $($dump.Name)"
    if ($cdb) {
        $symbols = Join-Path ([IO.Path]::GetTempPath()) 'symbols'
        $env:_NT_SYMBOL_PATH = "srv*$symbols*https://msdl.microsoft.com/download/symbols"
        & $cdb -z $dump.FullName -c '~*kn 48; q' 2>&1 | Write-Host
    } else {
        Write-Host 'cdb.exe is not installed on this runner; no native stacks.'
    }
    Write-Host '::endgroup::'
}
exit 0
