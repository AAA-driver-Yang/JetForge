$m = "D:\KSP FEAT\Kerbal Space Program\KSP_x64_Data\Managed"
Get-ChildItem $m -Filter "UnityEngine*.dll" | ForEach-Object {
  try { [Reflection.Assembly]::LoadFrom($_.FullName) | Out-Null } catch { }
}
try { [Reflection.Assembly]::LoadFrom("$m\Assembly-CSharp.dll") | Out-Null } catch { }
$a = [Reflection.Assembly]::LoadFrom("D:\KSP FEAT\Kerbal Space Program\GameData\Waterfall\Plugins\Waterfall.dll")
$bf = [Reflection.BindingFlags]"Instance,Public,NonPublic,DeclaredOnly"

"=== WaterfallEffect fields ==="
$t = $a.GetType("Waterfall.WaterfallEffect")
$t.GetFields($bf) | ForEach-Object { "F " + $_.FieldType.Name + " " + $_.Name }

"=== WaterfallEffect properties ==="
$t.GetProperties($bf) | ForEach-Object { "P " + $_.PropertyType.Name + " " + $_.Name + " set=" + $_.CanWrite }

"=== WaterfallEffect methods (DeclaredOnly) ==="
$t.GetMethods($bf) | Where-Object { $_.Name -notmatch "^get_|^set_" } | ForEach-Object {
  $_.ReturnType.Name + " " + $_.Name + "(" + (($_.GetParameters() | ForEach-Object { $_.ParameterType.Name + " " + $_.Name }) -join ", ") + ")"
}

"=== WaterfallController fields ==="
$c = $a.GetType("Waterfall.WaterfallController")
if ($c) {
  $c.GetFields($bf) | ForEach-Object { "F " + $_.FieldType.Name + " " + $_.Name }
  $c.GetMethods($bf) | Where-Object { $_.Name -notmatch "^get_|^set_" } | ForEach-Object {
    $_.ReturnType.Name + " " + $_.Name + "(" + (($_.GetParameters() | ForEach-Object { $_.ParameterType.Name + " " + $_.Name }) -join ", ") + ")"
  }
}

"=== types with FloatMaterial / Modifier in name ==="
$a.GetTypes() | Where-Object { $_.Name -match "Modifier|Float|Controller" } | ForEach-Object { $_.FullName }