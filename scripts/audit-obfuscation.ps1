param(
    [string]$AssemblyPath = "C:\Games\Steam\steamapps\common\Travellers Rest\Windows\TravellersRest_Data\Managed\Assembly-CSharp.dll"
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path -LiteralPath $AssemblyPath)) {
    throw "Assembly not found: $AssemblyPath"
}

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

function Test-MemberByName {
    param(
        [string]$TypeName,
        [string]$MemberName,
        [ValidateSet("Property", "Field", "Method")]
        [string]$MemberKind
    )

    $type = Get-TypeSafe $TypeName
    if (-not $type) { return $false }

    switch ($MemberKind) {
        "Property" { return @($type.GetProperties($allFlags) | Where-Object { $_.Name -eq $MemberName }).Count -gt 0 }
        "Field" { return @($type.GetFields($allFlags) | Where-Object { $_.Name -eq $MemberName }).Count -gt 0 }
        "Method" { return @($type.GetMethods($allFlags) | Where-Object { $_.Name -eq $MemberName }).Count -gt 0 }
    }
}

function Test-StaticMemberOfType {
    param(
        [string]$TypeName,
        [string]$ValueTypeName
    )

    $type = Get-TypeSafe $TypeName
    if (-not $type) { return $false }

    foreach ($prop in $type.GetProperties($allFlags)) {
        if ($prop.PropertyType.Name -eq $ValueTypeName -and $prop.GetMethod -and $prop.GetMethod.IsStatic -and $prop.GetIndexParameters().Count -eq 0) {
            return $true
        }
    }

    foreach ($field in $type.GetFields($allFlags)) {
        if ($field.FieldType.Name -eq $ValueTypeName -and $field.IsStatic) {
            return $true
        }
    }

    return $false
}

function Test-StaticFieldOfType {
    param(
        [string]$TypeName,
        [string]$ValueTypeName
    )

    $type = Get-TypeSafe $TypeName
    if (-not $type) { return $false }

    foreach ($field in $type.GetFields($allFlags)) {
        if ($field.FieldType.Name -eq $ValueTypeName -and $field.IsStatic) {
            return $true
        }
    }

    return $false
}

function Test-InstancePropertyOfType {
    param(
        [string]$TypeName,
        [string]$ValueTypeName
    )

    $type = Get-TypeSafe $TypeName
    if (-not $type) { return $false }

    return @(
        $type.GetProperties($allFlags) |
        Where-Object {
            $_.PropertyType.Name -eq $ValueTypeName -and
            $_.GetMethod -and
            -not $_.GetMethod.IsStatic -and
            $_.GetIndexParameters().Count -eq 0
        }
    ).Count -gt 0
}

function Test-InstanceFieldOfType {
    param(
        [string]$TypeName,
        [string]$ValueTypeName
    )

    $type = Get-TypeSafe $TypeName
    if (-not $type) { return $false }

    return @(
        $type.GetFields($allFlags) |
        Where-Object {
            $_.FieldType.Name -eq $ValueTypeName -and
            -not $_.IsStatic
        }
    ).Count -gt 0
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
        $value = $il[$index]
        $index++

        if ($value -eq 0xfe) {
            $op = $twoByteOpCodes[$il[$index]]
            $index++
        } else {
            $op = $oneByteOpCodes[$value]
        }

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

function Test-WellWaterTargets {
    $type = Get-TypeSafe "Well"
    if (-not $type) { return $false }

    foreach ($method in $type.GetMethods($declaredInstanceFlags)) {
        $parameters = $method.GetParameters()
        if ($method.ReturnType -ne [bool]) { continue }
        if ($parameters.Length -ne 1 -or $parameters[0].ParameterType -ne [int]) { continue }

        if ((Test-MethodReferencesMember -Method $method -DeclaringTypeName "CommonReferences" -MemberName "bucketItem") -and
            (Test-MethodReferencesMember -Method $method -DeclaringTypeName "CommonReferences" -MemberName "bucketOfWaterItem")) {
            return $true
        }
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
        $value = $il[$index]
        $index++

        if ($value -eq 0xfe) {
            $op = $twoByteOpCodes[$il[$index]]
            $index++
        } else {
            $op = $oneByteOpCodes[$value]
        }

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

function Get-FuelWriterCount {
    param([string]$TypeName)

    $type = Get-TypeSafe $TypeName
    if (-not $type) { return 0 }

    $count = 0
    foreach ($method in $type.GetMethods($declaredInstanceFlags)) {
        if ($method.ReturnType -ne [void]) { continue }
        $parameters = $method.GetParameters()
        if ($parameters.Length -ne 2) { continue }
        if ($parameters[0].ParameterType -ne [int] -or $parameters[1].ParameterType -ne [bool]) { continue }
        if (Test-MethodStoresField -Method $method -DeclaringTypeName $TypeName -FieldName "fuel") { $count++ }
    }
    return $count
}

function Test-ItemFactoryOverride {
    param([string]$ItemTypeName)

    $item = Get-TypeSafe "Item"
    $itemType = Get-TypeSafe $ItemTypeName
    $instanceType = Get-TypeSafe "ItemInstance"
    if (-not $item -or -not $itemType -or -not $instanceType) { return $false }

    foreach ($method in $item.GetMethods([Reflection.BindingFlags]"Public,Instance,DeclaredOnly")) {
        if ($method.GetParameters().Length -ne 0 -or -not $method.IsVirtual) { continue }
        if (-not $instanceType.IsAssignableFrom($method.ReturnType)) { continue }
        $override = $itemType.GetMethod($method.Name, [Reflection.BindingFlags]"Public,Instance", $null, [Type[]]@(), $null)
        if ($override -and $override.DeclaringType -ne $item) { return $true }
    }
    return $false
}

function Test-CrafterReturnBucketTargets {
    $type = Get-TypeSafe "Crafter"
    if (-not $type) { return $false }

    foreach ($method in $type.GetMethods($declaredInstanceFlags)) {
        $parameters = $method.GetParameters()
        if ($method.ReturnType -ne [void]) { continue }
        if ($parameters.Length -ne 2) { continue }
        if ($parameters[0].ParameterType -ne [int] -or $parameters[1].ParameterType.Name -ne "ItemAmount") { continue }

        if (Test-MethodReferencesMember -Method $method -DeclaringTypeName "PlayerInventory" -MemberName "AddItems") {
            return $true
        }
    }

    return $false
}

# Mirrors TRBarrels.AgingLevelAccessor dynamic IL fallback: an int property on FoodInstance whose
# setter loads ldc.i4.4 (0x1A) and NOT ldc.i4.5 (0x1B).
function Test-FoodInstanceDynamicAgingProperty {
    $type = Get-TypeSafe "FoodInstance"
    if (-not $type) { return $false }

    foreach ($prop in $type.GetProperties($declaredInstanceFlags)) {
        if ($prop.PropertyType -ne [int] -or $prop.GetIndexParameters().Count -ne 0) { continue }
        $getter = $prop.GetGetMethod($true)
        $setter = $prop.GetSetMethod($true)
        if (-not $getter -or -not $setter) { continue }
        $body = $setter.GetMethodBody()
        if ($body -eq $null) { continue }
        $il = $body.GetILAsByteArray()
        if ($il.Length -eq 0 -or $il.Length -gt 48) { continue }
        $hasFour = $false
        $hasFive = $false
        foreach ($b in $il) {
            if ($b -eq 0x1A) { $hasFour = $true }
            elseif ($b -eq 0x1B) { $hasFive = $true }
        }
        if ($hasFour -and -not $hasFive) { return $true }
    }
    return $false
}

$targets = @(
    # TRTracker
    [pscustomobject]@{ Plugin = "TRTracker"; Check = "TavernManager static singleton field"; Found = Test-StaticFieldOfType -TypeName "TavernManager" -ValueTypeName "TavernManager" },
    [pscustomobject]@{ Plugin = "TRTracker"; Check = "TavernServiceManager static singleton field"; Found = Test-StaticFieldOfType -TypeName "TavernServiceManager" -ValueTypeName "TavernServiceManager" },
    [pscustomobject]@{ Plugin = "TRTracker"; Check = "TavernZonesManager static singleton field"; Found = Test-StaticFieldOfType -TypeName "TavernZonesManager" -ValueTypeName "TavernZonesManager" },
    [pscustomobject]@{ Plugin = "TRTracker"; Check = "WorldTime GameDate source"; Found = Test-StaticMemberOfType -TypeName "WorldTime" -ValueTypeName "GameDate" },
    [pscustomobject]@{ Plugin = "TRTracker"; Check = "WorldTime multiplier field"; Found = Test-MemberByName -TypeName "WorldTime" -MemberName "multiplier" -MemberKind "Field" },
    [pscustomobject]@{ Plugin = "TRTracker"; Check = "WorldTime.SetTimeMultiplier"; Found = Test-MemberByName -TypeName "WorldTime" -MemberName "SetTimeMultiplier" -MemberKind "Method" },
    [pscustomobject]@{ Plugin = "TRTracker"; Check = "Money.GetGold / GetSilver / GetCopper"; Found = ((Test-MemberByName -TypeName "Money" -MemberName "GetGold" -MemberKind "Method") -and (Test-MemberByName -TypeName "Money" -MemberName "GetSilver" -MemberKind "Method") -and (Test-MemberByName -TypeName "Money" -MemberName "GetCopper" -MemberKind "Method")) },
    [pscustomobject]@{ Plugin = "TRTracker"; Check = "TavernReputation.GetMilestone / GetReputationExp / GetReputationExpMax"; Found = ((Test-MemberByName -TypeName "TavernReputation" -MemberName "GetMilestone" -MemberKind "Method") -and (Test-MemberByName -TypeName "TavernReputation" -MemberName "GetReputationExp" -MemberKind "Method") -and (Test-MemberByName -TypeName "TavernReputation" -MemberName "GetReputationExpMax" -MemberKind "Method")) },
    [pscustomobject]@{ Plugin = "TRTracker"; Check = "TavernManager._open field"; Found = Test-MemberByName -TypeName "TavernManager" -MemberName "_open" -MemberKind "Field" },
    [pscustomobject]@{ Plugin = "TRTracker"; Check = "TavernManager heat property"; Found = Test-InstancePropertyOfType -TypeName "TavernManager" -ValueTypeName "HeatLevel" },
    [pscustomobject]@{ Plugin = "TRTracker"; Check = "TavernManager dirt property"; Found = Test-InstancePropertyOfType -TypeName "TavernManager" -ValueTypeName "DirtLevel" },

    # TRBar
    [pscustomobject]@{ Plugin = "TRBar"; Check = "DrinkDispensersManager singleton + allDrinkDispensers"; Found = ((Test-StaticFieldOfType -TypeName "DrinkDispensersManager" -ValueTypeName "DrinkDispensersManager") -and (Test-MemberByName -TypeName "DrinkDispensersManager" -MemberName "allDrinkDispensers" -MemberKind "Field")) },
    [pscustomobject]@{ Plugin = "TRBar"; Check = "DrinkDispenser slots + _spriteColor"; Found = ((Test-MemberByName -TypeName "DrinkDispenser" -MemberName "slots" -MemberKind "Field") -and (Test-MemberByName -TypeName "DrinkDispenser" -MemberName "_spriteColor" -MemberKind "Field")) },
    [pscustomobject]@{ Plugin = "TRBar"; Check = "BarMenuInventory.GetInstance"; Found = Test-MemberByName -TypeName "BarMenuInventory" -MemberName "GetInstance" -MemberKind "Method" },
    [pscustomobject]@{ Plugin = "TRBar"; Check = "Food.halloweenFood"; Found = Test-MemberByName -TypeName "Food" -MemberName "halloweenFood" -MemberKind "Field" },
    [pscustomobject]@{ Plugin = "TRBar"; Check = "HalloweenEvent static singleton field"; Found = Test-StaticFieldOfType -TypeName "HalloweenEvent" -ValueTypeName "HalloweenEvent" },
    [pscustomobject]@{ Plugin = "TRBar"; Check = "Trends static singleton + HasUnlockedTrends + IsTrendingMeal + IsUnpopularTrendingMeal"; Found = ((Test-StaticFieldOfType -TypeName "Trends" -ValueTypeName "Trends") -and (Test-MemberByName -TypeName "Trends" -MemberName "HasUnlockedTrends" -MemberKind "Method") -and (Test-MemberByName -TypeName "Trends" -MemberName "IsTrendingMeal" -MemberKind "Method") -and (Test-MemberByName -TypeName "Trends" -MemberName "IsUnpopularTrendingMeal" -MemberKind "Method")) },
    [pscustomobject]@{ Plugin = "TRBar"; Check = "Slot.Stack property"; Found = Test-MemberByName -TypeName "Slot" -MemberName "Stack" -MemberKind "Property" },

    # TRBarrels
    [pscustomobject]@{ Plugin = "TRBarrels"; Check = "WorldTime absolute time source (UInt64)"; Found = Test-StaticMemberOfType -TypeName "WorldTime" -ValueTypeName "UInt64" },
    [pscustomobject]@{ Plugin = "TRBarrels"; Check = "AgingBarrel.inputSlot + timer + OnEnable + OnDisable"; Found = ((Test-MemberByName -TypeName "AgingBarrel" -MemberName "inputSlot" -MemberKind "Field") -and (Test-MemberByName -TypeName "AgingBarrel" -MemberName "timer" -MemberKind "Field") -and (Test-MemberByName -TypeName "AgingBarrel" -MemberName "OnEnable" -MemberKind "Method") -and (Test-MemberByName -TypeName "AgingBarrel" -MemberName "OnDisable" -MemberKind "Method")) },
    [pscustomobject]@{ Plugin = "TRBarrels"; Check = "Timer.totalMinToFinish + dateStartedMin"; Found = ((Test-MemberByName -TypeName "Timer" -MemberName "totalMinToFinish" -MemberKind "Field") -and (Test-MemberByName -TypeName "Timer" -MemberName "dateStartedMin" -MemberKind "Field")) },
    [pscustomobject]@{ Plugin = "TRBarrels"; Check = "FoodInstance aging-level member (0.7.7.6 canary: FGAHADLHIDO)"; Found = ((Test-MemberByName -TypeName "FoodInstance" -MemberName "FGAHADLHIDO" -MemberKind "Property") -or (Test-MemberByName -TypeName "FoodInstance" -MemberName "FGAHADLHIDO" -MemberKind "Field")) },
    [pscustomobject]@{ Plugin = "TRBarrels"; Check = "FoodInstance aging-level dynamic IL fallback"; Found = Test-FoodInstanceDynamicAgingProperty },

    # TRStats
    [pscustomobject]@{ Plugin = "TRStats"; Check = "CustomerStateEatingAtTable.EnterState + CustomerStateBase Customer field"; Found = ((Test-MemberByName -TypeName "CustomerStateEatingAtTable" -MemberName "EnterState" -MemberKind "Method") -and (Test-InstanceFieldOfType -TypeName "CustomerStateBase" -ValueTypeName "Customer")) },
    [pscustomobject]@{ Plugin = "TRStats"; Check = "Barworker.Start + OnDestroy + static singleton"; Found = ((Test-MemberByName -TypeName "Barworker" -MemberName "Start" -MemberKind "Method") -and (Test-MemberByName -TypeName "Barworker" -MemberName "OnDestroy" -MemberKind "Method") -and (Test-StaticFieldOfType -TypeName "Barworker" -ValueTypeName "Barworker")) },
    [pscustomobject]@{ Plugin = "TRStats"; Check = "Employee.Start + OnDestroy"; Found = ((Test-MemberByName -TypeName "Employee" -MemberName "Start" -MemberKind "Method") -and (Test-MemberByName -TypeName "Employee" -MemberName "OnDestroy" -MemberKind "Method")) },
    [pscustomobject]@{ Plugin = "TRStats"; Check = "CropSetter crop property + Growable._currentGrowState"; Found = ((Test-InstancePropertyOfType -TypeName "CropSetter" -ValueTypeName "Crop") -and (Test-MemberByName -TypeName "Growable" -MemberName "_currentGrowState" -MemberKind "Field")) },
    [pscustomobject]@{ Plugin = "TRStats"; Check = "FertileSoil.ChangeCropAppearanceIfWatered"; Found = Test-MemberByName -TypeName "FertileSoil" -MemberName "ChangeCropAppearanceIfWatered" -MemberKind "Method" },
    [pscustomobject]@{ Plugin = "TRStats"; Check = "Crafter.fuel + SetFuel + arcaneCrafter + dynamic fuel writers"; Found = ((Test-MemberByName -TypeName "Crafter" -MemberName "fuel" -MemberKind "Field") -and (Test-MemberByName -TypeName "Crafter" -MemberName "SetFuel" -MemberKind "Method") -and (Test-MemberByName -TypeName "Crafter" -MemberName "arcaneCrafter" -MemberKind "Field") -and ((Get-FuelWriterCount -TypeName "Crafter") -gt 0)) },
    [pscustomobject]@{ Plugin = "TRStats"; Check = "MagicBookStand.fuel + SetFuel + dynamic fuel writers"; Found = ((Test-MemberByName -TypeName "MagicBookStand" -MemberName "fuel" -MemberKind "Field") -and (Test-MemberByName -TypeName "MagicBookStand" -MemberName "SetFuel" -MemberKind "Method") -and ((Get-FuelWriterCount -TypeName "MagicBookStand") -gt 0)) },
    [pscustomobject]@{ Plugin = "TRStats"; Check = "Fuel.isMagical + fuelAmount + ItemDatabase.items + DroppedItem.SpawnDroppedItem"; Found = ((Test-MemberByName -TypeName "Fuel" -MemberName "isMagical" -MemberKind "Field") -and (Test-MemberByName -TypeName "Fuel" -MemberName "fuelAmount" -MemberKind "Field") -and (Test-MemberByName -TypeName "ItemDatabase" -MemberName "items" -MemberKind "Field") -and (Test-MemberByName -TypeName "DroppedItem" -MemberName "SpawnDroppedItem" -MemberKind "Method")) },
    [pscustomobject]@{ Plugin = "TRStats"; Check = "Item factory overridden by Fuel & Food"; Found = ((Test-ItemFactoryOverride -ItemTypeName "Fuel") -and (Test-ItemFactoryOverride -ItemTypeName "Food")) },
    [pscustomobject]@{ Plugin = "TRStats"; Check = "Dynamic crafter bucket-return + well water targets"; Found = ((Test-CrafterReturnBucketTargets) -and (Test-WellWaterTargets)) },
    [pscustomobject]@{ Plugin = "TRStats"; Check = "CommonReferences static singleton + bucket items"; Found = ((Test-StaticFieldOfType -TypeName "CommonReferences" -ValueTypeName "CommonReferences") -and (Test-MemberByName -TypeName "CommonReferences" -MemberName "bucketItem" -MemberKind "Field") -and (Test-MemberByName -TypeName "CommonReferences" -MemberName "bucketOfWaterItem" -MemberKind "Field")) },
    [pscustomobject]@{ Plugin = "TRStats"; Check = "AnimalFeeder methods and fields"; Found = ((Test-MemberByName -TypeName "AnimalFeeder" -MemberName "CanFillWithWater" -MemberKind "Method") -and (Test-MemberByName -TypeName "AnimalFeederWater" -MemberName "FillFeeder" -MemberKind "Method") -and (Test-MemberByName -TypeName "AnimalFeederWaterHenHouse" -MemberName "currentAmount" -MemberKind "Field") -and (Test-MemberByName -TypeName "AnimalFeeder" -MemberName "maxAmount" -MemberKind "Field")) },
    [pscustomobject]@{ Plugin = "TRStats"; Check = "MinePiecePool prewarm bool field + MinePiece._minePieceID"; Found = ((Test-InstanceFieldOfType -TypeName "MinePiecePool" -ValueTypeName "Boolean") -and (Test-MemberByName -TypeName "MinePiece" -MemberName "_minePieceID" -MemberKind "Field")) },

    # TRAutoloader
    [pscustomobject]@{ Plugin = "TRAutoloader"; Check = "FoodInstance cached-price field (0.7.7.6 canary: CFFANFCMBPL)"; Found = Test-MemberByName -TypeName "FoodInstance" -MemberName "CFFANFCMBPL" -MemberKind "Field" },
    [pscustomobject]@{ Plugin = "TRAutoloader"; Check = "FoodInstance Price-typed field fallback"; Found = Test-InstanceFieldOfType -TypeName "FoodInstance" -ValueTypeName "Price" },
    [pscustomobject]@{ Plugin = "TRAutoloader"; Check = "DrinkDispensersManager + BanquetDrinksManager fast lookups"; Found = ((Test-MemberByName -TypeName "DrinkDispensersManager" -MemberName "allDrinkDispensers" -MemberKind "Field") -and (Test-MemberByName -TypeName "BanquetDrinksManager" -MemberName "instance" -MemberKind "Field") -and (Test-MemberByName -TypeName "BanquetDrinksManager" -MemberName "banquetBarrels" -MemberKind "Field")) },
    [pscustomobject]@{ Plugin = "TRAutoloader"; Check = "Container.CanFitItems + AddItemInstances"; Found = ((Test-MemberByName -TypeName "Container" -MemberName "CanFitItems" -MemberKind "Method") -and (Test-MemberByName -TypeName "Container" -MemberName "AddItemInstances" -MemberKind "Method")) },
    [pscustomobject]@{ Plugin = "TRAutoloader"; Check = "DrinkDispenser.isBeerTap + slots + DrinkDispenserContainerUpdated"; Found = ((Test-MemberByName -TypeName "DrinkDispenser" -MemberName "isBeerTap" -MemberKind "Field") -and (Test-MemberByName -TypeName "DrinkDispenser" -MemberName "slots" -MemberKind "Field") -and (Test-MemberByName -TypeName "DrinkDispenser" -MemberName "DrinkDispenserContainerUpdated" -MemberKind "Field")) },
    [pscustomobject]@{ Plugin = "TRAutoloader"; Check = "BanquetBarrel.slots + Placeable.guidString + ItemContainer.bigContainer"; Found = ((Test-MemberByName -TypeName "BanquetBarrel" -MemberName "slots" -MemberKind "Field") -and (Test-MemberByName -TypeName "Placeable" -MemberName "guidString" -MemberKind "Field") -and (Test-MemberByName -TypeName "ItemContainer" -MemberName "bigContainer" -MemberKind "Field")) },
    [pscustomobject]@{ Plugin = "TRAutoloader"; Check = "OnlineManager + OnlineSlotsManager multiplayer sync"; Found = ((Test-MemberByName -TypeName "OnlineManager" -MemberName "PlayingOnline" -MemberKind "Method") -and (Test-MemberByName -TypeName "OnlineManager" -MemberName "IsMasterClient" -MemberKind "Method") -and (Test-MemberByName -TypeName "OnlineSlotsManager" -MemberName "instance" -MemberKind "Field") -and (Test-MemberByName -TypeName "OnlineSlotsManager" -MemberName "SendSlot" -MemberKind "Method")) }
)

Write-Host "Live assembly obfuscation audit" -ForegroundColor Cyan
Write-Host "Assembly: $AssemblyPath" -ForegroundColor Cyan
Write-Host ""

$missing = @($targets | Where-Object { -not $_.Found })

foreach ($target in $targets) {
    $status = if ($target.Found) { "FOUND" } else { "MISSING" }
    $color = if ($target.Found) { "Green" } else { "Red" }
    Write-Host ("[{0}] {1} :: {2}" -f $status, $target.Plugin, $target.Check) -ForegroundColor $color
}

Write-Host ""
if ($missing.Count -eq 0) {
    Write-Host ("All {0} tracked live-assembly checks passed." -f $targets.Count) -ForegroundColor Green
    exit 0
} else {
    Write-Host ("Missing checks: {0}" -f $missing.Count) -ForegroundColor Red
    $missing | ForEach-Object {
        Write-Host ("- {0} :: {1}" -f $_.Plugin, $_.Check) -ForegroundColor Red
    }
    exit 1
}
