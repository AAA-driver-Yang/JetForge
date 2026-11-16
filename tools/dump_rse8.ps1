$ErrorActionPreference = "Stop"
$man = "D:\KSP FEAT\Kerbal Space Program\KSP_x64_Data\Managed"
Get-ChildItem $man -Filter "UnityEngine*.dll" | ForEach-Object { [void][Reflection.Assembly]::LoadFrom($_.FullName) }
[void][Reflection.Assembly]::LoadFrom("$man\Assembly-CSharp.dll")
$wf = [Reflection.Assembly]::LoadFrom("D:\KSP FEAT\Kerbal Space Program\GameData\RocketSoundEnhancement\Plugins\RocketSoundEnhancement.dll")
$wf.GetTypes() | Where-Object { $_.Name -match "RSE|Module|Sound" } | ForEach-Object { Write-Output $_.FullName }
Write-Output "=== members of RSE_Engines"
$t = $wf.GetTypes() | Where-Object { $_.Name -eq "RSE_Engines" } | Select-Object -First 1
if ($t) { foreach ($f in $t.GetFields([Reflection.BindingFlags]"Instance,Public,NonPublic")) { Write-Output ("  F " + $f.FieldType.Name + " " + $f.Name) } }
