$man = "D:\KSP FEAT\Kerbal Space Program\KSP_x64_Data\Managed"
Get-ChildItem $man -Filter "UnityEngine*.dll" | ForEach-Object { [void][Reflection.Assembly]::LoadFrom($_.FullName) }
$a = [Reflection.Assembly]::LoadFrom("$man\Assembly-CSharp.dll")
$t = $a.GetType("FloatCurve")
Write-Output "=== FloatCurve"
foreach ($f in $t.GetFields([Reflection.BindingFlags]"Instance,Public,NonPublic")) { Write-Output ("  F " + $f.FieldType.Name + " " + $f.Name) }
foreach ($m in $t.GetMethods([Reflection.BindingFlags]"Instance,Public,NonPublic")) { if ($m.Name -match "Add|Eval|get_|set_") { Write-Output ("  M " + $m.ReturnType.Name + " " + $m.Name) } }
