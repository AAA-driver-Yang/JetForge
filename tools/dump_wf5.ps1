$ErrorActionPreference = "Stop"
$man = "D:\KSP FEAT\Kerbal Space Program\KSP_x64_Data\Managed"
Get-ChildItem "$man\UnityEngine*.dll" | ForEach-Object { [void][Reflection.Assembly]::LoadFrom($_.FullName) }
[void][Reflection.Assembly]::LoadFrom("$man\Assembly-CSharp.dll")
$wf = [Reflection.Assembly]::LoadFrom("D:\KSP FEAT\Kerbal Space Program\GameData\Waterfall\Plugins\Waterfall.dll")
foreach ($n in @("Waterfall.WaterfallEffect","Waterfall.ModuleWaterfallFX")) {
  $t = $wf.GetType($n); if ($t -eq $null) { "MISSING $n"; continue }
  "=== $n ==="
  $t.GetMethods([Reflection.BindingFlags]"Instance,Public,NonPublic,DeclaredOnly") | Where-Object { $_.Name -match "Enable|Disable|Active|Hide|Show|Visible|Set" } | ForEach-Object { "  " + $_.ReturnType.Name + " " + $_.Name + "(" + (($_.GetParameters() | ForEach-Object { $_.ParameterType.Name }) -join ",") + ")" }
  $t.GetFields([Reflection.BindingFlags]"Instance,Public,NonPublic,DeclaredOnly") | ForEach-Object { "  f " + $_.FieldType.Name + " " + $_.Name }
}
