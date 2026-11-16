$asm = [Reflection.Assembly]::LoadFrom($env:ASM)
$t = $asm.GetType("Part")
foreach($n in @("UpdateMass","SetMass","mass")){ $m = $t.GetMember($n, "Public,NonPublic,Instance") | Select-Object -First 3; foreach($x in $m){ "Part.$n -> $($x.MemberType)" } }
$im = $asm.GetType("IPartMassModifier"); if($im){ "IPartMassModifier methods:"; $im.GetMethods() | ForEach-Object { "  " + $_.Name + "(" + (($_.GetParameters() | ForEach-Object { $_.ParameterType.Name }) -join ",") + ") -> " + $_.ReturnType.Name } } else { "no IPartMassModifier" }
$ic = $asm.GetType("IPartCostModifier"); if($ic){ "IPartCostModifier methods:"; $ic.GetMethods() | ForEach-Object { "  " + $_.Name + "(" + (($_.GetParameters() | ForEach-Object { $_.ParameterType.Name }) -join ",") + ") -> " + $_.ReturnType.Name } }
