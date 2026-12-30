param(
    [string]$AssemblyPath = "",
    [string]$ManifestPath = "",
    [switch]$WriteObserved
)

$ErrorActionPreference = "Stop"

. (Join-Path $PSScriptRoot "resolve-game-path.ps1")
if ([string]::IsNullOrWhiteSpace($AssemblyPath)) {
    $AssemblyPath = (Resolve-TRGamePaths -AllowMissingBepInEx).AssemblyPath
}

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
if ([string]::IsNullOrWhiteSpace($ManifestPath)) {
    $ManifestPath = Join-Path $repoRoot "game-bindings.json"
}

if (-not (Test-Path -LiteralPath $ManifestPath)) {
    throw "Bindings manifest not found: $ManifestPath"
}
if (-not (Test-Path -LiteralPath $AssemblyPath)) {
    throw "Assembly not found: $AssemblyPath"
}

$manifest = Get-Content -LiteralPath $ManifestPath -Raw | ConvertFrom-Json
$assembly = [Reflection.Assembly]::LoadFrom($AssemblyPath)
$allFlags = [Reflection.BindingFlags]"Public,NonPublic,Static,Instance"
$declaredInstanceFlags = [Reflection.BindingFlags]"Public,NonPublic,Instance,DeclaredOnly"

$oneByteOpCodes = New-Object 'System.Reflection.Emit.OpCode[]' 256
$twoByteOpCodes = New-Object 'System.Reflection.Emit.OpCode[]' 256
foreach ($field in [System.Reflection.Emit.OpCodes].GetFields([Reflection.BindingFlags]"Public,Static")) {
    $op = [System.Reflection.Emit.OpCode]$field.GetValue($null)
    $value = ([int]$op.Value) -band 0xffff
    if ($value -lt 256) {
        $oneByteOpCodes[$value] = $op
    } elseif (($value -band 0xff00) -eq 0xfe00) {
        $twoByteOpCodes[$value -band 0xff] = $op
    }
}

function Get-TypeSafe {
    param([string]$TypeName)
    return $assembly.GetType($TypeName)
}

function Get-OperandSize {
    param(
        [System.Reflection.Emit.OperandType]$OperandType,
        [byte[]]$IL,
        [int]$Index
    )
    switch ($OperandType) {
        ([System.Reflection.Emit.OperandType]::InlineNone) { return 0 }
        ([System.Reflection.Emit.OperandType]::ShortInlineBrTarget) { return 1 }
        ([System.Reflection.Emit.OperandType]::ShortInlineI) { return 1 }
        ([System.Reflection.Emit.OperandType]::ShortInlineVar) { return 1 }
        ([System.Reflection.Emit.OperandType]::InlineVar) { return 2 }
        ([System.Reflection.Emit.OperandType]::InlineI) { return 4 }
        ([System.Reflection.Emit.OperandType]::InlineBrTarget) { return 4 }
        ([System.Reflection.Emit.OperandType]::InlineField) { return 4 }
        ([System.Reflection.Emit.OperandType]::InlineMethod) { return 4 }
        ([System.Reflection.Emit.OperandType]::InlineSig) { return 4 }
        ([System.Reflection.Emit.OperandType]::InlineString) { return 4 }
        ([System.Reflection.Emit.OperandType]::InlineTok) { return 4 }
        ([System.Reflection.Emit.OperandType]::InlineType) { return 4 }
        ([System.Reflection.Emit.OperandType]::ShortInlineR) { return 4 }
        ([System.Reflection.Emit.OperandType]::InlineI8) { return 8 }
        ([System.Reflection.Emit.OperandType]::InlineR) { return 8 }
        ([System.Reflection.Emit.OperandType]::InlineSwitch) { return 4 + ([BitConverter]::ToInt32($IL, $Index) * 4) }
        default { return 0 }
    }
}

function Test-MethodReferencesMember {
    param(
        [Reflection.MethodInfo]$Method,
        [string]$DeclaringTypeName,
        [string]$MemberName
    )
    $body = $Method.GetMethodBody()
    if ($body -eq $null) { return $false }

    $il = $body.GetILAsByteArray()
    $module = $Method.Module
    $index = 0
    while ($index -lt $il.Length) {
        $value = $il[$index++]
        if ($value -eq 0xfe) { $op = $twoByteOpCodes[$il[$index++]] }
        else { $op = $oneByteOpCodes[$value] }

        $operandStart = $index
        $operandSize = Get-OperandSize -OperandType $op.OperandType -IL $il -Index $operandStart

        if ($op.OperandType -in @(
            [System.Reflection.Emit.OperandType]::InlineField,
            [System.Reflection.Emit.OperandType]::InlineMethod,
            [System.Reflection.Emit.OperandType]::InlineTok
        )) {
            $member = $null
            try {
                $token = [BitConverter]::ToInt32($il, $operandStart)
                if ($op.OperandType -eq [System.Reflection.Emit.OperandType]::InlineField) {
                    $member = $module.ResolveField($token)
                } else {
                    $member = $module.ResolveMember($token)
                }
            } catch {}

            if ($member -and $member.DeclaringType -and $member.DeclaringType.Name -eq $DeclaringTypeName -and $member.Name -eq $MemberName) {
                return $true
            }
        }
        $index += $operandSize
    }
    return $false
}

function Test-MethodStoresField {
    param(
        [Reflection.MethodInfo]$Method,
        [string]$DeclaringTypeName,
        [string]$FieldName
    )
    $body = $Method.GetMethodBody()
    if ($body -eq $null) { return $false }

    $il = $body.GetILAsByteArray()
    $module = $Method.Module
    $index = 0
    while ($index -lt $il.Length) {
        $value = $il[$index++]
        if ($value -eq 0xfe) { $op = $twoByteOpCodes[$il[$index++]] }
        else { $op = $oneByteOpCodes[$value] }

        $operandStart = $index
        $operandSize = Get-OperandSize -OperandType $op.OperandType -IL $il -Index $operandStart

        if ($op -eq [System.Reflection.Emit.OpCodes]::Stfld) {
            $field = $null
            try { $field = $module.ResolveField([BitConverter]::ToInt32($il, $operandStart)) } catch {}
            if ($field -and $field.DeclaringType -and $field.DeclaringType.Name -eq $DeclaringTypeName -and $field.Name -eq $FieldName) {
                return $true
            }
        }
        $index += $operandSize
    }
    return $false
}

function Resolve-Binding {
    param($Binding)

    $type = Get-TypeSafe $Binding.type
    if (-not $type) {
        return [pscustomobject]@{ Found = $false; Symbol = "<type missing: $($Binding.type)>" }
    }

    switch ($Binding.strategy) {
        "static_field_of_type" {
            foreach ($f in $type.GetFields($allFlags)) {
                if ($f.IsStatic -and $f.FieldType.Name -eq $Binding.valueType) {
                    return [pscustomobject]@{ Found = $true; Symbol = $f.Name }
                }
            }
            return [pscustomobject]@{ Found = $false; Symbol = "<no static field of type $($Binding.valueType)>" }
        }

        "static_member_of_type" {
            foreach ($p in $type.GetProperties($allFlags)) {
                if ($p.PropertyType.Name -eq $Binding.valueType -and $p.GetMethod -and $p.GetMethod.IsStatic -and $p.GetIndexParameters().Count -eq 0) {
                    return [pscustomobject]@{ Found = $true; Symbol = $p.Name }
                }
            }
            foreach ($f in $type.GetFields($allFlags)) {
                if ($f.IsStatic -and $f.FieldType.Name -eq $Binding.valueType) {
                    return [pscustomobject]@{ Found = $true; Symbol = $f.Name }
                }
            }
            return [pscustomobject]@{ Found = $false; Symbol = "<no static member of type $($Binding.valueType)>" }
        }

        "instance_property_of_type" {
            $cur = $type
            $foundProps = @()
            while ($cur -and $cur.FullName -ne "System.Object") {
                foreach ($p in $cur.GetProperties($declaredInstanceFlags)) {
                    if ($p.PropertyType.Name -eq $Binding.valueType -and $p.GetMethod -and $p.GetIndexParameters().Count -eq 0) {
                        $foundProps += $p.Name
                    }
                }
                $cur = $cur.BaseType
            }
            if ($foundProps.Count -gt 0) {
                return [pscustomobject]@{ Found = $true; Symbol = ($foundProps -join ", ") }
            }
            return [pscustomobject]@{ Found = $false; Symbol = "<no instance prop of type $($Binding.valueType)>" }
        }

        "instance_field_of_type" {
            $cur = $type
            while ($cur) {
                foreach ($f in $cur.GetFields($declaredInstanceFlags)) {
                    if ($f.FieldType.Name -eq $Binding.valueType) {
                        return [pscustomobject]@{ Found = $true; Symbol = $f.Name }
                    }
                }
                $cur = $cur.BaseType
            }
            return [pscustomobject]@{ Found = $false; Symbol = "<no instance field of type $($Binding.valueType)>" }
        }

        "members" {
            $foundNames = @()
            $missingNames = @()
            foreach ($m in $Binding.members) {
                $ok = $false
                switch ($m.kind) {
                    "Field"    { $ok = @($type.GetFields($allFlags) | Where-Object { $_.Name -eq $m.name }).Count -gt 0 }
                    "Property" { $ok = @($type.GetProperties($allFlags) | Where-Object { $_.Name -eq $m.name }).Count -gt 0 }
                    "Method"   { $ok = @($type.GetMethods($allFlags) | Where-Object { $_.Name -eq $m.name }).Count -gt 0 }
                }
                if ($ok) { $foundNames += $m.name } else { $missingNames += "$($m.kind):$($m.name)" }
            }
            if ($missingNames.Count -eq 0) {
                return [pscustomobject]@{ Found = $true; Symbol = ($foundNames -join ", ") }
            }
            return [pscustomobject]@{ Found = $false; Symbol = "MISSING(" + ($missingNames -join ", ") + ")" }
        }

        "il_property_clamp4" {
            foreach ($prop in $type.GetProperties($declaredInstanceFlags)) {
                if ($prop.PropertyType -ne [int] -or $prop.GetIndexParameters().Count -ne 0) { continue }
                $getter = $prop.GetGetMethod($true)
                $setter = $prop.GetSetMethod($true)
                if (-not $getter -or -not $setter) { continue }
                $body = $setter.GetMethodBody()
                if ($body -eq $null) { continue }
                $il = $body.GetILAsByteArray()
                if ($il.Length -eq 0 -or $il.Length -gt 48) { continue }
                $hasFour = $false; $hasFive = $false
                foreach ($b in $il) {
                    if ($b -eq 0x1A) { $hasFour = $true }
                    elseif ($b -eq 0x1B) { $hasFive = $true }
                }
                if ($hasFour -and -not $hasFive) {
                    return [pscustomobject]@{ Found = $true; Symbol = $prop.Name }
                }
            }
            return [pscustomobject]@{ Found = $false; Symbol = "<no clamp-4 int property>" }
        }

        "item_factory_override" {
            $instType = Get-TypeSafe "ItemInstance"
            if (-not $instType) { return [pscustomobject]@{ Found = $false; Symbol = "<ItemInstance missing>" } }
            $resolved = @()
            foreach ($subName in $Binding.subtypes) {
                $sub = Get-TypeSafe $subName
                if (-not $sub) { return [pscustomobject]@{ Found = $false; Symbol = "<$subName missing>" } }
                $hit = $null
                foreach ($m in $type.GetMethods([Reflection.BindingFlags]"Public,Instance,DeclaredOnly")) {
                    if ($m.GetParameters().Length -ne 0 -or -not $m.IsVirtual) { continue }
                    if (-not $instType.IsAssignableFrom($m.ReturnType)) { continue }
                    $ov = $sub.GetMethod($m.Name, [Reflection.BindingFlags]"Public,Instance", $null, [Type[]]@(), $null)
                    if ($ov -and $ov.DeclaringType -ne $type) { $hit = $m.Name; break }
                }
                if (-not $hit) { return [pscustomobject]@{ Found = $false; Symbol = "<no override on $subName>" } }
                $resolved += "${subName}.${hit}()"
            }
            return [pscustomobject]@{ Found = $true; Symbol = ($resolved -join ", ") }
        }

        "item_clone_override" {
            $instType = Get-TypeSafe "ItemInstance"
            if (-not $instType) { return [pscustomobject]@{ Found = $false; Symbol = "<ItemInstance missing>" } }
            $resolved = @()
            foreach ($subName in $Binding.subtypes) {
                $sub = Get-TypeSafe $subName
                if (-not $sub) { return [pscustomobject]@{ Found = $false; Symbol = "<$subName missing>" } }
                $hit = $null
                foreach ($m in $type.GetMethods([Reflection.BindingFlags]"Public,Instance,DeclaredOnly")) {
                    if (-not $m.IsVirtual) { continue }
                    $ps = $m.GetParameters()
                    if ($ps.Length -ne 1 -or -not $instType.IsAssignableFrom($m.ReturnType)) { continue }
                    if (-not $ps[0].ParameterType.IsAssignableFrom($instType)) { continue }
                    $ov = $sub.GetMethod($m.Name, [Reflection.BindingFlags]"Public,Instance", $null, [Type[]]@($ps[0].ParameterType), $null)
                    if ($ov -and $ov.DeclaringType -ne $type) { $hit = $m.Name; break }
                }
                if (-not $hit) { return [pscustomobject]@{ Found = $false; Symbol = "<no clone override on $subName>" } }
                $resolved += "${subName}.${hit}(ItemInstance)"
            }
            return [pscustomobject]@{ Found = $true; Symbol = ($resolved -join ", ") }
        }

        "il_fuel_writers" {
            $names = @()
            foreach ($m in $type.GetMethods($declaredInstanceFlags)) {
                if ($m.ReturnType -ne [void]) { continue }
                $ps = $m.GetParameters()
                if ($ps.Length -ne 2 -or $ps[0].ParameterType -ne [int] -or $ps[1].ParameterType -ne [bool]) { continue }
                if (Test-MethodStoresField -Method $m -DeclaringTypeName $Binding.type -FieldName "fuel") {
                    $names += $m.Name
                }
            }
            if ($names.Count -gt 0) {
                return [pscustomobject]@{ Found = $true; Symbol = ("{0} target(s): {1}" -f $names.Count, (($names | Sort-Object) -join ", ")) }
            }
            return [pscustomobject]@{ Found = $false; Symbol = "<no fuel writers>" }
        }

        "il_well_water" {
            $names = @()
            foreach ($m in $type.GetMethods($declaredInstanceFlags)) {
                if ($m.ReturnType -ne [bool]) { continue }
                $ps = $m.GetParameters()
                if ($ps.Length -ne 1 -or $ps[0].ParameterType -ne [int]) { continue }
                if ((Test-MethodReferencesMember -Method $m -DeclaringTypeName "CommonReferences" -MemberName "bucketItem") -and
                    (Test-MethodReferencesMember -Method $m -DeclaringTypeName "CommonReferences" -MemberName "bucketOfWaterItem")) {
                    $names += $m.Name
                }
            }
            if ($names.Count -gt 0) {
                return [pscustomobject]@{ Found = $true; Symbol = ("{0} target(s): {1}" -f $names.Count, (($names | Sort-Object) -join ", ")) }
            }
            return [pscustomobject]@{ Found = $false; Symbol = "<no well water methods>" }
        }

        "il_crafter_bucket" {
            $names = @()
            foreach ($m in $type.GetMethods($declaredInstanceFlags)) {
                if ($m.ReturnType -ne [void]) { continue }
                $ps = $m.GetParameters()
                if ($ps.Length -ne 2 -or $ps[0].ParameterType -ne [int] -or $ps[1].ParameterType.Name -ne "ItemAmount") { continue }
                if (Test-MethodReferencesMember -Method $m -DeclaringTypeName "PlayerInventory" -MemberName "AddItems") {
                    $names += $m.Name
                }
            }
            if ($names.Count -gt 0) {
                return [pscustomobject]@{ Found = $true; Symbol = ("{0} target(s): {1}" -f $names.Count, (($names | Sort-Object) -join ", ")) }
            }
            return [pscustomobject]@{ Found = $false; Symbol = "<no crafter bucket methods>" }
        }

        default {
            return [pscustomobject]@{ Found = $false; Symbol = "<unknown strategy: $($Binding.strategy)>" }
        }
    }
}

Write-Host "Live assembly durable bindings audit" -ForegroundColor Cyan
Write-Host ("Manifest: {0} (Game v{1}, Mods v{2})" -f $ManifestPath, $manifest.supportedGameVersion, $manifest.modSuiteVersion) -ForegroundColor Cyan
Write-Host "Assembly: $AssemblyPath" -ForegroundColor Cyan
Write-Host ""

$broken = @()
$renamed = @()
$manifestChanged = $false

foreach ($b in $manifest.bindings) {
    $res = Resolve-Binding -Binding $b
    $prev = [string]$b.lastObservedSymbol

    if (-not $res.Found) {
        $broken += [pscustomobject]@{ Id = $b.id; Plugins = ($b.plugins -join ","); Type = $b.type; Detail = $res.Symbol }
        Write-Host ("[BROKEN]  {0,-32} | {1} -> {2}" -f $b.id, $b.type, $res.Symbol) -ForegroundColor Red
    } elseif (-not [string]::IsNullOrEmpty($prev) -and $prev -ne $res.Symbol) {
        $renamed += [pscustomobject]@{ Id = $b.id; From = $prev; To = $res.Symbol }
        Write-Host ("[HEALED]  {0,-32} | {1} -> {2} (was: {3})" -f $b.id, $b.type, $res.Symbol, $prev) -ForegroundColor Yellow
        if ($WriteObserved) {
            $b.lastObservedSymbol = $res.Symbol
            $manifestChanged = $true
        }
    } else {
        Write-Host ("[OK]      {0,-32} | {1} -> {2}" -f $b.id, $b.type, $res.Symbol) -ForegroundColor Green
        if ($WriteObserved -and $prev -ne $res.Symbol) {
            $b.lastObservedSymbol = $res.Symbol
            $manifestChanged = $true
        }
    }
}

if ($WriteObserved -and $manifestChanged -and $broken.Count -eq 0) {
    $jsonOut = $manifest | ConvertTo-Json -Depth 10
    Set-Content -LiteralPath $ManifestPath -Value $jsonOut -Encoding UTF8
    Write-Host ""
    Write-Host "Updated observed symbols in $ManifestPath" -ForegroundColor Cyan
}

Write-Host ""
$total = @($manifest.bindings).Count
$durableCount = @($manifest.bindings | Where-Object { $_.durable }).Count
if ($broken.Count -eq 0) {
    Write-Host ("All {0} bindings resolved ({1} auto-healing durable, {2} auto-adapted renames)." -f $total, $durableCount, $renamed.Count) -ForegroundColor Green
    exit 0
} else {
    Write-Host ("Broken bindings: {0} of {1}" -f $broken.Count, $total) -ForegroundColor Red
    foreach ($item in $broken) {
        Write-Host ("- {0} [{1}] ({2}): {3}" -f $item.Id, $item.Plugins, $item.Type, $item.Detail) -ForegroundColor Red
    }
    exit 1
}
