<#
.SYNOPSIS
    Runs the opt-in ArdaNova <-> AZOA golden-path e2e against a local AZOA node.

.DESCRIPTION
    Drives tests/ArdaNova.Application.Tests/E2E/AzoaGoldenPathE2ETests.cs. Without AZOA_E2E=1 that
    test reports as SKIPPED in a plain `dotnet test`; this script sets AZOA_E2E=1 and the key
    variables, runs `dotnet test --filter Category=E2E`, and stops only a node it started.

    The test provisions a custodial account (PUT /api/tenant/custodial-accounts/{subject}, custody
    key) and allocates with IssueUnits (value key) twice under one Idempotency-Key. Both keys are
    tenant keys issued by the node operator; this script does not mint them.

    ASCII-only so Windows PowerShell 5.1 parses it.

.PARAMETER ValueApiKey
    Value-scoped key (nft:mint, token:create:sign). Falls back to $env:AZOA_E2E_API_KEY.

.PARAMETER CustodyApiKey
    Custody-scoped key (tenant:provision, wallet:manage, kyc:read, kyc:submit). Falls back to
    $env:AZOA_E2E_CUSTODY_API_KEY.

.PARAMETER AssetId
    Reserve asset that IssueUnits draws from. Falls back to $env:AZOA_E2E_ASSET_ID.

.PARAMETER Partition
    Reserve partition name. Falls back to $env:AZOA_E2E_PARTITION, then "rewards".

.PARAMETER AzoaProjectPath
    AZOA.WebAPI.csproj to start when nothing answers at the node URL.

.PARAMETER NoStartAzoa
    Never start a node; fail if none answers.

.PARAMETER SolutionPath
    ardanova.sln. Defaults to the solution next to this script's checkout.

.EXAMPLE
    $env:AZOA_E2E_API_KEY = "..."; $env:AZOA_E2E_CUSTODY_API_KEY = "..."; $env:AZOA_E2E_ASSET_ID = "..."
    pwsh ./run-azoa-e2e.ps1 -NoStartAzoa
#>
[CmdletBinding()]
param(
    [string]$AzoaProjectPath = "C:\Users\atooz\Programming\Projects\oasis-sleek\AZOA.WebAPI.csproj",
    [string]$SolutionPath    = (Join-Path $PSScriptRoot "..\..\ardanova.sln"),
    [switch]$NoStartAzoa,
    [string]$ValueApiKey,
    [string]$CustodyApiKey,
    [string]$AssetId,
    [string]$Partition
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

$BaseUrl = if ($env:AZOA_E2E_BASE_URL) { $env:AZOA_E2E_BASE_URL } else { "http://localhost:5000" }
$startedAzoa = $false
$azoaProc = $null

function Write-Step($msg) { Write-Host "==> $msg" -ForegroundColor Cyan }

function Test-NodeReachable {
    # Any HTTP answer (even 404/401) means the process is up.
    try {
        Invoke-WebRequest -Uri "$BaseUrl/" -Method Head -TimeoutSec 3 -UseBasicParsing | Out-Null
        return $true
    } catch [System.Net.WebException] {
        return ($null -ne $_.Exception.Response)
    } catch {
        return $false
    }
}

function Resolve-Setting([string]$explicit, [string]$envName, [string]$default) {
    if (-not [string]::IsNullOrWhiteSpace($explicit)) { return $explicit }
    $fromEnv = [Environment]::GetEnvironmentVariable($envName)
    if (-not [string]::IsNullOrWhiteSpace($fromEnv)) { return $fromEnv }
    return $default
}

try {
    $value   = Resolve-Setting $ValueApiKey   "AZOA_E2E_API_KEY"         ""
    $custody = Resolve-Setting $CustodyApiKey "AZOA_E2E_CUSTODY_API_KEY" ""
    $asset   = Resolve-Setting $AssetId       "AZOA_E2E_ASSET_ID"        ""
    $part    = Resolve-Setting $Partition     "AZOA_E2E_PARTITION"       "rewards"
    $missing = @()
    if (-not $value)   { $missing += "ValueApiKey / AZOA_E2E_API_KEY" }
    if (-not $custody) { $missing += "CustodyApiKey / AZOA_E2E_CUSTODY_API_KEY" }
    if (-not $asset)   { $missing += "AssetId / AZOA_E2E_ASSET_ID" }
    if ($missing.Count -gt 0) { throw "Missing: $($missing -join '; '). See tests/E2E/README.md." }

    if (Test-NodeReachable) {
        Write-Step "AZOA already answering at $BaseUrl; not starting another."
    }
    elseif ($NoStartAzoa) {
        throw "AZOA is not reachable at $BaseUrl and -NoStartAzoa was set."
    }
    else {
        if (-not (Test-Path $AzoaProjectPath)) { throw "AZOA project not found at '$AzoaProjectPath'. Pass -AzoaProjectPath." }
        Write-Step "Starting AZOA (Development). It needs SurrealDB at http://127.0.0.1:8000."
        $prevEnv = $env:ASPNETCORE_ENVIRONMENT
        $env:ASPNETCORE_ENVIRONMENT = "Development"
        try {
            $azoaProc = Start-Process -FilePath "dotnet" `
                -ArgumentList @("run", "--project", "`"$AzoaProjectPath`"", "--launch-profile", "http") `
                -PassThru -WindowStyle Minimized
        }
        finally { $env:ASPNETCORE_ENVIRONMENT = $prevEnv }
        $startedAzoa = $true

        $deadline = (Get-Date).AddSeconds(90)
        while (-not (Test-NodeReachable)) {
            if ((Get-Date) -gt $deadline) { throw "AZOA did not become reachable within 90s." }
            Start-Sleep -Seconds 2
        }
    }

    $env:AZOA_E2E = "1"
    $env:AZOA_E2E_API_KEY = $value
    $env:AZOA_E2E_CUSTODY_API_KEY = $custody
    $env:AZOA_E2E_ASSET_ID = $asset
    $env:AZOA_E2E_PARTITION = $part

    Write-Step "dotnet test `"$SolutionPath`" --filter Category=E2E"
    dotnet test "$SolutionPath" --filter "Category=E2E" --logger "console;verbosity=detailed"
    $testExit = $LASTEXITCODE
    Write-Step "dotnet test exit code: $testExit"
    exit $testExit
}
finally {
    # Tear down only what this script started.
    if ($startedAzoa -and $null -ne $azoaProc) {
        Stop-Process -Id $azoaProc.Id -Force -ErrorAction SilentlyContinue
        Get-CimInstance Win32_Process -Filter "ParentProcessId=$($azoaProc.Id)" -ErrorAction SilentlyContinue |
            ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
    }
}
