param([Parameter(Mandatory)][string]$CurrentVersion, [Parameter(Mandatory)][string]$CandidateVersion)
$ErrorActionPreference = 'Stop'
$pattern = '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(-preview\.(0|[1-9]\d*))?$'
if ($CurrentVersion -notmatch $pattern -or $CandidateVersion -notmatch $pattern) { throw 'Invalid channel version.' }
$current = $CurrentVersion.Split('-', 2); $candidate = $CandidateVersion.Split('-', 2)
$core = ([version]$candidate[0]).CompareTo([version]$current[0])
if ($core -ne 0) { return $core -gt 0 }
if ($candidate.Count -eq 1) { return $true }
if ($current.Count -eq 1) { return $false }
$a = $candidate[1].Substring(8); $b = $current[1].Substring(8)
if ($a.Length -ne $b.Length) { return $a.Length -gt $b.Length }
return [string]::CompareOrdinal($a, $b) -ge 0
