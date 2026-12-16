# Builds Beamline.exe with the C# compiler that ships with Windows (.NET Framework 4.x).
$ErrorActionPreference = 'Stop'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
Set-Location $PSScriptRoot
& $csc /nologo /target:winexe /optimize+ /codepage:65001 /out:Beamline.exe `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Xml.dll `
    /r:System.Data.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll `
    Version.cs Platform.cs ShowIO.cs Model.cs Output.cs Sources.cs SourcesGdi.cs Engine.cs Fixtures.cs UI.cs ProgramUI.cs PatchImport.cs OnyxShow.cs OnyxUI.cs
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
Write-Host "Built $PSScriptRoot\Beamline.exe"
