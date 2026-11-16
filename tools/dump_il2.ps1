$m = "D:\KSP FEAT\Kerbal Space Program\KSP_x64_Data\Managed"
Get-ChildItem $m -Filter "UnityEngine*.dll" | ForEach-Object { try { [Reflection.Assembly]::LoadFrom($_.FullName) | Out-Null } catch { } }
try { [Reflection.Assembly]::LoadFrom("$m\Assembly-CSharp.dll") | Out-Null } catch { }
$a = [Reflection.Assembly]::LoadFrom("D:\KSP FEAT\Kerbal Space Program\GameData\Waterfall\Plugins\Waterfall.dll")
$bf = [Reflection.BindingFlags]"Instance,Public,NonPublic,DeclaredOnly"
$t = $a.GetType("Waterfall.WaterfallController")
foreach ($n in @("Update","Set","set_overrideValue")) {
  $mb = $t.GetMethods($bf) | Where-Object { $_.Name -eq $n } | Select-Object -First 1
  $b = $mb.GetMethodBody().GetILAsByteArray()
  "=== $n ==="
  (($b | ForEach-Object { $_.ToString("X2") }) -join " ")
}
