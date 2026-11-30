<#
.SYNOPSIS
    Injects the DHLib bridge into the running game.
.EXAMPLE
    .\inject.ps1              # inject the debug DLL
.EXAMPLE
    .\inject.ps1 -Reload      # unload the loaded bridge first, then inject
.EXAMPLE
    .\inject.ps1 -Release     # inject the release DLL
#>
param(
    [switch]$Release,
    [switch]$Reload
)

$ErrorActionPreference = 'Stop'

function Stop-WithMessage([string]$Message) {
    Write-Host $Message -ForegroundColor Red
    exit 1
}

function Test-Bridge {
    [bool]([IO.Directory]::GetFiles('\\.\pipe\') -like '*\DishonoredBridge')
}

$library = Join-Path $PSScriptRoot 'DHLib'
$build = Join-Path $library 'native\build'
$injector = Join-Path $build 'injector.exe'
$dllName = if ($Release) { 'DishonoredBridge.dll' } else { 'DishonoredBridge.Debug.dll' }
$dll = Join-Path $build $dllName

foreach ($file in $injector, $dll) {
    if (-not (Test-Path -LiteralPath $file)) { Stop-WithMessage "Missing $file. Run DHLib\native\build.bat first." }
}
if (-not (Get-Process -Name Dishonored -ErrorAction SilentlyContinue)) { Stop-WithMessage 'Dishonored is not running.' }

if (Test-Bridge) {
    if (-not $Reload) { Stop-WithMessage 'A bridge is already loaded. Use -Reload to replace it.' }

    $dhmod = Join-Path $library 'Dishonored.Tool\bin\Release\net10.0\dhmod.exe'
    if (-not (Test-Path -LiteralPath $dhmod)) { Stop-WithMessage "Missing $dhmod. Run: dotnet build DHLib\DHLib.slnx -c Release" }

    & $dhmod raw system.unload
    if ($LASTEXITCODE -ne 0) { Stop-WithMessage 'Unloading the bridge failed.' }

    for ($i = 0; $i -lt 20 -and (Test-Bridge); $i++) { Start-Sleep -Milliseconds 500 }
    if (Test-Bridge) { Stop-WithMessage 'The old bridge did not unload.' }
    Start-Sleep -Seconds 2  # the DLL leaves the game shortly after the pipe closes
}

& $injector $dll
exit $LASTEXITCODE
