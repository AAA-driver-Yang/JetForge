$managed = "D:\KSP FEAT\Kerbal Space Program\KSP_x64_Data\Managed"
Get-ChildItem "$managed\UnityEngine*.dll" | ForEach-Object { [void][Reflection.Assembly]::LoadFrom($_.FullName) }
[void][Reflection.Assembly]::LoadFrom("$managed\Assembly-CSharp.dll")
$rse = [Reflection.Assembly]::LoadFrom("D:\KSP FEAT\Kerbal Space Program\GameData\RocketSoundEnhancement\Plugins\RocketSoundEnhancement.dll")
$t = $rse.GetType("RocketSoundEnhancement.PartModules.RSE_Engines")
"BASE: " + $t.BaseType.FullName
$t.GetFields([Reflection.BindingFlags]::Instance -bor [Reflection.BindingFlags]::Public) | ForEach-Object { "  f " + $_.FieldType.Name + " " + $_.Name }
$t.GetMethods([Reflection.BindingFlags]::Instance -bor [Reflection.BindingFlags]::Public -bor [Reflection.BindingFlags]::DeclaredOnly) | ForEach-Object { "  m " + $_.Name }
"--- KSPModule base attrs ---"
$t.GetCustomAttributes($false) | ForEach-Object { "  a " + $_.GetType().Name }
