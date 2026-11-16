$m = "D:\KSP FEAT\Kerbal Space Program\KSP_x64_Data\Managed"
Get-ChildItem $m -Filter "UnityEngine*.dll" | ForEach-Object { try { [Reflection.Assembly]::LoadFrom($_.FullName) | Out-Null } catch { } }
try { [Reflection.Assembly]::LoadFrom("$m\Assembly-CSharp.dll") | Out-Null } catch { }
$a = [Reflection.Assembly]::LoadFrom("D:\KSP FEAT\Kerbal Space Program\GameData\Waterfall\Plugins\Waterfall.dll")
$bf = [Reflection.BindingFlags]"Instance,Public,NonPublic,DeclaredOnly"
$t = $a.GetType("Waterfall.ModuleWaterfallFX")
"--- ModuleWaterfallFX properties ---"
$t.GetProperties($bf) | ForEach-Object { "$($_.PropertyType.Name) $($_.Name) get=$($_.CanRead) set=$($_.CanWrite)" }
"--- fields ---"
$t.GetFields($bf) | ForEach-Object { "$($_.FieldType.Name) $($_.Name)" }
$c = $a.GetType("Waterfall.WaterfallController")
"--- WaterfallController ---"
$c.GetProperties($bf) | ForEach-Object { "$($_.PropertyType.Name) $($_.Name)" }
$c.GetFields($bf) | ForEach-Object { "$($_.FieldType.Name) $($_.Name)" }
