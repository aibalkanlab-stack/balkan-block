$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$uninstaller = Join-Path $PSScriptRoot "test-uninstaller.exe"
$regression = Join-Path $PSScriptRoot "test-uninstaller-helper.exe"
$keyPath = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\BalkanBlock"
$registryKeyPath = "HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Uninstall\BalkanBlock"
$backup = Join-Path $PSScriptRoot "test-uninstaller-helper-registry.reg"
$hadKey = Test-Path $keyPath
if ($hadKey) { & reg.exe export $registryKeyPath $backup /y | Out-Null }

& $csc /nologo /target:winexe /platform:x64 /optimize+ "/out:$uninstaller" (Join-Path $root "Logs\BalkanBlockUninstaller.cs") (Join-Path $root "Logs\BalkanBlockUpdater.cs") (Join-Path $root "Logs\WindowsPathSafety.cs") /reference:System.dll /reference:System.Windows.Forms.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

& $csc /nologo /target:exe /platform:x64 /optimize+ "/out:$regression" (Join-Path $PSScriptRoot "test-uninstaller-helper.cs") /reference:System.dll
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

try {
    & $regression $uninstaller
    exit $LASTEXITCODE
}
finally {
    if ($hadKey) {
        & reg.exe import $backup 2>$null | Out-Null
    }
    else {
        Remove-Item $keyPath -Recurse -Force -ErrorAction SilentlyContinue
    }
    if (Test-Path $backup) { Remove-Item $backup -Force -ErrorAction SilentlyContinue }
}
