param([string]$Tag = '', [switch]$GithubOutput)
$ErrorActionPreference = 'Stop'
$version = (Get-Content (Join-Path $PSScriptRoot '../version.json') -Raw | ConvertFrom-Json).version
$pattern = '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(-preview\.(0|[1-9]\d*))?$'
if ($version -notmatch $pattern) { throw "Invalid version: $version. Use X.Y.Z or X.Y.Z-preview.N." }
if ($Tag -and $Tag -cne "v$version") { throw "Tag $Tag must match version.json v$version." }
$channel = if ($version.Contains('-')) { 'preview' } else { 'stable' }
if ($GithubOutput) {
  if (-not $env:GITHUB_OUTPUT) { throw 'GITHUB_OUTPUT is missing.' }
  "version=$version", "channel=$channel" | Add-Content $env:GITHUB_OUTPUT
} else { [pscustomobject]@{ Version = $version; Channel = $channel } }
