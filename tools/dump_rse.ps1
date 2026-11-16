$managed = "D:\KSP FEAT\Kerbal Space Program\KSP_x64_Data\Managed"
Get-ChildItem "$managed\UnityEngine*.dll" | ForEach-Object { [void][Reflection.Assembly]::LoadFrom($_.FullName) }
[void][Reflection.Assembly]::LoadFrom("$managed\Assembly-CSharp.dll")
$rse = [Reflection.Assembly]::LoadFrom("D:\KSP FEAT\Kerbal Space Program\GameData\RocketSoundEnhancement\Plugins\RocketSoundEnhancement.dll")
"ASM: " + $rse.GetName().Name + " " + $rse.GetName().Version
$rse.GetTypes() | Where-Object { $_.Name -match "Engine|SoundFX|ModuleRSE|Mixer" } | ForEach-Object { $_.FullName } | Select-Object -First 20
"--- fields of module types ---"
$t = $rse.GetTypes() | Where-Object { $_.Name -match "ModuleRSE|EngineSound" } | Select-Object -First 2
foreach ($x in $t) { "== " + $x.FullName; $x.GetFields() | Where-Object { $_.IsPublic } | ForEach-Object { "   " + $_.FieldType.Name + " " + $_.Name } | Select-Object -First 15 }
