$ErrorActionPreference="Stop"
$dir = "D:\KSP FEAT\Kerbal Space Program\KSP_x64_Data\Managed"
$asm = [Reflection.Assembly]::LoadFrom("$dir\Assembly-CSharp.dll")
$t = $asm.GetType("Part")
"== methods with Cost/Mass =="
$t.GetMethods([Reflection.BindingFlags]"Public,Instance,NonPublic") | Where-Object { $_.Name -match "Cost|Mass" } | ForEach-Object { "$($_.Name)($([string]::Join(",", ($_.GetParameters() | ForEach-Object { $_.ParameterType.Name }))))" }
