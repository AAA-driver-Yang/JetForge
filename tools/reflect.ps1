$m = "D:\KSP FEAT\Kerbal Space Program\KSP_x64_Data\Managed"
[Reflection.Assembly]::LoadFrom("$m\UnityEngine.CoreModule.dll") | Out-Null
$a = [Reflection.Assembly]::LoadFrom("$m\Assembly-CSharp.dll")
$t = $a.GetType("ModuleEngines")
"TYPE: " + $t.FullName
"--- virtual methods (declared) ---"
$t.GetMethods([Reflection.BindingFlags]"Public,Instance,DeclaredOnly") |
    Where-Object { $_.IsVirtual } |
    ForEach-Object { $_.ReturnType.Name + " " + $_.Name + "(" + (($_.GetParameters() | ForEach-Object { $_.ParameterType.Name + " " + $_.Name }) -join ", ") + ")" }
"--- fields (declared, public+nonpublic) ---"
$t.GetFields([Reflection.BindingFlags]"Instance,DeclaredOnly,Public,NonPublic") |
    ForEach-Object { $_.FieldType.Name + " " + $_.Name }
"--- base ---"
$t.BaseType.FullName