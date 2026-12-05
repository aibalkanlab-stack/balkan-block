$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$installer = Join-Path $root "Builds\BalkanBlock-Setup.exe"
$testRoot = Join-Path $root "Artifacts\uninstall-test"
$keyPath = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\BalkanBlock"
$registryKeyPath = "HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Uninstall\BalkanBlock"
$backup = Join-Path $root "Artifacts\uninstall-test-registry.reg"
$hadKey = Test-Path $keyPath
$shortcutPaths = @(
    (Join-Path ([Environment]::GetFolderPath("DesktopDirectory")) "Balkan Block.lnk"),
    (Join-Path ([Environment]::GetFolderPath("StartMenu")) "Programs\Balkan Block.lnk")
)
$shortcutBackups = @{}
$missingDirUninstaller = Join-Path $root "Artifacts\missing-dir-uninstaller.exe"
$helperPattern = "BalkanBlock-Uninstaller-Helper-*.exe"
$cleanupPattern = "BalkanBlock-Uninstaller-Cleanup-*.cmd"
$helperCountBefore = @(Get-ChildItem -LiteralPath ([IO.Path]::GetTempPath()) -Filter $helperPattern -File -ErrorAction SilentlyContinue).Count
$cleanupCountBefore = @(Get-ChildItem -LiteralPath ([IO.Path]::GetTempPath()) -Filter $cleanupPattern -File -ErrorAction SilentlyContinue).Count

function Invoke-Installer([string]$target) {
    $process = Start-Process -FilePath $installer -ArgumentList "/silent `"$target`"" -Wait -PassThru
    return $process.ExitCode
}

function Invoke-Uninstaller([string]$executable, [string]$target, [string]$tempDirectory) {
    $stderrPath = Join-Path $root "Artifacts\uninstall-test-stderr.log"
    if (Test-Path $stderrPath) { Remove-Item $stderrPath -Force }
    $previousTemp = $env:TEMP
    $previousTmp = $env:TMP
    try {
        if (-not [string]::IsNullOrEmpty($tempDirectory)) {
            $env:TEMP = $tempDirectory
            $env:TMP = $tempDirectory
        }
        $process = Start-Process -FilePath $executable -ArgumentList "/uninstall `"$target`" /quiet" -RedirectStandardError $stderrPath -Wait -PassThru
    }
    finally {
        $env:TEMP = $previousTemp
        $env:TMP = $previousTmp
    }
    $exitCode = $process.ExitCode
    if ($exitCode -ne 0 -and (Test-Path $stderrPath)) {
        Write-Output (Get-Content $stderrPath -Raw)
    }
    return $exitCode
}

if (Test-Path $testRoot) { Remove-Item $testRoot -Recurse -Force }
if (Test-Path $backup) { Remove-Item $backup -Force }
if ($hadKey) { & reg.exe export $registryKeyPath $backup /y | Out-Null }
for ($i = 0; $i -lt $shortcutPaths.Count; $i++) {
    if (Test-Path -LiteralPath $shortcutPaths[$i]) {
        $shortcutBackup = Join-Path $root "Artifacts\uninstall-test-shortcut-$i.lnk"
        Copy-Item -LiteralPath $shortcutPaths[$i] -Destination $shortcutBackup -Force
        $shortcutBackups[$shortcutPaths[$i]] = $shortcutBackup
    }
}

try {
    if (-not (Test-Path $installer)) { throw "Installer not found: $installer" }
    $zip = Join-Path $root "Builds\BalkanBlock-Windows.zip"
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [System.IO.Compression.ZipFile]::OpenRead($zip)
    try {
        if ($null -eq $archive.GetEntry("BalkanBlock-installed-files.txt")) {
            throw "Update ZIP is missing the installed-files manifest."
        }
    }
    finally {
        $archive.Dispose()
    }

    $installExit = Invoke-Installer $testRoot
    if ($installExit -ne 0) { throw "Silent install failed: $installExit" }

    if (-not (Test-Path $keyPath)) { throw "Installer did not register Balkan Block in Add or remove programs." }
    $entry = Get-ItemProperty $keyPath
    if ($entry.DisplayName -ne "Balkan Block") { throw "DisplayName is wrong: $($entry.DisplayName)" }
    if ([string]::Compare([IO.Path]::GetFullPath($entry.InstallLocation), [IO.Path]::GetFullPath($testRoot), $true) -ne 0) {
        throw "InstallLocation is wrong: $($entry.InstallLocation)"
    }
    if ($entry.QuietUninstallString -notmatch '/quiet$') {
        throw "QuietUninstallString is missing /quiet."
    }

    $uninstaller = Join-Path $testRoot "BalkanBlock-Uninstaller.exe"
    if (-not (Test-Path $uninstaller)) { throw "Uninstaller is missing from the installed files." }
    $manifest = Join-Path $testRoot "BalkanBlock-installed-files.txt"
    if (-not (Test-Path $manifest)) { throw "Installed-files manifest is missing." }
    $manifestLines = Get-Content $manifest
    if ($manifestLines -notcontains "BalkanBlock.exe" -or $manifestLines -notcontains "BalkanBlock-Uninstaller.exe") {
        throw "Installed-files manifest is incomplete."
    }

    $game = Join-Path $testRoot "BalkanBlock.exe"
    $gameLog = Join-Path $root "Artifacts\installed-runtime-player.log"
    $arguments = "-screen-fullscreen 0 -screen-width 1280 -screen-height 720 --no-update --host --port 7788 --code INSTALL42 --name InstalledHost -logFile `"$gameLog`""
    $process = Start-Process -FilePath $game -ArgumentList $arguments -WorkingDirectory $testRoot -PassThru
    $readyDeadline = (Get-Date).AddSeconds(45)
    do {
        Start-Sleep -Milliseconds 250
        $process.Refresh()
        if ($process.HasExited) { throw "Installed game exited during startup." }
    } while (-not $process.Responding -and (Get-Date) -lt $readyDeadline)
    if (-not $process.Responding) {
        throw "Installed game did not create a responding window within 45 seconds."
    }
    Write-Output "Installed game responding=True"
    $process.CloseMainWindow() | Out-Null
    if (-not $process.WaitForExit(30000)) {
        $process.Refresh()
        if (-not $process.HasExited) {
            try {
                $process.Kill()
            }
            catch {
                $process.Refresh()
                if (-not $process.HasExited) { throw }
            }
        }
        if (-not $process.HasExited) {
            $process.WaitForExit()
            throw "Installed game did not close cleanly."
        }
    }
    $process.Dispose()
    Write-Output "Installed game clean_exit=True"

    $unrelatedFile = Join-Path $testRoot "KeepMe.txt"
    Set-Content $unrelatedFile " unrelated user data" -NoNewline
    $unrelatedDirectory = Join-Path $testRoot "UserFolder"
    New-Item -ItemType Directory -Path $unrelatedDirectory | Out-Null

    $lockedGame = [System.IO.File]::Open($game, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::None)
    try {
        $failedUninstallExit = Invoke-Uninstaller $uninstaller $testRoot
    }
    finally {
        $lockedGame.Dispose()
    }
    if ($failedUninstallExit -eq 0) { throw "Uninstaller reported success while the game executable was locked." }
    if (-not (Test-Path $manifest)) { throw "Failed uninstall deleted the manifest, so cleanup cannot be retried." }
    if (-not (Test-Path $keyPath)) { throw "Failed uninstall removed the registry entry before cleanup completed." }
    $unlockDeadline = (Get-Date).AddSeconds(15)
    $unlockProbe = $null
    while ($null -eq $unlockProbe) {
        try {
            $unlockProbe = [System.IO.File]::Open($game, [System.IO.FileMode]::Open, [System.IO.FileAccess]::ReadWrite, [System.IO.FileShare]::None)
        }
        catch [System.IO.IOException] {
            if ((Get-Date) -ge $unlockDeadline) { throw }
            Start-Sleep -Milliseconds 100
        }
    }
    $unlockProbe.Dispose()
    Write-Output "Uninstaller failure_retryable=True"

    $uninstallExit = Invoke-Uninstaller $uninstaller $testRoot
    if ($uninstallExit -ne 0) { throw "Uninstaller retry failed: $uninstallExit" }

    $deadline = (Get-Date).AddSeconds(15)
    while (((Test-Path $game) -or (Test-Path $uninstaller) -or (Test-Path $keyPath)) -and (Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 250
    }

    if (Test-Path $game) { throw "Game executable was not removed." }
    if (Test-Path $uninstaller) { throw "Uninstaller executable was not removed." }
    foreach ($relativePath in $manifestLines) {
        $installedPath = Join-Path $testRoot ($relativePath.Replace('/', '\'))
        if (Test-Path -LiteralPath $installedPath) { throw "Installed file was not removed: $relativePath" }
    }
    if (-not (Test-Path $unrelatedFile)) { throw "Uninstall deleted unrelated user data from the install directory." }
    if (-not (Test-Path $unrelatedDirectory)) { throw "Uninstall deleted an unrelated empty directory." }
    if (Test-Path $keyPath) { throw "Uninstall registry entry was not removed." }

    $helperDeadline = (Get-Date).AddSeconds(8)
    while (((@(Get-ChildItem -LiteralPath ([IO.Path]::GetTempPath()) -Filter $helperPattern -File -ErrorAction SilentlyContinue).Count -gt $helperCountBefore) -or (@(Get-ChildItem -LiteralPath ([IO.Path]::GetTempPath()) -Filter $cleanupPattern -File -ErrorAction SilentlyContinue).Count -gt $cleanupCountBefore)) -and (Get-Date) -lt $helperDeadline) {
        Start-Sleep -Milliseconds 100
    }
    if (@(Get-ChildItem -LiteralPath ([IO.Path]::GetTempPath()) -Filter $helperPattern -File -ErrorAction SilentlyContinue).Count -gt $helperCountBefore) {
        throw "Uninstaller left a temporary helper executable behind."
    }
    if (@(Get-ChildItem -LiteralPath ([IO.Path]::GetTempPath()) -Filter $cleanupPattern -File -ErrorAction SilentlyContinue).Count -gt $cleanupCountBefore) {
        throw "Uninstaller left a temporary cleanup script behind."
    }
    Write-Output "Helper temp_cleanup=True"
    Write-Output "PASS"

    $installExit = Invoke-Installer $testRoot
    if ($installExit -ne 0) { throw "Second silent install failed: $installExit" }
    $manifestLines = Get-Content $manifest

    $invalidTemp = Join-Path $root ("Artifacts\missing-temp-" + [Guid]::NewGuid().ToString("N"))
    $failedTempExit = Invoke-Uninstaller $uninstaller $testRoot $invalidTemp
    if ($failedTempExit -eq 0) { throw "Uninstaller reported success with an invalid TEMP directory." }
    if (-not (Test-Path $manifest)) { throw "Failed helper setup deleted the manifest, so cleanup cannot be retried." }
    if (-not (Test-Path $game)) { throw "Failed helper setup deleted the game executable." }
    if (-not (Test-Path $keyPath)) { throw "Failed helper setup removed the registry entry." }
    Write-Output "Uninstaller helper_setup_failure_retryable=True"

    $manifestLines = @("balkanblock-installed-files.txt") + $manifestLines
    Set-Content -LiteralPath $manifest -Value $manifestLines
    $lockedGame = [System.IO.File]::Open($game, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::None)
    try {
        $failedAliasExit = Invoke-Uninstaller $uninstaller $testRoot
    }
    finally {
        $lockedGame.Dispose()
    }
    if ($failedAliasExit -eq 0) { throw "Uninstaller reported success with a manifest alias and locked game." }
    if (-not (Test-Path $manifest)) { throw "Manifest alias bypass deleted the manifest before a retryable failure." }
    if (-not (Test-Path $keyPath)) { throw "Manifest alias bypass removed the registry entry before cleanup completed." }
    Write-Output "Uninstaller manifest_alias_retryable=True"

    $lockedManifest = [System.IO.File]::Open($manifest, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::Read)
    try {
        $failedManifestExit = Invoke-Uninstaller $uninstaller $testRoot
    }
    finally {
        $lockedManifest.Dispose()
    }
    if ($failedManifestExit -eq 0) { throw "Uninstaller reported success while the manifest was locked." }
    if (-not (Test-Path $manifest)) { throw "Failed uninstall deleted the locked manifest." }
    if (-not (Test-Path $keyPath)) { throw "Failed uninstall removed the registry entry before manifest cleanup completed." }
    Write-Output "Uninstaller manifest_failure_retryable=True"

    $uninstallExit = Invoke-Uninstaller $uninstaller $testRoot
    if ($uninstallExit -ne 0) { throw "Uninstall retry after manifest unlock failed: $uninstallExit" }
    $deadline = (Get-Date).AddSeconds(15)
    while (((Test-Path $game) -or (Test-Path $uninstaller) -or (Test-Path $keyPath)) -and (Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 250
    }
    foreach ($relativePath in $manifestLines) {
        $installedPath = Join-Path $testRoot ($relativePath.Replace('/', '\'))
        if (Test-Path -LiteralPath $installedPath) { throw "Installed file remained after manifest retry: $relativePath" }
    }
    if (Test-Path $keyPath) { throw "Uninstall registry entry remained after manifest retry." }
    Write-Output "PASS_MANIFEST_RETRY"

    $installExit = Invoke-Installer $testRoot
    if ($installExit -ne 0) { throw "Stale-backup setup install failed: $installExit" }
    $staleBackupName = "BalkanBlock-Uninstaller-Backup-" + [Guid]::NewGuid().ToString("N")
    $staleRegistryFile = Join-Path $root "Artifacts\uninstall-test-stale-backup.reg"
    & reg.exe export $registryKeyPath $staleRegistryFile /y | Out-Null
    $staleRegistryText = Get-Content -LiteralPath $staleRegistryFile -Raw -Encoding Unicode
    $staleRegistryText = $staleRegistryText.Replace("[HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Uninstall\BalkanBlock]", "[HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Uninstall\$staleBackupName]")
    Set-Content -LiteralPath $staleRegistryFile -Value $staleRegistryText -Encoding Unicode
    $previousErrorActionPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = "Continue"
        & reg.exe import $staleRegistryFile 2>$null | Out-Null
        $importExit = $LASTEXITCODE
    }
    finally {
        $ErrorActionPreference = $previousErrorActionPreference
    }
    if ($importExit -ne 0) { throw "Stale registry backup import failed: $importExit" }
    Remove-Item -LiteralPath $staleRegistryFile -Force
    Remove-Item $keyPath -Recurse -Force
    $staleExit = Invoke-Uninstaller $uninstaller $testRoot
    if ($staleExit -ne 0) { throw "Uninstaller did not recover a stale registry backup: $staleExit" }
    $deadline = (Get-Date).AddSeconds(15)
    while ((Test-Path $uninstaller) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 250 }
    $remainingBackups = @(Get-ChildItem "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall" | Where-Object { $_.PSChildName -like "BalkanBlock-Uninstaller-Backup-*" })
    if ($remainingBackups.Count -gt 0) { throw "Uninstaller left a stale registry backup behind." }
    Write-Output "Uninstaller stale_backup_recovery=True"

    $installExit = Invoke-Installer $testRoot
    if ($installExit -ne 0) { throw "Missing-directory setup install failed: $installExit" }
    Copy-Item -LiteralPath $uninstaller -Destination $missingDirUninstaller -Force
    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($shortcutPaths[0])
    $shortcut.TargetPath = $game.ToUpperInvariant()
    $shortcut.WorkingDirectory = $testRoot
    $shortcut.Save()
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($shortcut)
    $shortcut = $null
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($shell)
    $shell = $null
    [GC]::Collect()
    [GC]::WaitForPendingFinalizers()
    Remove-Item -LiteralPath $testRoot -Recurse -Force
    $missingDirExit = Invoke-Uninstaller $missingDirUninstaller $testRoot
    if ($missingDirExit -ne 0) { throw "Missing-directory uninstall failed: $missingDirExit" }
    if (Test-Path $keyPath) { throw "Missing-directory uninstall left the registry entry." }
    if (Test-Path -LiteralPath $shortcutPaths[0]) { throw "Missing-directory uninstall left the case-variant shortcut." }
    Write-Output "Uninstaller missing_directory_cleanup=True"
    Write-Output "PASS_MISSING_DIRECTORY"
}
finally {
    if (Test-Path $missingDirUninstaller) { Remove-Item $missingDirUninstaller -Force -ErrorAction SilentlyContinue }
    if ($hadKey) {
        & reg.exe import $backup 2>$null | Out-Null
    }
    else {
        Remove-Item $keyPath -Recurse -Force -ErrorAction SilentlyContinue
    }
    if (Test-Path $testRoot) { Remove-Item $testRoot -Recurse -Force -ErrorAction SilentlyContinue }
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
