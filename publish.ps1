# Builds dist\AtisApp.exe: one file that runs on any 64-bit Windows 10 or 11 without installing .NET
$ErrorActionPreference = 'Stop'
dotnet publish "$PSScriptRoot\src\AtisApp" -c Release -r win-x64 --self-contained -o "$PSScriptRoot\dist" `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
