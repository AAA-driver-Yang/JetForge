$dir = "D:\KSP FEAT\Kerbal Space Program\KSP_x64_Data\Managed"
Get-ChildItem "$dir\UnityEngine*.dll" | ForEach-Object { try { [void][Reflection.Assembly]::LoadFrom($_.FullName) } catch {} }
$asm = [Reflection.Assembly]::LoadFrom("$dir\Assembly-CSharp.dll")
$t = $asm.GetType("ModuleEngines")
$flags = [Reflection.BindingFlags]"Public,NonPublic,Instance,DeclaredOnly"
"== ModuleEngines =="
foreach ($f in $t.GetFields($flags)) {
  $at = $f.GetCustomAttributes($asm.GetType("KSPField"), $true)
  if ($at.Length -gt 0) { "{0} | {1} | gui={2}/{3}" -f $f.Name, $at[0].guiName, $at[0].guiActive, $at[0].guiActiveEditor }
}
$t2 = $asm.GetType("ModuleEnginesFX")
if ($t2) { "== ModuleEnginesFX ==" ; foreach ($f in $t2.GetFields($flags)) { $at = $f.GetCustomAttributes($asm.GetType("KSPField"), $true); if ($at.Length -gt 0) { "{0} | {1} | gui={2}/{3}" -f $f.Name, $at[0].guiName, $at[0].guiActive, $at[0].guiActiveEditor } } }
