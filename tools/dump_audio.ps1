$managed = "D:\KSP FEAT\Kerbal Space Program\KSP_x64_Data\Managed"
Get-ChildItem "$managed\UnityEngine*.dll" | ForEach-Object { [void][Reflection.Assembly]::LoadFrom($_.FullName) }
$asm = [Reflection.Assembly]::LoadFrom("$managed\Assembly-CSharp.dll")
$gd = $asm.GetType("GameDatabase")
$gd.GetMethods([Reflection.BindingFlags]::Public -bor [Reflection.BindingFlags]::Instance -bor [Reflection.BindingFlags]::Static) | Where-Object { $_.Name -match "Audio|Sound|Clip" } | ForEach-Object { "GD: " + $_.ReturnType.Name + " " + $_.Name + "(" + (($_.GetParameters() | ForEach-Object { $_.ParameterType.Name }) -join ",") + ")" }
$me = $asm.GetType("Part")
"Part props audio: " + (($me.GetProperties() | Where-Object { $_.Name -match "Audio|Sound" } | ForEach-Object { $_.Name }) -join ",")
"--- AudioSource in UnityEngine.AudioModule ---"
[Reflection.Assembly]::LoadFrom("$managed\UnityEngine.AudioModule.dll") | Out-Null
[UnityEngine.AudioSource].GetProperties() | ForEach-Object { "AS: " + $_.PropertyType.Name + " " + $_.Name }
