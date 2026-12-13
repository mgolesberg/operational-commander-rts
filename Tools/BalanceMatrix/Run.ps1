# Run the headless gate using the same compiled Simulation as gameplay.
param()
$project = Join-Path $PSScriptRoot '../Sim/Sim.csproj'
dotnet run --project $project -- balance
exit $LASTEXITCODE
