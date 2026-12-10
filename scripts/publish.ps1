param(
  [ValidateSet('win-x64','win-arm64','linux-x64','linux-arm64')][string]$Runtime = 'win-x64',
  [switch]$SelfContained,
  [switch]$Aot
)
$ErrorActionPreference = 'Stop'
if ($Aot) {
  $sdkVersion = [version]((& dotnet --version).Trim())
  if ($sdkVersion -lt [version]'10.0.403') { throw "NativeAOT needs the patched .NET SDK 10.0.403 or later; current SDK is $sdkVersion." }
}
$root = Split-Path $PSScriptRoot -Parent
$mode = if ($Aot) { 'aot' } elseif ($SelfContained) { 'self-contained' } else { 'framework-dependent' }
$output = Join-Path $root "artifacts/Workbench-$Runtime-$mode"
$selfContainedValue = $SelfContained.IsPresent -or $Aot.IsPresent
$publishArgs = @('publish', (Join-Path $root 'src/Workbench.Desktop/Workbench.Desktop.csproj'), '-c', 'Release', '-r', $Runtime, '--self-contained', $selfContainedValue.ToString().ToLowerInvariant(), '-o', $output, '-v', 'minimal')
if ($Aot) { $publishArgs += '-p:PublishAot=true' }
& dotnet @publishArgs
if ($LASTEXITCODE -ne 0) { throw "Desktop publish failed for $Runtime ($mode)." }
Copy-Item (Join-Path $root 'THIRD-PARTY-NOTICES.md') $output
New-Item -ItemType Directory -Force (Join-Path $output 'licenses') | Out-Null
Copy-Item (Join-Path $root 'third_party/AtomUI/LICENSE*') (Join-Path $output 'licenses')
Write-Host "Published: $output"
Write-Host "Run the package on the target OS; Linux NativeAOT must be published on Linux."
