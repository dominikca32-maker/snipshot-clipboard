# Builds Clipboard.dll with the C# compiler that ships with Windows (nothing to install).
#   .\build.ps1 -Snipshot C:\Tools\Snipshot\Snipshot.exe
# The add-on interface lives in Snipshot.exe (1.3.0 or later), so the DLL is built against that file.
param([Parameter(Mandatory = $true)][string]$Snipshot)
$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path $Snipshot).Path
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /optimize+ /platform:anycpu /target:library "/out:$PSScriptRoot\Clipboard.dll" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Security.dll "/r:$exe" "$PSScriptRoot\Clipboard.cs"
if ($LASTEXITCODE) { throw 'csc' }
