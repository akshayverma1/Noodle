# Test the working tree without opening Cities II. -Game adds one isolated
# launch only after every offline suite and the Smoke build have passed.
[CmdletBinding()]
param([switch]$Game, [switch]$Development, [switch]$Left)
$ErrorActionPreference = 'Stop'
if (($Development -or $Left) -and !$Game) {
    throw 'Development and Left require the explicit -Game switch.'
}

function Invoke-NoodleCheck([string]$Name, [string]$Program, [string[]]$Arguments) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    Write-Host "Running $Name..."
    & $Program @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Name failed with exit code $LASTEXITCODE." }
    Write-Host ('PASS {0} ({1:N1} s)' -f $Name, $timer.Elapsed.TotalSeconds)
}

Push-Location -LiteralPath (Join-Path $PSScriptRoot '..')
try {
    $batch = [Diagnostics.Stopwatch]::StartNew()
    $failures = @()
    $checks = [ordered]@{
        'Reference' = @('node', 'tests/prototype/run.cjs')
        'Brand artwork' = @('node', 'tests/ui/test-artwork.mjs')
        'Panel' = @('node', 'tests/ui/test-panel.mjs')
        'Geometry' = @('node', 'tools/check-junctions.mjs', 'tests/Noodle.AdapterTests/Data/Plains-0.6.routes',
            '--crossings', '--tapers', '--aligned', '--draw', '--designs', '--anarchy', '--legacy-forks', '--regressions')
        'Geometry07' = @('node', 'tools/check-junctions.mjs', 'tests/Noodle.AdapterTests/Data/Plains-0.7.routes',
            '--crossings', '--tapers', '--aligned', '--draw', '--designs', '--anarchy', '--refinements',
            '--legacy-forks', '--clearance=8.75', '--regressions')
        'Geometry08' = @('node', 'tools/check-junctions.mjs', 'tests/Noodle.AdapterTests/Data/Plains-0.8.routes',
            '--crossings', '--tapers', '--aligned', '--draw', '--designs', '--anarchy', '--refinements',
            '--legacy-forks', '--spirals', '--clearance=8.75', '--regressions')
        'Geometry09' = @('node', 'tools/check-junctions.mjs', 'tests/Noodle.AdapterTests/Data/Plains-0.9.routes',
            '--crossings', '--tapers', '--aligned', '--draw', '--designs', '--anarchy', '--refinements',
            '--spirals', '--clearance=8.75', '--regressions')
        'Core' = @('dotnet', 'run', '--project', 'tests/Noodle.Tests', '-c', 'Release')
        'Adapter' = @('dotnet', 'run', '--project', 'tests/Noodle.AdapterTests', '-c', 'Release')
    }
    # The optional local client has its own dependencies. Core and game
    # development still work on machines without an MCP installation.
    if (Test-Path -LiteralPath 'tools/mcp/node_modules/@modelcontextprotocol/sdk') {
        $checks['Planner'] = @('dotnet','build','tools/mcp/engine','-c','Release','-v:quiet')
        $checks['MCP'] = @('node', '--test', 'tools/mcp/mailbox.test.mjs', 'tools/mcp/planning.test.mjs',
            'tools/mcp/design.test.mjs', 'tools/mcp/lanes.test.mjs', 'tools/mcp/corridor.test.mjs', 'tools/mcp/supports.test.mjs')
    }
    foreach ($name in $checks.Keys) {
        $command = $checks[$name]
        try { Invoke-NoodleCheck $name $command[0] $command[1..($command.Length - 1)] }
        catch {
            $failures += $name
            Write-Warning $_.Exception.Message
        }
    }
    if ($failures.Count) { throw "Failed offline checks: $($failures -join ', '). Game launch skipped." }
    Write-Host ('PASS all {0} offline suites ({1:N1} s). No game launch.' -f $checks.Count,$batch.Elapsed.TotalSeconds)
    if (!$Game) { return }

    # Keep the practice tour, ramp and both sets of network builds on
    # one map with a single in-process save/reload check.
    Invoke-NoodleCheck 'Smoke build' 'dotnet' @('build', 'src/Noodle.Mod', '-c', 'Smoke', '-v:quiet')
    $options = @{
        Branch = $true
        Tour = $true
        Works = $true
        Finite = $true
        RoundTrip = $true
        Development = $Development
        Left = $Left
        Eased = $Left
    }
    & (Join-Path $PSScriptRoot 'Start-Smoke.ps1') @options
    Write-Host ('PASS offline and single-launch game checks ({0:N1} s)' -f $batch.Elapsed.TotalSeconds)
}
finally { Pop-Location }
