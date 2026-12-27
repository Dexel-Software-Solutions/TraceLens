[CmdletBinding()]
param([switch]$LiveTest)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'

function Invoke-WindowCheck([string]$Argument) {
    $job = Start-Process -FilePath '.\TraceLens.exe' -ArgumentList $Argument -WindowStyle Hidden -PassThru
    try {
        if (-not $job.WaitForExit(45000)) {
            $job.Kill()
            throw "Window test timed out ($Argument)"
        }
        if ($job.ExitCode -ne 0) { throw "Window check $Argument failed with code $($job.ExitCode)" }
    } finally {
        $job.Dispose()
    }
}

Push-Location -LiteralPath $PSScriptRoot
try {
    if (-not (Test-Path -LiteralPath $compiler)) { throw 'Windows x64 with .NET Framework 4.8 is required.' }
    $common = (Get-ChildItem 'src\Core\*.cs', 'tests\Checks.cs').FullName
    $desktop = (Get-ChildItem 'src\Desktop\*.cs', 'tests\WindowChecks.cs').FullName
    $options = '/nologo', '/warnaserror+', '/optimize+', '/platform:x64', '/codepage:65001'

    & $compiler @options /target:exe /out:tracelens-cli.exe $common src\Cli\Cli.cs
    if ($LASTEXITCODE -ne 0) { throw 'CLI compilation failed' }

    & $compiler @options /target:winexe /win32icon:src\Desktop\TraceLens.ico /out:TraceLens.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll $common $desktop
    if ($LASTEXITCODE -ne 0) { throw 'Desktop compilation failed' }

    .\tracelens-cli.exe --test
    if ($LASTEXITCODE -ne 0) { throw 'Analysis checks failed' }
    & .\tests\CliContract.ps1
    Invoke-WindowCheck '--test'
    Invoke-WindowCheck '--ui-test'
    if ($LiveTest) { Invoke-WindowCheck '--live-test' }
    Write-Output 'TraceLens build and checks passed.'
} finally {
    Pop-Location
}
