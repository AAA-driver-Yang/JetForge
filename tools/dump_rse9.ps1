$ErrorActionPreference = "Stop"
$man = "D:\KSP FEAT\Kerbal Space Program\KSP_x64_Data\Managed"
Get-ChildItem $man -Filter "UnityEngine*.dll" | ForEach-Object { [void][Reflection.Assembly]::LoadFrom($_.FullName) }
[void][Reflection.Assembly]::LoadFrom("$man\Assembly-CSharp.dll")
$asm = [Reflection.Assembly]::LoadFrom("D:\KSP FEAT\Kerbal Space Program\GameData\RocketSoundEnhancement\Plugins\RocketSoundEnhancement.dll")
$BF = [Reflection.BindingFlags]"Instance,Static,Public,NonPublic,DeclaredOnly"
$want = @("GetCurrentThrust","get_maxThrust","maxThrust","currentThrust","get_status","EngineIgnited","flameout","get_throttle","currentThrottle","requestedMassFlow","get_requestedThrust","Isp","spoolSpeed")
foreach ($t in $asm.GetTypes()) {
  foreach ($m in $t.GetMethods($BF)) {
    try { $body = $m.GetMethodBody() } catch { continue }
    if ($body -eq $null) { continue }
    $il = $body.GetILAsByteArray()
    $hits = @()
    $i = 0
    while ($i -lt $il.Length) {
      $op = $il[$i]
      # 只处理带 4 字节 token 的 opcode（0x28 call, 0x6F callvirt, 0x73 newobj, 0x7B ldfld, 0x7D stfld, 0x7E ldsfld, 0x80 stsfld）
      if ($op -eq 0x28 -or $op -eq 0x6F -or $op -eq 0x73 -or $op -eq 0x7B -or $op -eq 0x7D -or $op -eq 0x7E -or $op -eq 0x80) {
        $tok = [BitConverter]::ToInt32($il, $i+1)
        try {
          $mem = $t.Module.ResolveMember($tok)
          if ($mem -ne $null) {
            $n = $mem.Name
            foreach ($w in $want) { if ($n -like "*$w*") { $hits += ($mem.DeclaringType.Name + "::" + $n); break } }
          }
        } catch { }
        $i += 5
      } elseif ($op -eq 0xFE) { $i += 6 } else { $i += 1 }
    }
    if ($hits.Count -gt 0) {
      Write-Output ("[" + $t.Name + "." + $m.Name + "]")
      $hits | Select-Object -Unique | ForEach-Object { Write-Output ("   -> " + $_) }
    }
  }
}
