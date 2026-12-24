$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
& ./Prepare.ps1
function Build-Variant([string]$name, [string]$mode, [string]$counts) {
    dotnet build Bench.csproj -c Release -o "out/$name" "-p:BenchMode=$mode" "-p:CountMode=$counts" -clp:ErrorsOnly
    if ($LASTEXITCODE -ne 0) { throw "Failed to build $name" }
}

Build-Variant current '' ''
Build-Variant every-tick EVERY_TICK ''
Build-Variant current-counts '' COUNT_EVALUATIONS
Build-Variant every-tick-counts EVERY_TICK COUNT_EVALUATIONS
Build-Variant historical HISTORICAL ''

$env:DOTNET_TieredCompilation = '0'
function Run-Variant([string]$name, [string]$log) {
    dotnet "out/$name/Bench.dll" | Set-Content -LiteralPath "out/$log.csv" -Encoding UTF8
    if ($LASTEXITCODE -ne 0) { throw "Failed to run $name" }
}

Run-Variant current-counts current-counts
Run-Variant every-tick-counts every-tick-counts
$variants = 'current', 'every-tick', 'historical'
for ($trial = 0; $trial -lt 5; $trial++) {
    for ($offset = 0; $offset -lt $variants.Length; $offset++) {
        $name = $variants[($trial + $offset) % $variants.Length]
        Run-Variant $name "$name-$trial"
    }
    Write-Output "Timing trial $($trial + 1)/5 completed"
}
