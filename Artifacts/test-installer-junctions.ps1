$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$installer = Join-Path $root "Builds\BalkanBlock-Setup.exe"
$artifacts = Join-Path $root "Artifacts"
$targetRoot = Join-Path $artifacts "junction-target"
$targetLink = Join-Path $artifacts "junction-link"
$realParent = Join-Path $artifacts "junction-uninstall-real"
$testRoot = Join-Path $realParent "BalkanBlock"
$aliasLink = Join-Path $artifacts "junction-uninstall-alias"
$keyPath = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\BalkanBlock"
$registryKeyPath = "HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Uninstall\BalkanBlock"
$backup = Join-Path $artifacts "junction-test-registry.reg"
$hadKey = Test-Path $keyPath
$shortcutPaths = @(
    (Join-Path ([Environment]::GetFolderPath("DesktopDirectory")) "Balkan Block.lnk"),
    (Join-Path ([Environment]::GetFolderPath("StartMenu")) "Programs\Balkan Block.lnk")
)
$shortcutBackups = @{}

function Remove-Junction([string]$path) {
    if (Test-Path -LiteralPath $path) {
        $item = Get-Item -LiteralPath $path -Force
        if (($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
            [System.IO.Directory]::Delete($path, $false)
        }
        else {
            Remove-Item -LiteralPath $path -Recurse -Force
        }
    }
}

function Remove-TestDirectory([string]$path) {
    if (-not (Test-Path -LiteralPath $path)) { return }
    $deadline = (Get-Date).AddSeconds(15)
    while ($true) {
        try {
            Remove-Item -LiteralPath $path -Recurse -Force -ErrorAction Stop
            return
        }
        catch {
            if ((Get-Date) -ge $deadline) { throw }
            Start-Sleep -Milliseconds 250
        }
    }
}

function Invoke-Installer([string]$target) {
    $process = Start-Process -FilePath $installer -ArgumentList "/silent `"$target`"" -Wait -PassThru
    return $process.ExitCode
}

function Invoke-Uninstaller([string]$executable, [string]$target) {
    $process = Start-Process -FilePath $executable -ArgumentList "/uninstall `"$target`" /quiet" -PassThru
    if (-not $process.WaitForExit(15000)) {
        $process.Kill()
        $process.WaitForExit()
        throw "Uninstaller did not exit within 15 seconds."
    }
    return $process.ExitCode
}

function Test-PathOrLocked([string]$path) {
    try {
        return Test-Path -LiteralPath $path -ErrorAction Stop
    }
    catch [System.Management.Automation.ItemNotFoundException] {
        return $false
    }
    catch [System.UnauthorizedAccessException] {
        return $true
    }
    catch [System.IO.IOException] {
        return $true
    }
}

if (-not (Test-Path $installer)) { throw "Installer not found: $installer" }
Remove-Junction $targetLink
Remove-Junction $aliasLink
Remove-TestDirectory $targetRoot
Remove-TestDirectory $realParent
if (Test-Path $backup) { Remove-Item $backup -Force }
if ($hadKey) { & reg.exe export $registryKeyPath $backup /y | Out-Null }
for ($i = 0; $i -lt $shortcutPaths.Count; $i++) {
    if (Test-Path -LiteralPath $shortcutPaths[$i]) {
        $shortcutBackup = Join-Path $artifacts "junction-test-shortcut-$i.lnk"
        Copy-Item -LiteralPath $shortcutPaths[$i] -Destination $shortcutBackup -Force
        $shortcutBackups[$shortcutPaths[$i]] = $shortcutBackup
    }
}

try {
    New-Item -ItemType Directory -Path $targetRoot | Out-Null
    New-Item -ItemType Junction -Path $targetLink -Target $targetRoot | Out-Null
    $exit = Invoke-Installer (Join-Path $targetLink "BalkanBlock")
    if ($exit -eq 0) { throw "Installer accepted an ancestor junction." }
    if (Test-PathOrLocked (Join-Path $targetRoot "BalkanBlock")) { throw "Installer wrote through an ancestor junction." }
    Write-Output "Installer ancestor_junction_rejected=True"
    Remove-Junction $targetLink

    New-Item -ItemType Directory -Path $realParent | Out-Null
    $exit = Invoke-Installer $testRoot
    if ($exit -ne 0) { throw "Normal silent install failed: $exit" }

    New-Item -ItemType Junction -Path $aliasLink -Target $realParent | Out-Null
    $aliasInstall = Join-Path $aliasLink "BalkanBlock"
    $uninstaller = Join-Path $testRoot "BalkanBlock-Uninstaller.exe"
    $exit = Invoke-Uninstaller $uninstaller $aliasInstall
    if ($exit -eq 0) { throw "Uninstaller accepted an ancestor junction." }
    if (-not (Test-PathOrLocked (Join-Path $testRoot "BalkanBlock.exe"))) { throw "Uninstaller deleted files through an ancestor junction." }
    if (-not (Test-Path $keyPath)) { throw "Uninstaller removed the registry entry through an ancestor junction." }
    Write-Output "Uninstaller ancestor_junction_rejected=True"
    Remove-Junction $aliasLink

    $exit = Invoke-Uninstaller $uninstaller $testRoot
    if ($exit -ne 0) { throw "Normal uninstall failed: $exit" }
    $deadline = (Get-Date).AddSeconds(15)
    while (((Test-PathOrLocked (Join-Path $testRoot "BalkanBlock.exe")) -or (Test-PathOrLocked $uninstaller) -or (Test-Path $keyPath)) -and (Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 250
    }
    if (Test-PathOrLocked (Join-Path $testRoot "BalkanBlock.exe")) { throw "Game executable was not removed." }
    if (Test-PathOrLocked $uninstaller) { throw "Uninstaller did not delete itself." }
    if (Test-Path $keyPath) { throw "Uninstall registry entry was not removed." }
    Write-Output "PASS"
}
finally {
    $junctionUninstaller = Join-Path $targetRoot "BalkanBlock\BalkanBlock-Uninstaller.exe"
    if (Test-PathOrLocked $junctionUninstaller) {
        $null = Invoke-Uninstaller $junctionUninstaller (Join-Path $targetRoot "BalkanBlock")
        $deadline = (Get-Date).AddSeconds(15)
        while (((Test-PathOrLocked (Join-Path $targetRoot "BalkanBlock\BalkanBlock.exe")) -or (Test-PathOrLocked $junctionUninstaller) -or (Test-Path $keyPath)) -and (Get-Date) -lt $deadline) {
            Start-Sleep -Milliseconds 250
        }
    }
    $normalUninstaller = Join-Path $testRoot "BalkanBlock-Uninstaller.exe"
    if (Test-PathOrLocked $normalUninstaller) {
        $null = Invoke-Uninstaller $normalUninstaller $testRoot
        $deadline = (Get-Date).AddSeconds(15)
        while (((Test-PathOrLocked (Join-Path $testRoot "BalkanBlock.exe")) -or (Test-PathOrLocked $normalUninstaller) -or (Test-Path $keyPath)) -and (Get-Date) -lt $deadline) {
            Start-Sleep -Milliseconds 250
        }
    }
    Remove-Junction $targetLink
    Remove-Junction $aliasLink
    Remove-TestDirectory $targetRoot
    Remove-TestDirectory $realParent
    if ($hadKey) {
        if (Test-Path $backup) { & reg.exe import $backup 2>$null | Out-Null }
    }
    else {
        Remove-Item $keyPath -Recurse -Force -ErrorAction SilentlyContinue
    }
    foreach ($shortcutPath in $shortcutPaths) {
        if ($shortcutBackups.ContainsKey($shortcutPath)) {
            Copy-Item -LiteralPath $shortcutBackups[$shortcutPath] -Destination $shortcutPath -Force
        }
        elseif (Test-Path -LiteralPath $shortcutPath) {
            Remove-Item -LiteralPath $shortcutPath -Force -ErrorAction SilentlyContinue
        }
    }
    foreach ($shortcutBackup in $shortcutBackups.Values) {
        if (Test-Path -LiteralPath $shortcutBackup) { Remove-Item -LiteralPath $shortcutBackup -Force }
    }
    if (Test-Path $backup) { Remove-Item $backup -Force -ErrorAction SilentlyContinue }
}
