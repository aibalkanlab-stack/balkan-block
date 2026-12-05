$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$installer = Join-Path $root "Builds\BalkanBlock-Setup.exe"
$uninstaller = Join-Path $PSScriptRoot "test-mutex-uninstaller.exe"
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$mutexName = "Local\BalkanBlock-InstallMutation"

if (-not (Test-Path $installer)) { throw "Installer not found: $installer" }
& $csc /nologo /target:winexe /platform:x64 /optimize+ "/out:$uninstaller" (Join-Path $root "Logs\BalkanBlockUninstaller.cs") (Join-Path $root "Logs\BalkanBlockUpdater.cs") (Join-Path $root "Logs\WindowsPathSafety.cs") /reference:System.dll /reference:System.Windows.Forms.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

function Assert-WaitsForMutex([string]$file, [string]$arguments, [string]$label) {
    $mutex = [System.Threading.Mutex]::new($false, $mutexName)
    $null = $mutex.WaitOne()
    $process = $null
    try {
        $process = Start-Process -FilePath $file -ArgumentList $arguments -PassThru
        Start-Sleep -Milliseconds 1000
        if ($process.HasExited) { throw "$label did not wait for the installation mutex." }
        Write-Output "$label mutex_wait=True"
    }
    finally {
        $mutex.ReleaseMutex()
        $mutex.Dispose()
        if ($null -ne $process) {
            if (-not $process.WaitForExit(30000)) {
                $process.Kill()
                $process.WaitForExit()
                throw "$label did not exit after the mutex was released."
            }
            $process.Dispose()
        }
    }
}

Assert-WaitsForMutex $installer '/silent "C:/"' "Installer"
Assert-WaitsForMutex $uninstaller '/uninstall "C:/" /quiet' "Uninstaller"
$missingZip = Join-Path $PSScriptRoot ("missing-" + [Guid]::NewGuid().ToString("N") + ".zip")
$missingExe = Join-Path $PSScriptRoot "BalkanBlock.exe"
$updaterArguments = '/apply-update "' + $missingZip + '" "' + $PSScriptRoot + '" "' + $missingExe + '" -1 "' + ('0' * 64) + '" /quiet'
Assert-WaitsForMutex $uninstaller $updaterArguments "Updater"
Write-Output "PASS"
