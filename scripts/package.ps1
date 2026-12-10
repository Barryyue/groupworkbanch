param(
  [ValidateSet('win-x64','win-arm64','linux-x64','linux-arm64')][string]$Runtime,
  [string]$Version = '',
  [switch]$Aot,
  [switch]$SkipPublish,
  [string]$InnoCompiler = ''
)
$ErrorActionPreference = 'Stop'
if (-not $Version) { $Version = (& "$PSScriptRoot/get-version.ps1").Version }
if ($Version -notmatch '^\d+\.\d+\.\d+(-preview\.\d+)?$') { throw 'Invalid package version.' }
$root = Split-Path $PSScriptRoot -Parent
if (-not $SkipPublish) { & "$PSScriptRoot/publish.ps1" -Runtime $Runtime -SelfContained -Aot:$Aot -Version $Version }
$mode = if ($Aot) { 'aot' } else { 'self-contained' }
$publish = Join-Path $root "artifacts/TermFold-$Runtime-$mode"
$exe = if ($Runtime.StartsWith('win-')) { 'TermFold.exe' } else { 'TermFold' }
$hostExe = if ($Runtime.StartsWith('win-')) { 'Workbench.SessionHost.exe' } else { 'Workbench.SessionHost' }
foreach ($required in @($exe, "host/$hostExe", 'THIRD-PARTY-NOTICES.md', 'licenses/AtomUI-LICENSE.txt')) {
  if (-not (Test-Path (Join-Path $publish $required))) { throw "Missing publish artifact: $required" }
}
$dist = Join-Path $root "artifacts/releases/$Version/packages"
New-Item -ItemType Directory -Force $dist | Out-Null
if ($Runtime.StartsWith('win-')) {
  if (-not $IsWindows) { throw 'Build Windows installers on Windows.' }
  $iscc = Get-Command ISCC.exe -ErrorAction SilentlyContinue
  $compiler = if ($InnoCompiler) { $InnoCompiler } elseif ($iscc) { $iscc.Source } else { "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" }
  if (-not (Test-Path $compiler)) { throw 'Install Inno Setup 6 or put ISCC.exe on PATH.' }
  & $compiler "/DAppVersion=$Version" "/DPublishDir=$publish" "/DOutputDir=$dist" "/DRuntime=$Runtime" "$PSScriptRoot/installer.iss"
  if ($LASTEXITCODE -ne 0) { throw 'Inno Setup failed.' }
} else {
  if (-not $IsLinux) { throw 'Build Linux packages on Linux.' }
  $arch = if ($Runtime.EndsWith('arm64')) { 'arm64' } else { 'amd64' }
  $debVersion = $Version.Replace('-preview.', '~preview.')
  # Stage on the Linux filesystem; Windows-mounted workspaces may expose fixed 0777 modes.
  $stage = Join-Path ([IO.Path]::GetTempPath()) ("termfold-deb-" + [guid]::NewGuid().ToString('N'))
  $app = Join-Path $stage 'opt/termfold'
  New-Item -ItemType Directory -Force $app, "$stage/DEBIAN", "$stage/usr/share/applications", "$stage/usr/bin", "$stage/usr/share/icons/hicolor/1024x1024/apps" | Out-Null
  Copy-Item "$publish/*" $app -Recurse
  @"
Package: termfold
Version: $debVersion
Section: utils
Priority: optional
Architecture: $arch
Maintainer: TermFold <noreply@github.com>
Depends: libc6, libgcc-s1, libstdc++6, libicu74 | libicu72 | libicu70, libx11-6, libice6, libsm6, libfontconfig1, libfreetype6
Description: TermFold terminal workspace
"@ | Set-Content "$stage/DEBIAN/control" -Encoding utf8NoBOM
  @'
[Desktop Entry]
Type=Application
Name=TermFold
Exec=/opt/termfold/TermFold
Icon=termfold
Terminal=false
Categories=Development;Utility;
StartupWMClass=TermFold
'@ | Set-Content "$stage/usr/share/applications/termfold.desktop" -Encoding utf8NoBOM
  @'
#!/bin/sh
exec /opt/termfold/TermFold "$@"
'@ | Set-Content "$stage/usr/bin/termfold" -Encoding utf8NoBOM
  $icon = Join-Path $root 'src/Workbench.Desktop/Assets/app.png'
  if (Test-Path $icon) { Copy-Item $icon "$stage/usr/share/icons/hicolor/1024x1024/apps/termfold.png" }
  $directories = @($stage) + @(Get-ChildItem $stage -Directory -Recurse | ForEach-Object FullName)
  $files = @(Get-ChildItem $stage -File -Recurse | ForEach-Object FullName)
  & chmod 755 @directories
  if ($LASTEXITCODE -ne 0) { throw 'Directory chmod failed.' }
  & chmod 644 @files
  if ($LASTEXITCODE -ne 0) { throw 'File chmod failed.' }
  & chmod 755 "$app/TermFold" "$stage/usr/bin/termfold"
  if ($LASTEXITCODE -ne 0) { throw 'chmod failed.' }
  if (Test-Path "$app/host/Workbench.SessionHost") { & chmod 755 "$app/host/Workbench.SessionHost"; if ($LASTEXITCODE -ne 0) { throw 'Host chmod failed.' } }
  & dpkg-deb --root-owner-group --build $stage "$dist/TermFold-$Version-$Runtime.deb"
  if ($LASTEXITCODE -ne 0) { throw 'dpkg-deb failed.' }
  & tar -czf "$dist/TermFold-$Version-$Runtime.tar.gz" -C $app .
  if ($LASTEXITCODE -ne 0) { throw 'tar failed.' }
}
Get-ChildItem $dist -File | Where-Object { $_.Name -like "TermFold-$Version-$Runtime*" -and $_.Extension -in @('.exe', '.deb', '.gz') } | ForEach-Object {
  $hash = (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
  "$hash  $($_.Name)" | Set-Content ($_.FullName + '.sha256') -Encoding utf8NoBOM
}
