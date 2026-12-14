$ErrorActionPreference = 'Stop'
$logs = @($args | ForEach-Object { (Resolve-Path -LiteralPath $_).Path })
Push-Location $PSScriptRoot
try {
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /out:Tests.exe /r:System.Management.dll Build.cs Ui.cs Tests.cs
    if ($LASTEXITCODE) { throw 'Test build failed' }
    & .\Tests.exe @logs
    if ($LASTEXITCODE) { throw 'Tests failed' }
} finally { Pop-Location }
