param([string]$Configuration = 'Debug')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
& dotnet build (Join-Path $root 'src/TermFold.Desktop/TermFold.Desktop.csproj') -c $Configuration -p:VerifyUi=true -v minimal
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
$evidence = Join-Path $root ('artifacts/ui-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
New-Item -ItemType Directory -Force $evidence | Out-Null
$previousData = $env:GROUPWORKBENCH_DATA
$previousTermFoldData = $env:TERMFOLD_DATA
try {
    $env:TERMFOLD_DATA = $evidence
    $env:GROUPWORKBENCH_DATA = $evidence
    $exe = Join-Path $root "src/TermFold.Desktop/bin/$Configuration/net10.0/TermFold.exe"
    $process = Start-Process -FilePath $exe -ArgumentList '--verify-ui' -WorkingDirectory $root -PassThru
    if (-not $process.WaitForExit(90000)) { $process.Kill(); throw 'UI verification timed out. Inspect logs in the evidence folder.' }
    $resultPath = Join-Path $evidence 'verification/ui-result.json'
    if (-not (Test-Path $resultPath)) { throw "No verification result. Inspect $evidence/logs." }
    $result = Get-Content -Raw $resultPath | ConvertFrom-Json
    $result | ConvertTo-Json -Depth 10
    if (-not $result.Passed) { throw 'UI verification failed.' }
    Write-Host "Evidence: $evidence"
} finally { $env:GROUPWORKBENCH_DATA = $previousData; $env:TERMFOLD_DATA = $previousTermFoldData }
