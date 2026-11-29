param(
    [Parameter(Mandatory = $true)][string]$ZipPath,
    [Parameter(Mandatory = $true)][string]$InstallDir,
    [Parameter(Mandatory = $true)][string]$ExePath,
    [Parameter(Mandatory = $true)][int]$GamePid
)

$ErrorActionPreference = "Stop"
try { Wait-Process -Id $GamePid -Timeout 30 } catch {}
Start-Sleep -Milliseconds 500
Expand-Archive -Path $ZipPath -DestinationPath $InstallDir -Force
Remove-Item $ZipPath -Force
Start-Process -FilePath $ExePath -WorkingDirectory $InstallDir