# Release build of TribesServerHost.exe with pwsh 7's Roslyn (the same pipeline as the Checkup tool, see exe-build/README.md).
#   pwsh tools/build.ps1 -RefDir <exe-build/ref-net48> [-Out TribesServerHost.exe]
# On Windows you can instead run build.bat, which uses the C# compiler that is part of Windows.
param([Parameter(Mandatory=$true)][string]$RefDir, [string]$Out = 'TribesServerHost.exe')
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $PSScriptRoot
$pwshDir = Split-Path ([Diagnostics.Process]::GetCurrentProcess().MainModule.FileName)
$ca = Join-Path $pwshDir 'Microsoft.CodeAnalysis.dll'; $cs = Join-Path $pwshDir 'Microsoft.CodeAnalysis.CSharp.dll'
Add-Type -Path $ca, $cs
$refs = @($ca, $cs, 'System.Runtime', 'System.Collections', 'System.Linq', 'System.IO', 'System.Collections.Immutable', 'netstandard')
Add-Type -TypeDefinition (Get-Content -Raw (Join-Path $PSScriptRoot 'ExeBuilderRes.cs')) -ReferencedAssemblies $refs -IgnoreWarnings -WarningAction SilentlyContinue
$src = @(Get-ChildItem (Join-Path $here 'src') -Filter *.cs | ForEach-Object FullName)
$res = @(Get-ChildItem (Join-Path $here 'payload/mods') -File | ForEach-Object { "mods/$($_.Name)=$($_.FullName)" }) + @(Get-ChildItem (Join-Path $here 'payload/settings') -File | ForEach-Object { "settings/$($_.Name)=$($_.FullName)" })
$outFull = [IO.Path]::GetFullPath($Out)
$d = [ExeBuilderRes]::Build($src, $outFull, (Resolve-Path $RefDir).Path, (Join-Path $here 'app.manifest'), (Join-Path $here 'app.ico'), $true, $res)
$d | ForEach-Object { Write-Host $_ }
if ($d.Count -gt 0 -and $d[0] -eq 'BUILD FAILED') { exit 1 }
Write-Host "Built $outFull ($((Get-Item $outFull).Length) bytes, $($res.Count) embedded files)"
