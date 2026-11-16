$ErrorActionPreference = "Stop"
$man = "D:\KSP FEAT\Kerbal Space Program\KSP_x64_Data\Managed"
Get-ChildItem $man -Filter "UnityEngine*.dll" | ForEach-Object { [void][Reflection.Assembly]::LoadFrom($_.FullName) }
$asm = [Reflection.Assembly]::LoadFrom("$man\Assembly-CSharp.dll")
$t = $asm.GetType("ModuleEngines")
foreach ($n in @("GetCurrentThrust","GetMaxThrust")) {
  $m = $t.GetMethod($n, [Reflection.BindingFlags]"Instance,Public,NonPublic")
  $il = $m.GetMethodBody().GetILAsByteArray()
  Write-Output ("=== " + $n + " len=" + $il.Length + " bytes=" + (($il | ForEach-Object { $_.ToString("X2") }) -join " "))
  $i = 0
  while ($i -lt $il.Length) {
    $op = $il[$i]
    if ($op -eq 0x28 -or $op -eq 0x6F -or $op -eq 0x7B -or $op -eq 0x7E) {
      $tok = [BitConverter]::ToInt32($il, $i+1)
      try { $mm = $t.Module.ResolveMember($tok); Write-Output ("  {0:X3} -> {1}::{2}" -f $i, $mm.DeclaringType.Name, $mm.Name) } catch { }
      $i += 5
    } else { $i += 1 }
  }
}
