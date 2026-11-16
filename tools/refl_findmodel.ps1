# 反汇编 Part.FindModelTransform / FindModelTransforms，确认它搜的是哪个子树。
$ErrorActionPreference = "Stop"
$managed = "D:\KSP FEAT\Kerbal Space Program\KSP_x64_Data\Managed"
$asmPath = Join-Path $managed "Assembly-CSharp.dll"

# 先预加载所有 UnityEngine 程序集，否则 GetTypes 会因为缺少 UnityEngine.ParticleSystemModule 之类失败
Get-ChildItem $managed -Filter "UnityEngine*.dll" | ForEach-Object { try { [Reflection.Assembly]::LoadFrom($_.FullName) | Out-Null } catch { } }

$asm = [Reflection.Assembly]::LoadFrom($asmPath)
$t = $asm.GetType("Part")
"类型：$($t.FullName)"

function Dump-IL($mi) {
    "=== $($mi.Name) ==="
    $body = $mi.GetMethodBody()
    if ($body -eq $null) { "  (无方法体)"; return }
    $il = $body.GetILAsByteArray()
    $i = 0
    $mod = $mi.Module
    while ($i -lt $il.Length) {
        $op = $il[$i]
        $start = $i
        $i++
        $name = $null; $operand = ""
        # 只用最小的表：call/callvirt/ldstr/ldfld 等，遇到不认识的按字节长度猜
        switch ($op) {
            0x28 { $token = [BitConverter]::ToInt32($il, $i); $i += 4; try { $m = $mod.ResolveMethod($token); $name = "call"; $operand = $m.DeclaringType.Name + "::" + $m.Name } catch { $name = "call"; $operand = "token $token" } }
            0x6F { $token = [BitConverter]::ToInt32($il, $i); $i += 4; try { $m = $mod.ResolveMethod($token); $name = "callvirt"; $operand = $m.DeclaringType.Name + "::" + $m.Name } catch { $name = "callvirt"; $operand = "token $token" } }
            0x72 { $token = [BitConverter]::ToInt32($il, $i); $i += 4; try { $name = "ldstr"; $operand = '"' + $mod.ResolveString($token) + '"' } catch { $name = "ldstr"; $operand = "token $token" } }
            0x7B { $token = [BitConverter]::ToInt32($il, $i); $i += 4; try { $f = $mod.ResolveField($token); $name = "ldfld"; $operand = $f.DeclaringType.Name + "::" + $f.Name } catch { $name = "ldfld"; $operand = "token $token" } }
            0x7E { $token = [BitConverter]::ToInt32($il, $i); $i += 4; try { $f = $mod.ResolveField($token); $name = "ldsfld"; $operand = $f.DeclaringType.Name + "::" + $f.Name } catch { $name = "ldsfld"; $operand = "token $token" } }
            0x2A { $name = "ret" }
            0x02 { $name = "ldarg.0" }
            0x03 { $name = "ldarg.1" }
            0x14 { $name = "ldnull" }
            0x16 { $name = "ldc.i4.0" }
            0x17 { $name = "ldc.i4.1" }
            0x0A { $name = "stloc.0" }
            0x06 { $name = "ldloc.0" }
            0x2C { $name = "brfalse.s"; $operand = "offset " + $il[$i]; $i++ }
            0x2D { $name = "brtrue.s"; $operand = "offset " + $il[$i]; $i++ }
            0x3A { $name = "brfalse"; $i += 4 }
            0x38 { $name = "br"; $i += 4 }
            0x20 { $name = "ldc.i4"; $i += 4 }
            0x75 { $token = [BitConverter]::ToInt32($il, $i); $i += 4; $name = "newarr"; $operand = "token $token" }
            0xA2 { $token = [BitConverter]::ToInt32($il, $i); $i += 4; $name = "ldlen" }
            0x2B { $name = "br.s"; $operand = "offset " + $il[$i]; $i++ }
            0x26 { $name = "pop" }
            0x74 { $token = [BitConverter]::ToInt32($il, $i); $i += 4; try { $ty = $mod.ResolveType($token); $name = "castclass"; $operand = $ty.Name } catch { $name = "castclass" } }
            0x73 { $token = [BitConverter]::ToInt32($il, $i); $i += 4; try { $m = $mod.ResolveMethod($token); $name = "newobj"; $operand = $m.DeclaringType.Name + "::" + $m.Name } catch { $name = "newobj" } }
            default { $name = "op_0x{0:X2}" -f $op }
        }
        "  {0:X3}  {1,-12} {2}" -f $start, $name, $operand
    }
}

foreach ($n in @("FindModelTransform", "FindModelTransforms")) {
    $mi = $t.GetMethod($n, [Reflection.BindingFlags]::Public -bor [Reflection.BindingFlags]::Instance)
    if ($mi -eq $null) { "$n 没找到" } else { Dump-IL $mi }
}

"=== Part 类型里名字带 model 的字段/属性 ==="
$t.GetFields([Reflection.BindingFlags]::Public -bor [Reflection.BindingFlags]::Instance) | Where-Object { $_.Name -match "model" } | ForEach-Object { "  字段 " + $_.FieldType.Name + " " + $_.Name }
$t.GetProperties([Reflection.BindingFlags]::Public -bor [Reflection.BindingFlags]::Instance) | Where-Object { $_.Name -match "model" } | ForEach-Object { "  属性 " + $_.PropertyType.Name + " " + $_.Name }