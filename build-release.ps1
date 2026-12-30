# Release build of SC-Launcher.exe with the current C# compiler (Roslyn) of Visual Studio or its Build Tools.
# The compiler that ships with Windows also builds the launcher (build.bat), but antivirus programs wrongly flag such files more often.
# /debug:embedded: real symbols inside the exe (line numbers in the error log; stripped files are flagged more often).
# /deterministic: the same source and compiler version give the same file. -Test: tester build (see BUILD.md).
param([string]$Out = "$PSScriptRoot\SC-Launcher.exe", [switch]$Test)
$ErrorActionPreference = 'Stop'
$where = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
if (-not (Test-Path $where)) { throw 'Visual Studio or its Build Tools were not found' }
$csc = & $where -latest -products * -find 'MSBuild\**\Bin\Roslyn\csc.exe' | Select-Object -First 1
if (-not $csc) { throw 'The Roslyn C# compiler was not found' }
Set-Location $PSScriptRoot
$options = '/nologo', '/target:winexe', '/platform:anycpu', '/optimize+', '/deterministic', '/debug:embedded', "/pathmap:$PSScriptRoot=/_",
  '/win32manifest:app.manifest', '/win32icon:star-conflict.ico',
  '/resource:star-conflict-logo.png,SCLogo.png', '/resource:star-conflict.ico,SCAppIcon.ico',
  '/reference:System.dll', '/reference:System.Core.dll', '/reference:System.Drawing.dll', '/reference:System.Windows.Forms.dll',
  '/reference:System.Runtime.Serialization.dll', '/reference:System.ServiceProcess.dll'
if ($Test) { $options += '/define:LAUNCHER_TEST' }
& $csc @options "/out:$Out" Program.cs
if ($LASTEXITCODE -ne 0) { throw "csc failed: $LASTEXITCODE" }
"$((Get-Item $csc).VersionInfo.ProductVersion)"
"$((Get-FileHash $Out).Hash) $((Get-Item $Out).Length) $((Get-Item $Out).VersionInfo.FileVersion)"
