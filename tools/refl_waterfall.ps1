$m = "D:\KSP FEAT\Kerbal Space Program\KSP_x64_Data\Managed"
Get-ChildItem $m -Filter "UnityEngine*.dll" | ForEach-Object {
  try { [Reflection.Assembly]::LoadFrom($_.FullName) | Out-Null } catch { }
}
try { [Reflection.Assembly]::LoadFrom("$m\Assembly-CSharp.dll") | Out-Null } catch { }
$a = [Reflection.Assembly]::LoadFrom("D:\KSP FEAT\Kerbal Space Program\GameData\Waterfall\Plugins\Waterfall.dll")
$t = $a.GetType("Waterfall.WaterfallEffect")
"--- SetEnabled / SetControllerValue / FindEffect signatures ---"
$t.GetMethods([Reflection.BindingFlags]"Instance,Public,DeclaredOnly") | Where-Object { $_.Name -match "SetEnabled|SetControllerValue|FindEffect|get_FX" } | ForEach-Object {
  $_.ReturnType.Name + " " + $_.Name + "(" + (($_.GetParameters() | ForEach-Object { $_.ParameterType.Name + " " + $_.Name }) -join ", ") + ")"
}
$m2 = $a.GetType("Waterfall.ModuleWaterfallFX")
$m2.GetMethods([Reflection.BindingFlags]"Instance,Public,DeclaredOnly") | Where-Object { $_.Name -match "SetControllerValue|FindEffect|get_FX|get_Templates|FindController|get_Controllers" } | ForEach-Object {
  $_.ReturnType.Name + " " + $_.Name + "(" + (($_.GetParameters() | ForEach-Object { $_.ParameterType.Name + " " + $_.Name }) -join ", ") + ")"
}
"--- base class ---"
$m2.BaseType.FullName
"--- PartModule.Load/Start are from PartModule; check AddModule exists ---"
$pc = [Reflection.Assembly]::LoadFrom("$m\Assembly-CSharp.dll").GetType("Part")
$pc.GetMethods([Reflection.BindingFlags]"Instance,Public") | Where-Object { $_.Name -match "^AddModule|^GetModule" } | ForEach-Object {
  $_.ReturnType.Name + " " + $_.Name + "(" + (($_.GetParameters() | ForEach-Object { $_.ParameterType.Name + " " + $_.Name }) -join ", ") + ")"
}