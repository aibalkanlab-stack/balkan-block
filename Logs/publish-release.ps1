param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$Repo = "",
    [switch]$SkipInstaller,
    [switch]$SkipRelease
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$build = Join-Path $root "Builds\BalkanBlock-Windows"
$zip = Join-Path $root "Builds\BalkanBlock-Windows.zip"
$json = Join-Path $root "Builds\version.json"

if (-not (Test-Path (Join-Path $build "BalkanBlock.exe"))) { throw "Nema Windows builda u $build." }

function New-Zip([string]$source, [string]$destination) {
    if (Test-Path $destination) { Remove-Item $destination -Force }
    $sevenZip = "C:\Program Files\7-Zip\7z.exe"
    if (Test-Path $sevenZip) {
        & $sevenZip a -tzip -mx=5 $destination "$source\*" | Out-Null
    }
    else {
        Compress-Archive -Path "$source\*" -DestinationPath $destination -CompressionLevel Optimal -Force
    }
}

Set-Content (Join-Path $build "version.txt") $Version -NoNewline
if ($Repo) {
    Set-Content (Join-Path $build "update-url.txt") "https://github.com/$Repo/releases/latest/download/version.json" -NoNewline
}

New-Zip $build $zip
$sha = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
$url = if ($Repo) { "https://github.com/$Repo/releases/download/v$Version/BalkanBlock-Windows.zip" } else { "URL-DODAJ-RUCNO" }
$release = [ordered]@{ version = $Version; url = $url; sha256 = $sha }
Set-Content $json ($release | ConvertTo-Json -Compress) -NoNewline

if (-not $SkipInstaller) {
    $payload = Join-Path $root "Builds\payload.zip"
    New-Zip $build $payload
    $csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    if (-not (Test-Path $csc)) { throw "C# kompajler nije pronadjen: $csc" }
    Push-Location $root
    try {
        & $csc "@Logs\installer.rsp"
    }
    finally {
        Pop-Location
    }
    if ($LASTEXITCODE -ne 0) { throw "Instaler nije kompajliran." }
}

$gh = Get-Command gh -ErrorAction SilentlyContinue
if ($gh -and $Repo -and -not $SkipRelease) {
    & gh release create "v$Version" $zip $json --repo $Repo --title "Balkan Block v$Version" --notes "Automatsko azuriranje: instalirane igre same prelaze na ovu verziju."
    if ($LASTEXITCODE -ne 0) { throw "GitHub release nije kreiran." }
    Write-Output "Release v$Version objavljen na github.com/$Repo"
}
elseif ($SkipRelease) {
    Write-Output "Release fajlovi spremni (GitHub publish preskocen):"
    Write-Output "  $zip"
    Write-Output "  $json"
}
else {
    Write-Output "Release fajlovi spremni:"
    Write-Output "  $zip"
    Write-Output "  $json"
    if (-not $Repo) {
        Write-Output "Proslijedi -Repo vlasnik/ime-repoa za automatski upload."
    }
    else {
        Write-Output "gh CLI nije dostupan - rucno upload-uj oba fajla u GitHub Release v$Version na github.com/${Repo}"
    }
}
