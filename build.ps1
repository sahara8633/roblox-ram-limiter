# Builds dist\RobloxRamLimiter.exe and dist\RobloxRamLimiter.zip
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    [void](New-Item -ItemType Directory -Force dist)
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 `
        /win32icon:app.ico /resource:app.ico,app.ico `
        /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
        /out:dist\RobloxRamLimiter.exe RobloxRam.cs
    if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
    Compress-Archive -Path dist\RobloxRamLimiter.exe, README.txt -DestinationPath dist\RobloxRamLimiter.zip -Force
} finally { Pop-Location }