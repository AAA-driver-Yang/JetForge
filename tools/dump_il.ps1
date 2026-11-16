$m = "D:\KSP FEAT\Kerbal Space Program\KSP_x64_Data\Managed"
Get-ChildItem $m -Filter "UnityEngine*.dll" | ForEach-Object { try { [Reflection.Assembly]::LoadFrom($_.FullName) | Out-Null } catch { } }
try { [Reflection.Assembly]::LoadFrom("$m\Assembly-CSharp.dll") | Out-Null } catch { }
$a = [Reflection.Assembly]::LoadFrom("D:\KSP FEAT\Kerbal Space Program\GameData\Waterfall\Plugins\Waterfall.dll")
$bf = [Reflection.BindingFlags]"Instance,Public,NonPublic,DeclaredOnly"
function Dump($t, $name) {
  $mb = $t.GetMethods($bf) | Where-Object { $_.Name -eq $name } | Select-Object -First 1
  if (-not $mb) { "  (" + $name + " not found)"; return }
  $bytes = $mb.GetMethodBody().GetILAsByteArray()
  "  --- $($t.Name).$name IL len=$($bytes.Length) ---"
  $mod = $t.Module
  $seen = @()
  for ($i = 0; $i -le $bytes.Length - 4; $i++) {
    $tok = [BitConverter]::ToInt32($bytes, $i)
    $tag = $tok -band 0xff000000
    if ($tag -eq 0x70000000 -or $tag -eq 0x0a000000 -or $tag -eq 0x06000000 -or $tag -eq 0x04000000 -or $tag -eq 0x02000000 -or $tag -eq 0x1b000000) {
      try {
        $mem = $mod.ResolveMember($tok)
        $s = $mem.ToString()
        if ($seen -notcontains $s) { $seen += $s; "    ref: " + $s }
      } catch { }
    }
  }
}
foreach ($n in @("Set","SetOverride","Update","get_overrideValue","set_overrideValue")) {
  "=== WaterfallController.$n ==="
  Dump ([Waterfall.WaterfallController]) $n
}
"=== WaterfallController all methods ==="
([Waterfall.WaterfallController]).GetMethods($bf) | Where-Object { $_.Name -notmatch "^get_|^set_" } | ForEach-Object { "  " + $_.ReturnType.Name + " " + $_.Name + "(" + (($_.GetParameters() | ForEach-Object { $_.ParameterType.Name }) -join ", ") + ")" }
