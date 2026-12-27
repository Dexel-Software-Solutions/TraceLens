[CmdletBinding()]
param([string]$Baseline)

# Exercise the executable boundary with local test vectors only.
$ErrorActionPreference = 'Stop'
$cli = Join-Path $PSScriptRoot '..\tracelens-cli.exe'
$fixture = Join-Path ([IO.Path]::GetTempPath()) ('tracelens-' + [guid]::NewGuid().ToString('N') + '.pcap')
$hex = 'd4c3b2a1020004000000000000000000ffff000065000000'
$hex += '01000000000000002800000028000000450000280000000040060000c0000201c0000202123401bbffffffff000000005002ffff00000000'
for ($i = 1; $i -le 8; $i++) {
    $hex += $i.ToString('X2') + '000000000000002900000029000000450000290000000040060000c0000201c0000202123401bb'
    $hex += $i.ToString('X8') + '000000015010ffff0000000000'
}
$bytes = for ($i = 0; $i -lt $hex.Length; $i += 2) { [Convert]::ToByte($hex.Substring($i,2),16) }

function Test-Report([string[]]$Arguments, [int]$ExpectedCode, [string]$Pattern) {
    $output = & $cli @Arguments
    $code = $LASTEXITCODE
    if ($code -ne $ExpectedCode -or ($output -join ' ') -notmatch $Pattern) {
        throw "Unexpected report or exit code $code for $Arguments"
    }
    if ($Baseline) {
        $prior = & $Baseline @Arguments
        if ($LASTEXITCODE -ne $code -or ($prior -join '|') -cne ($output -join '|')) {
            throw "Baseline mismatch for $Arguments"
        }
    }
}

try {
    [IO.File]::WriteAllBytes($fixture, [byte[]]$bytes)
    Test-Report @($fixture) 0 'No SYN reply'
    Test-Report @($fixture, '--gate') 2 'H0001:4660'
    Test-Report @($fixture, '--incidents') 0 'peak_bits_per_second'
    Test-Report @('--compare', $fixture, $fixture) 3 'Small sample'
    Test-Report @('--path', $fixture, $fixture) 0 ',8,0,0,0,0,0'
    Write-Output 'Five CLI contract checks passed.'
} finally {
    if (Test-Path -LiteralPath $fixture) { Remove-Item -LiteralPath $fixture }
}
# A review or quality code from a successful contract must not fail a CI shell.
exit 0

