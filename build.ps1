$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    & $compiler /nologo /optimize+ /target:winexe /win32icon:Monitor.ico /out:UEBuildMonitor.exe /r:System.Management.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll Build.cs Ui.cs Tray.cs
    if ($LASTEXITCODE) { throw 'Build failed' }
} finally { Pop-Location }
