#requires -Version 7
<#
.SYNOPSIS
    Reads all types of a module DLL as the server's game does: with its own and Coop's DLLs, but without 0Harmony, which it can't find yet
    at that time. One type that needs Harmony ends the server, for example one with a value of Harmony's enum in a field or a table.
    Starts nothing. Exit code 0: all types load. 1: at least one doesn't.
    Not a unit test: Harmony finds a patch by the DLL's id, so a second copy of the DLL in the process breaks the patches of the other tests.
.PARAMETER Dll
    The module's DLL from Win64_Shipping_Server.
.PARAMETER Server
    The engine folder of the server it is for, with Coop in its Modules.
#>
[CmdletBinding()]
param([Parameter(Mandatory = $true)][string]$Dll, [Parameter(Mandatory = $true)][string]$Server)

$ErrorActionPreference = 'Stop'
$known = @{}
foreach ($file in Get-ChildItem "$Server\bin\Win64_Shipping_Server", "$Server\Modules" -Recurse -Filter *.dll) {
    if (-not $known.ContainsKey($file.BaseName)) { $known[$file.BaseName] = $file.FullName }
}
if (-not $known.Count) { "FAIL: no DLLs in $Server"; exit 1 }
$context = [Runtime.Loader.AssemblyLoadContext]::new('module')
$context.add_Resolving({ param($c, $name) if ($name.Name -ne '0Harmony' -and $known.ContainsKey($name.Name)) { $c.LoadFromAssemblyPath($known[$name.Name]) } })
$module = $context.LoadFromAssemblyPath((Convert-Path -LiteralPath $Dll))
try { "PASS: all $($module.GetTypes().Count) types load without Harmony"; exit 0 }
catch {
    $e = $_.Exception.InnerException ?? $_.Exception
    "FAIL: $(@($e.Types | Where-Object { $_ }).Count) of $(@($e.Types).Count) types load: $(($e.LoaderExceptions.Message | Select-Object -Unique) -join '; ')"
    exit 1
}
