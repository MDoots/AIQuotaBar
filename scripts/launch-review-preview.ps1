# Developer smoke launcher. The default portable output stays unchanged.
[CmdletBinding()]
param([string] $Executable = (Join-Path $PSScriptRoot '..\artifacts\portable\win-x64\AIQuotaBar.exe'))
$ErrorActionPreference = 'Stop'
if (!(Test-Path -LiteralPath $Executable -PathType Leaf)) { throw 'Build AIQuotaBar first, or pass -Executable.' }
$exe = (Resolve-Path -LiteralPath $Executable).Path
Start-Process -FilePath $exe -ArgumentList '--local-review-preview' -WindowStyle Normal
