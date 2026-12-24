param([int]$Ticks = 80, [int]$Warmup = 8, [int]$Trials = 3, [switch]$PhaseOnly)
$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath (Join-Path $PSScriptRoot '../..')
try {
    $env:DOTNET_TieredCompilation = '0'
    $project = Join-Path $PSScriptRoot 'Bench.csproj'
    $prepare = Join-Path $PSScriptRoot 'prepare.py'
    if (!$PhaseOnly) {
        python $prepare
        if ($LASTEXITCODE -ne 0) { throw 'Benchmark preparation failed.' }
        dotnet build $project -c Release -clp:ErrorsOnly
        if ($LASTEXITCODE -ne 0) { throw 'Benchmark build failed.' }
    }
    $binary = Join-Path $PSScriptRoot 'bin/Release/net11.0/Bench.dll'
    $variants = 'current', 'walk', 'shared'
    for ($trial = 0; !$PhaseOnly -and $trial -lt $Trials; $trial++) {
        for ($offset = 0; $offset -lt $variants.Length; $offset++) {
            $v = $variants[($trial + $offset) % $variants.Length]
            $file = Join-Path $PSScriptRoot "$v-$trial.csv"
            dotnet $binary $v $Ticks $Warmup | Set-Content -LiteralPath $file -Encoding utf8
            if ($LASTEXITCODE -ne 0) { throw "Timing run failed for $v trial $trial." }
            $last = Get-Content -LiteralPath $file -Tail 1
            Write-Output "$v trial $trial $last"
        }
    }
    python $prepare --phase-timing
    if ($LASTEXITCODE -ne 0) { throw 'Phase benchmark preparation failed.' }
    $phasePath = Join-Path $PSScriptRoot 'bin/phase'
    dotnet build $project -c Release -o $phasePath -clp:ErrorsOnly
    if ($LASTEXITCODE -ne 0) { throw 'Phase benchmark build failed.' }
    $binary = Join-Path $phasePath 'Bench.dll'
    foreach ($v in $variants) {
        $file = Join-Path $PSScriptRoot "$v-counts.csv"
        dotnet $binary $v $Ticks $Warmup counts | Set-Content -LiteralPath $file -Encoding utf8
        if ($LASTEXITCODE -ne 0) { throw "Count run failed for $v." }
        Write-Output "$v counts complete"
    }
}
finally { Pop-Location }

