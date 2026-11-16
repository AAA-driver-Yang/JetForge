$ErrorActionPreference = "Stop"
$man = "D:\KSP FEAT\Kerbal Space Program\KSP_x64_Data\Managed"
Get-ChildItem $man -Filter "UnityEngine*.dll" | ForEach-Object { [void][Reflection.Assembly]::LoadFrom($_.FullName) }
[void][Reflection.Assembly]::LoadFrom("$man\Assembly-CSharp.dll")
$wf = [Reflection.Assembly]::LoadFrom("D:\KSP FEAT\Kerbal Space Program\GameData\RocketSoundEnhancement\Plugins\RocketSoundEnhancement.dll")
foreach ($tn in @("RocketSoundEnhancement.SoundLayer","RocketSoundEnhancement.RSE_Module")) {
  $t = $wf.GetType($tn); if ($t -eq $null) { Write-Output "MISS $tn"; continue }
  Write-Output "=== $tn"
  foreach ($f in $t.GetFields([Reflection.BindingFlags]"Instance,Public,NonPublic")) { Write-Output ("  F " + $f.FieldType.Name + " " + $f.Name) }
  foreach ($p in $t.GetProperties([Reflection.BindingFlags]"Instance,Public,NonPublic")) { Write-Output ("  P " + $p.PropertyType.Name + " " + $p.Name) }
}
