# Builds dist\AtisApp.exe: one file that runs on any 64-bit Windows 10 or 11 without installing .NET
$ErrorActionPreference = 'Stop'
# A running app cannot be overwritten, but it can be renamed and keeps working
$app = "$PSScriptRoot\dist\AtisApp.exe"; $old = "$PSScriptRoot\dist\AtisApp.old.exe"
Remove-Item $old -Force -ErrorAction SilentlyContinue
if (Test-Path $app) { if (Test-Path $old) { throw 'Close the running app first' }; Rename-Item $app $old }
dotnet publish "$PSScriptRoot\src\AtisApp" -c Release -r win-x64 --self-contained -o "$PSScriptRoot\dist" `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none
if ($LASTEXITCODE -ne 0) { if (Test-Path $old) { Move-Item $old $app -Force }; throw 'Build failed' }
Remove-Item $old -Force -ErrorAction SilentlyContinue
