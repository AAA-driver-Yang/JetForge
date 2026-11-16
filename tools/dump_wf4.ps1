$m = "D:\KSP FEAT\Kerbal Space Program\KSP_x64_Data\Managed"
Get-ChildItem $m -Filter "UnityEngine*.dll" | ForEach-Object { try { [Reflection.Assembly]::LoadFrom($_.FullName) | Out-Null } catch { } }
try { [Reflection.Assembly]::LoadFrom("$m\Assembly-CSharp.dll") | Out-Null } catch { }
[Reflection.Assembly]::LoadFrom("D:\KSP FEAT\Kerbal Space Program\GameData\Waterfall\Plugins\Waterfall.dll") | Out-Null
$t = [type]::GetType("Waterfall.ModuleWaterfallFX, Waterfall")
if ($t -eq $null) { $t = ([AppDomain]::CurrentDomain.GetAssemblies() | Where-Object { $_.GetName().Name -eq "Waterfall" }).GetType("Waterfall.ModuleWaterfallFX") }
"type = $($t.FullName)"
$bf = [Reflection.BindingFlags]"Instance,Public,NonPublic,DeclaredOnly"
foreach ($n in @("SetControllerValue","FindController","GetControllerNames","Start","OnLoad","Initialize")) {
  $mi = $t.GetMethod($n, $bf)
  if ($mi -eq $null) { "  $n : (none)"; continue }
  $body = $mi.GetMethodBody()
  if ($body -eq $null) { "  $n : no body"; continue }
  $il = $body.GetILAsByteArray()
  $hex = ($il | ForEach-Object { $_.ToString("x2") }) -join " "
  "  $n (len $($il.Length)): $hex"
}
