$m = "D:\KSP FEAT\Kerbal Space Program\KSP_x64_Data\Managed"
Get-ChildItem $m -Filter "UnityEngine*.dll" | ForEach-Object { try { [Reflection.Assembly]::LoadFrom($_.FullName) | Out-Null } catch { } }
$a = [Reflection.Assembly]::LoadFrom("$m\Assembly-CSharp.dll")
$t = $a.GetType("ModuleGimbal")
if (-not $t) { "no ModuleGimbal"; exit }
$bf = [Reflection.BindingFlags]"Instance,Public,NonPublic,DeclaredOnly"
$t.GetFields($bf) | ForEach-Object { "  field: " + $_.FieldType.Name + " " + $_.Name }
$t.GetMethods($bf) | Where-Object { $_.Name -notmatch "^get_|^set_" } | ForEach-Object { "  method: " + $_.ReturnType.Name + " " + $_.Name + "(" + (($_.GetParameters() | ForEach-Object { $_.ParameterType.Name }) -join ", ") + ")" }
foreach ($n in @("Update")) {
  $mb = $t.GetMethods($bf) | Where-Object { $_.Name -eq $n } | Select-Object -First 1
  $bytes = $mb.GetMethodBody().GetILAsByteArray()
  "  --- $n IL len=$($bytes.Length) ---"
  $mod = $t.Module
  for ($i = 0; $i -le $bytes.Length - 4; $i++) {
    $tok = [BitConverter]::ToInt32($bytes, $i)
    $tag = $tok -band 0xff000000
    if ($tag -eq 0x70000000 -or $tag -eq 0x0a000000 -or $tag -eq 0x06000000 -or $tag -eq 0x04000000 -or $tag -eq 0x02000000) {
      try { "    ref: " + $mod.ResolveMember($tok).ToString() } catch { }
    }
  }
}
