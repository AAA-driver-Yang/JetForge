$m = "D:\KSP FEAT\Kerbal Space Program\KSP_x64_Data\Managed"
Get-ChildItem $m -Filter "UnityEngine*.dll" | ForEach-Object { try { [Reflection.Assembly]::LoadFrom($_.FullName) | Out-Null } catch { } }
try { [Reflection.Assembly]::LoadFrom("$m\Assembly-CSharp.dll") | Out-Null } catch { }
[Reflection.Assembly]::LoadFrom("D:\KSP FEAT\Kerbal Space Program\GameData\Waterfall\Plugins\Waterfall.dll") | Out-Null
$asm = ([AppDomain]::CurrentDomain.GetAssemblies() | Where-Object { $_.GetName().Name -eq "Waterfall" })
$t = $asm.GetType("Waterfall.WaterfallEffect")
"type = $($t.FullName)"
foreach ($f in $t.GetFields([Reflection.BindingFlags]"Instance,Public,NonPublic")) { "  field $($f.FieldType.Name) $($f.Name)" }
foreach ($p in $t.GetProperties([Reflection.BindingFlags]"Instance,Public,NonPublic")) { "  prop  $($p.PropertyType.Name) $($p.Name)" }
foreach ($mi in $t.GetMethods([Reflection.BindingFlags]"Instance,Public,NonPublic,DeclaredOnly")) { "  meth  $($mi.ReturnType.Name) $($mi.Name)($(($mi.GetParameters() | ForEach-Object { $_.ParameterType.Name }) -join ','))" }
