#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$DesktopZip,
    [switch]$Offline,
    [switch]$Check
)
$ErrorActionPreference = "Stop"
$zip = (Get-Item -LiteralPath $DesktopZip).FullName
$project = Join-Path $PSScriptRoot "Native\Desktop\ChipLab.csproj"
$restore = Join-Path $PSScriptRoot "verification\release-prep\restore_runtime.py"
py -3 -B -X utf8 $restore $zip
if ($LASTEXITCODE -ne 0) { throw "Runtime data verification failed." }
$options = @()
if ($Offline) {
    $cache = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $HOME ".nuget\packages" }
    $options = @("--source", $cache)
}
dotnet restore $project -r win-x64 -p:SelfContained=true @options
if ($LASTEXITCODE -ne 0) { throw "SDK restore failed." }
dotnet build $project -c Release -r win-x64 --self-contained true --no-restore -p:PublishTrimmed=false -p:PublishSingleFile=false -p:DebugType=embedded -p:DebugSymbols=false -v quiet
if ($LASTEXITCODE -ne 0) { throw "Build failed." }
$exe = Join-Path $PSScriptRoot "Native\Desktop\bin\Release\net10.0-windows\win-x64\ChipLab.exe"
if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) { throw "Missing build output." }
Write-Host "Built $exe"
if ($Check) {
    $target = Join-Path $PSScriptRoot ("local-checks\operands-" + (Get-Date -Format yyyyMMdd-HHmmss-fff))
    if (Test-Path -LiteralPath $target) { throw "A check folder already exists." }
    $task = Start-Process -FilePath $exe -WorkingDirectory (Split-Path -LiteralPath $exe) -ArgumentList ('--capture-map "' + $target + '" operands paper narrow') -WindowStyle Hidden -PassThru
    while (-not $task.WaitForExit(15000)) { Write-Verbose "Checking the rebuilt application." }
    if ($task.ExitCode -ne 0) { throw "UI check failed. Inspect $target" }
    $log = Get-Content -LiteralPath (Join-Path $target "interaction.txt") -Encoding UTF8
    $passed = @($log -match '^PASS  ').Count
    if (($log -match '^FAIL') -or $passed -lt 50 -or -not (Test-Path -LiteralPath (Join-Path $target 'operands.json'))) { throw "Incomplete UI checks." }
    Write-Host "PASS $passed UI checks in $target"
}
