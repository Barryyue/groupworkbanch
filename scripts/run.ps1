param([switch]$Release)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$config = if ($Release) { 'Release' } else { 'Debug' }
$project = Join-Path $root 'src/Workbench.Desktop/Workbench.Desktop.csproj'
& dotnet build $project -c $config -v minimal
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
$exe = Join-Path $root "src/Workbench.Desktop/bin/$config/net10.0/GroupWorkbench.exe"
Start-Process -FilePath $exe -WorkingDirectory $root
