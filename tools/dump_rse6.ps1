$ErrorActionPreference='Stop'
$man='D:\KSP FEAT\Kerbal Space Program\KSP_x64_Data\Managed'
Get-ChildItem "$man\UnityEngine*.dll" | ForEach-Object { [void][Reflection.Assembly]::LoadFrom($_.FullName) }
[void][Reflection.Assembly]::LoadFrom("$man\Assembly-CSharp.dll")
$asm=[Reflection.Assembly]::LoadFrom('D:\KSP FEAT\Kerbal Space Program\GameData\RocketSoundEnhancement\Plugins\RocketSoundEnhancement.dll')
$t=$asm.GetType('RocketSoundEnhancement.PartModules.RSE_Module')
"FIELDS:"; $t.GetFields([Reflection.BindingFlags]'Instance,Public,NonPublic') | % { "  {0} : {1}" -f $_.Name,$_.FieldType.Name }
"PROPS:"; $t.GetProperties([Reflection.BindingFlags]'Instance,Public,NonPublic') | % { "  {0} : {1}" -f $_.Name,$_.PropertyType.Name }
