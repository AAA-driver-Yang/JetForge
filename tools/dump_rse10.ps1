$ErrorActionPreference = "Stop"
$man = "D:\KSP FEAT\Kerbal Space Program\KSP_x64_Data\Managed"
Get-ChildItem $man -Filter "UnityEngine*.dll" | ForEach-Object { [void][Reflection.Assembly]::LoadFrom($_.FullName) }
[void][Reflection.Assembly]::LoadFrom("$man\Assembly-CSharp.dll")
$asm = [Reflection.Assembly]::LoadFrom("D:\KSP FEAT\Kerbal Space Program\GameData\RocketSoundEnhancement\Plugins\RocketSoundEnhancement.dll")
$t = $asm.GetTypes() | Where-Object { $_.Name -eq "RSE_Engines" } | Select-Object -First 1
$m = $t.GetMethod("LateUpdate", [Reflection.BindingFlags]"Instance,Public,NonPublic")
$il = $m.GetMethodBody().GetILAsByteArray()
$i = 0
while ($i -lt $il.Length) {
  $start = $i
  $op = $il[$i]
  $name = $null; $operand = ""
  if ($op -eq 0x28 -or $op -eq 0x6F -or $op -eq 0x73) {
    $tok = [BitConverter]::ToInt32($il, $i+1)
    try { $mm = $t.Module.ResolveMember($tok); $name = "call " + $mm.DeclaringType.Name + "::" + $mm.Name } catch { $name = "call <tok>" }
    $i += 5
  } elseif ($op -ge 0x7B -and $op -le 0x7E -or $op -eq 0x80) {
    $tok = [BitConverter]::ToInt32($il, $i+1)
    try { $mm = $t.Module.ResolveMember($tok); $name = "field " + $mm.Name } catch { $name = "field <tok>" }
    $i += 5
  } elseif ($op -eq 0xFE) { $name = "two-byte"; $i += 2 }
  elseif ($op -eq 0x20) { $name = "ldc.i4 " + [BitConverter]::ToInt32($il, $i+1); $i += 5 }
  elseif ($op -eq 0x22 -or $op -eq 0x23) { $name = "ldc.r " + [BitConverter]::ToSingle($il, $i+1); $i += 5 }
  elseif ($op -eq 0x2B -or $op -eq 0x2C) { $name = "br"; $i += 2 }
  elseif ($op -ge 0x2D -and $op -le 0x37) { $name = "brcmp"; $i += 2 }
  elseif ($op -eq 0x02) { $name = "ldarg.0"; $i += 1 }
  elseif ($op -eq 0x03) { $name = "ldarg.1"; $i += 1 }
  elseif ($op -eq 0x04) { $name = "ldarg.2"; $i += 1 }
  elseif ($op -eq 0x05) { $name = "ldarg.3"; $i += 1 }
  elseif ($op -eq 0x16) { $name = "ldc.i4.0"; $i += 1 }
  elseif ($op -eq 0x17) { $name = "ldc.i4.1"; $i += 1 }
  elseif ($op -eq 0x18) { $name = "ldc.i4.2"; $i += 1 }
  elseif ($op -eq 0x19) { $name = "ldc.i4.3"; $i += 1 }
  elseif ($op -eq 0x1A) { $name = "ldc.i4.4"; $i += 1 }
  elseif ($op -eq 0x1B) { $name = "ldc.i4.5"; $i += 1 }
  elseif ($op -eq 0x0A) { $name = "stloc.0"; $i += 1 }
  elseif ($op -eq 0x0B) { $name = "stloc.1"; $i += 1 }
  elseif ($op -eq 0x0C) { $name = "stloc.2"; $i += 1 }
  elseif ($op -eq 0x0D) { $name = "stloc.3"; $i += 1 }
  elseif ($op -eq 0x06) { $name = "ldloc.0"; $i += 1 }
  elseif ($op -eq 0x07) { $name = "ldloc.1"; $i += 1 }
  elseif ($op -eq 0x08) { $name = "ldloc.2"; $i += 1 }
  elseif ($op -eq 0x09) { $name = "ldloc.3"; $i += 1 }
  else { $name = ("opcode 0x{0:X2}" -f $op); $i += 1 }
  if ($name) { Write-Output ("{0:X4}  {1}" -f $start, $name) }
}
