$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$artifacts = Join-Path $root "Artifacts"
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$updater = Join-Path $artifacts "test-updater.exe"
$dummySource = Join-Path $artifacts "test-updater-dummy.cs"
$dummyGame = Join-Path $artifacts "test-updater-dummy.exe"
$testRoot = Join-Path $artifacts "update-transaction-test"
$keyPath = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\BalkanBlock"
$registryKeyPath = "HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Uninstall\BalkanBlock"
$backup = Join-Path $artifacts "update-transaction-registry.reg"
$hadKey = Test-Path $keyPath
$helperPattern = "BalkanBlock-Uninstaller-Helper-*.exe"
$cleanupPattern = "BalkanBlock-Uninstaller-Cleanup-*.cmd"
$updaterPattern = "BalkanBlock-Updater-*.exe"
$stagePattern = "BalkanBlock-update-stage-*"
$backupPattern = "BalkanBlock-update-backup-*"

function Remove-TestTree([string]$path) {
    if (-not (Test-Path -LiteralPath $path)) { return }
    $deadline = (Get-Date).AddSeconds(15)
    while ($true) {
        try {
            Remove-Item -LiteralPath $path -Recurse -Force -ErrorAction Stop
            return
        }
        catch {
            if ((Get-Date) -ge $deadline) { throw }
            Start-Sleep -Milliseconds 200
        }
    }
}

function New-Archive([string]$path, [hashtable]$files) {
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [System.IO.Compression.ZipFile]::Open($path, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($name in $files.Keys) {
            $entry = $archive.CreateEntry($name, [System.IO.Compression.CompressionLevel]::Optimal)
            $stream = $entry.Open()
            try {
                $bytes = [System.IO.File]::ReadAllBytes($files[$name])
                $stream.Write($bytes, 0, $bytes.Length)
            }
            finally {
                $stream.Dispose()
            }
        }
    }
    finally {
        $archive.Dispose()
    }
}

function Get-ArchiveHash([string]$path) {
    return (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Invoke-Updater([string]$zip, [string]$install, [string]$exe, [int]$gamePid, [string]$hash) {
    $arguments = '/apply-update "' + $zip + '" "' + $install + '" "' + $exe + '" ' + $gamePid + ' "' + $hash + '" /quiet'
    $process = Start-Process -FilePath $updater -ArgumentList $arguments -PassThru
    if (-not $process.WaitForExit(60000)) {
        $process.Kill()
        $process.WaitForExit()
        throw "Updater did not exit within 60 seconds."
    }
    return $process.ExitCode
}

function Set-TestRegistry([string]$install, [string]$version) {
    $key = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey("Software\Microsoft\Windows\CurrentVersion\Uninstall\BalkanBlock")
    try {
        $key.SetValue("DisplayName", "Balkan Block")
        $key.SetValue("DisplayVersion", $version)
        $key.SetValue("InstallLocation", $install)
        $key.SetValue("Publisher", "Balkan Block Studio")
        $key.SetValue("EstimatedSize", 1, [Microsoft.Win32.RegistryValueKind]::DWord)
        $key.SetValue("NoModify", 1, [Microsoft.Win32.RegistryValueKind]::DWord)
        $key.SetValue("NoRepair", 1, [Microsoft.Win32.RegistryValueKind]::DWord)
    }
    finally {
        $key.Dispose()
    }
}

function New-Install([string]$install, [string]$version) {
    if (Test-Path -LiteralPath $install) { Remove-TestTree $install }
    New-Item -ItemType Directory -Path $install | Out-Null
    Copy-Item -LiteralPath $dummyGame -Destination (Join-Path $install "BalkanBlock.exe") -Force
    Copy-Item -LiteralPath $updater -Destination (Join-Path $install "BalkanBlock-Uninstaller.exe") -Force
    Set-Content -LiteralPath (Join-Path $install "version.txt") -Value $version -NoNewline
    Set-Content -LiteralPath (Join-Path $install "old-only.txt") -Value "old" -NoNewline
    Set-Content -LiteralPath (Join-Path $install "KeepMe.txt") -Value "user" -NoNewline
    $manifest = @(
        "BalkanBlock.exe",
        "BalkanBlock-Uninstaller.exe",
        "version.txt",
        "old-only.txt",
        "BalkanBlock-installed-files.txt"
    )
    Set-Content -LiteralPath (Join-Path $install "BalkanBlock-installed-files.txt") -Value $manifest -Encoding ASCII
    Set-TestRegistry $install $version
}

function New-UpdateArchive([string]$path, [string]$version, [bool]$includeTraversal = $false) {
    if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Force }
    $files = [ordered]@{
        "a-new.txt" = Join-Path $artifacts "update-new-file.txt"
        "BalkanBlock.exe" = $dummyGame
        "BalkanBlock-Uninstaller.exe" = $updater
        "version.txt" = Join-Path $artifacts "update-version.txt"
        "BalkanBlock-installed-files.txt" = Join-Path $artifacts "update-manifest.txt"
    }
    Set-Content -LiteralPath $files["a-new.txt"] -Value "new" -NoNewline
    Set-Content -LiteralPath $files["version.txt"] -Value $version -NoNewline
    Set-Content -LiteralPath $files["BalkanBlock-installed-files.txt"] -Value @(
        "a-new.txt",
        "BalkanBlock.exe",
        "BalkanBlock-Uninstaller.exe",
        "version.txt",
        "BalkanBlock-installed-files.txt"
    ) -Encoding ASCII
    if ($includeTraversal) {
        $files["../escape.txt"] = Join-Path $artifacts "update-escape.txt"
        Set-Content -LiteralPath $files["../escape.txt"] -Value "escape" -NoNewline
    }
    New-Archive $path $files
}

if (Test-Path $testRoot) { Remove-TestTree $testRoot }
New-Item -ItemType Directory -Path $testRoot | Out-Null
if (Test-Path $backup) { Remove-Item $backup -Force }
if ($hadKey) { & reg.exe export $registryKeyPath $backup /y | Out-Null }

& $csc /nologo /target:winexe /platform:x64 /optimize+ "/out:$updater" (Join-Path $root "Logs\BalkanBlockUninstaller.cs") (Join-Path $root "Logs\BalkanBlockUpdater.cs") (Join-Path $root "Logs\WindowsPathSafety.cs") /reference:System.dll /reference:System.Windows.Forms.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Set-Content -LiteralPath $dummySource -Value @"
using System;
using System.IO;
internal static class DummyGame
{
    private static void Main()
    {
        File.WriteAllText("updater-started.txt", File.ReadAllText("version.txt"));
    }
}
"@
& $csc /nologo /target:exe /platform:x64 /optimize+ "/out:$dummyGame" $dummySource /reference:System.dll
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

try {
    $install = Join-Path $testRoot "install"
    $zip = Join-Path $testRoot "update.zip"
    New-Install $install "1.0.0"
    New-UpdateArchive $zip "2.0.0"
    $hash = Get-ArchiveHash $zip
    $exit = Invoke-Updater $zip $install (Join-Path $install "BalkanBlock.exe") -1 $hash
    if ($exit -ne 0) { throw "Transactional update failed: $exit" }
    if ((Get-Content -LiteralPath (Join-Path $install "version.txt") -Raw).Trim() -ne "2.0.0") { throw "Update did not install the new version." }
    if (-not (Test-Path (Join-Path $install "a-new.txt"))) { throw "Update did not install a new file." }
    if (Test-Path (Join-Path $install "old-only.txt")) { throw "Update left an obsolete manifest-tracked file behind." }
    if (-not (Test-Path (Join-Path $install "KeepMe.txt"))) { throw "Update deleted unrelated user data." }
    $manifest = Get-Content -LiteralPath (Join-Path $install "BalkanBlock-installed-files.txt")
    if ($manifest -notcontains "a-new.txt" -or $manifest -contains "old-only.txt") { throw "Updated manifest is incorrect." }
    $entry = Get-ItemProperty $keyPath
    if ($entry.DisplayVersion -ne "2.0.0") { throw "Update did not refresh the uninstall registry version." }
    $started = Join-Path $install "updater-started.txt"
    $deadline = (Get-Date).AddSeconds(10)
    while (-not (Test-Path $started) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 100 }
    if (-not (Test-Path $started)) { throw "Updater did not restart the game after success." }
    Write-Output "Updater transactional_success=True"

    $install = Join-Path $testRoot "checksum"
    New-Install $install "1.0.0"
    New-UpdateArchive $zip "2.0.0"
    $exit = Invoke-Updater $zip $install (Join-Path $install "BalkanBlock.exe") -1 ("0" * 64)
    if ($exit -eq 0) { throw "Updater accepted a bad checksum." }
    if ((Get-Content -LiteralPath (Join-Path $install "version.txt") -Raw).Trim() -ne "1.0.0") { throw "Checksum failure changed the installation." }
    if (-not (Test-Path (Join-Path $install "old-only.txt"))) { throw "Checksum failure removed old files." }
    Write-Output "Updater checksum_rejected=True"

    $install = Join-Path $testRoot "traversal"
    New-Install $install "1.0.0"
    New-UpdateArchive $zip "2.0.0" $true
    $escape = Join-Path $testRoot "escape.txt"
    $exit = Invoke-Updater $zip $install (Join-Path $install "BalkanBlock.exe") -1 (Get-ArchiveHash $zip)
    if ($exit -eq 0) { throw "Updater accepted a traversing ZIP entry." }
    if (Test-Path $escape) { throw "Updater wrote outside the installation directory." }
    if ((Get-Content -LiteralPath (Join-Path $install "version.txt") -Raw).Trim() -ne "1.0.0") { throw "Traversal failure changed the installation." }
    Write-Output "Updater traversal_rejected=True"

    $install = Join-Path $testRoot "rollback"
    New-Install $install "1.0.0"
    New-UpdateArchive $zip "2.0.0"
    $lockedGame = [System.IO.File]::Open((Join-Path $install "BalkanBlock.exe"), [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::None)
    try {
        $exit = Invoke-Updater $zip $install (Join-Path $install "BalkanBlock.exe") -1 (Get-ArchiveHash $zip)
    }
    finally {
        $lockedGame.Dispose()
    }
    if ($exit -eq 0) { throw "Updater reported success while the game executable was locked." }
    if (-not (Test-Path (Join-Path $install "old-only.txt"))) { throw "Rollback did not restore an obsolete old file." }
    if (Test-Path (Join-Path $install "a-new.txt")) { throw "Rollback left a newly installed file behind." }
    if ((Get-Content -LiteralPath (Join-Path $install "version.txt") -Raw).Trim() -ne "1.0.0") { throw "Rollback did not restore the old version." }
    if (-not (Test-Path (Join-Path $install "KeepMe.txt"))) { throw "Rollback deleted unrelated user data." }
    Write-Output "Updater rollback=True"

    $target = Join-Path $testRoot "junction-target"
    $link = Join-Path $testRoot "junction-link"
    New-Item -ItemType Directory -Path $target | Out-Null
    New-Item -ItemType Junction -Path $link -Target $target | Out-Null
    $install = Join-Path $link "install"
    New-Install $install "1.0.0"
    New-UpdateArchive $zip "2.0.0"
    $exit = Invoke-Updater $zip $install (Join-Path $install "BalkanBlock.exe") -1 (Get-ArchiveHash $zip)
    if ($exit -eq 0) { throw "Updater accepted an ancestor junction." }
    if (-not (Test-Path (Join-Path $target "install\version.txt"))) { throw "Junction test setup is invalid." }
    if ((Get-Content -LiteralPath (Join-Path $target "install\version.txt") -Raw).Trim() -ne "1.0.0") { throw "Updater changed an installation through an ancestor junction." }
    Write-Output "Updater ancestor_junction_rejected=True"

    Write-Output "PASS"
}
finally {
    if ($hadKey) {
        if (Test-Path $backup) { & reg.exe import $backup 2>$null | Out-Null }
    }
    else {
        Remove-Item $keyPath -Recurse -Force -ErrorAction SilentlyContinue
    }
    $uninstallParent = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey("Software\Microsoft\Windows\CurrentVersion\Uninstall", $false)
    if ($null -ne $uninstallParent) {
        foreach ($name in $uninstallParent.GetSubKeyNames()) {
            if ($name.StartsWith("BalkanBlock-Uninstaller-Backup-", [StringComparison]::Ordinal)) {
                Remove-Item ("HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\" + $name) -Recurse -Force -ErrorAction SilentlyContinue
            }
        }
        $uninstallParent.Dispose()
    }
    if (Test-Path $testRoot) { Remove-TestTree $testRoot }
    foreach ($pattern in @($helperPattern, $cleanupPattern, $updaterPattern, $stagePattern, $backupPattern)) {
        Get-ChildItem -LiteralPath ([IO.Path]::GetTempPath()) -Filter $pattern -File -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
        Get-ChildItem -LiteralPath ([IO.Path]::GetTempPath()) -Filter $pattern -Directory -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
    }
    foreach ($path in @($dummySource, $dummyGame, (Join-Path $artifacts "update-new-file.txt"), (Join-Path $artifacts "update-version.txt"), (Join-Path $artifacts "update-manifest.txt"), (Join-Path $artifacts "update-escape.txt"), $backup)) {
        if (Test-Path $path) { Remove-Item $path -Force -ErrorAction SilentlyContinue }
    }
}
