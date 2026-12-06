# Runs the standing balance matrix (see README.md). Windows PowerShell 5.1:
# compiling the combat sources needs its built-in C# compiler.
# If the temp dir is not writable, set $env:OCP_PROBE_TEMP to a writable dir.
param()
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent (Split-Path -Parent $here)
if ($env:OCP_PROBE_TEMP) { $env:TEMP = $env:TMP = $env:OCP_PROBE_TEMP }
$files = @(
    "$here/Shim.cs",
    "$root/Assets/_Project/Scripts/Runtime/Combat/DirectFire.cs",
    "$root/Assets/_Project/Scripts/Runtime/Combat/DirectAim.cs",
    "$root/Assets/_Project/Scripts/Runtime/Combat/Flanking.cs",
    "$here/ProbeMatrix.cs"
)
$body = $files | ForEach-Object { (Get-Content $_) -notmatch '^\s*using\s' }
$src = "using System;`nusing System.Text;`nusing System.Globalization;`n" + ($body -join "`n")
Add-Type -TypeDefinition $src -Language CSharp
[OCP.BalanceMatrix]::Run()
