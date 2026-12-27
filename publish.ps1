# Builds dist\AtisApp.exe: one file that runs on any 64-bit Windows 10 or 11 without installing .NET
$ErrorActionPreference = 'Stop'
$dist = "$PSScriptRoot\dist"; $app = "$dist\AtisApp.exe"
# A running app cannot be overwritten, but it can be renamed and keeps working. Leftovers go away once they are closed.
Remove-Item "$dist\AtisApp.old*.exe" -Force -ErrorAction SilentlyContinue
$old = "$dist\AtisApp.old-$(Get-Date -Format HHmmss).exe"
if (Test-Path $app) { Rename-Item $app $old }
dotnet publish "$PSScriptRoot\src\AtisApp" -c Release -r win-x64 --self-contained -o $dist `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none
if ($LASTEXITCODE -ne 0) { if (Test-Path $old) { Move-Item $old $app -Force }; throw 'Build failed' }
Remove-Item $old -Force -ErrorAction SilentlyContinue
