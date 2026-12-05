$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$scriptPath = Join-Path $root "Logs\publish-release.ps1"
$testRoot = Join-Path $root "Artifacts\release-zip-test"
if (Test-Path $testRoot) { Remove-Item $testRoot -Recurse -Force }
New-Item -ItemType Directory -Path $testRoot | Out-Null

try {
    $source = Join-Path $testRoot "source"
    New-Item -ItemType Directory -Path $source | Out-Null
    Set-Content (Join-Path $source "file.txt") "test" -NoNewline
    $destination = Join-Path $testRoot "output.zip"
    $fakeSevenZip = Join-Path $testRoot "fake-7z.cmd"
    Set-Content $fakeSevenZip "@echo off`r`necho partial> `"%~4`"`r`nexit /b 7" -Encoding ASCII

    $tokens = $null
    $errors = $null
    $ast = [System.Management.Automation.Language.Parser]::ParseFile($scriptPath, [ref]$tokens, [ref]$errors)
    if ($errors.Count -gt 0) { throw ($errors | Out-String) }
    $function = $ast.Find({
        param($node)
        $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq "New-Zip"
    }, $true)
    if ($null -eq $function) { throw "New-Zip function not found." }
    Invoke-Expression $function.Extent.Text

    $failed = $false
    try {
        New-Zip $source $destination $fakeSevenZip
    }
    catch {
        $failed = $true
        if ($_.Exception.Message -notmatch "7-Zip") { throw }
    }

    if (-not $failed) { throw "New-Zip ignored a 7-Zip failure." }
    if (Test-Path $destination) { throw "New-Zip left a partial archive after failure." }
    Write-Output "PASS"
}
finally {
    if (Test-Path $testRoot) { Remove-Item $testRoot -Recurse -Force }
}
