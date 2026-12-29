param([string]$GamePath = "${env:ProgramFiles(x86)}\Steam\steamapps\common\Cities Skylines II")
$ErrorActionPreference = 'Stop'
$managed = Join-Path $GamePath 'Cities2_Data/Managed'
$dll = Join-Path $PSScriptRoot 'dist/CemeteryTransfers/CemeteryTransfers.dll'
$null = [Reflection.Assembly]::LoadFrom((Join-Path $managed 'Game.dll'))
$mod = [Reflection.Assembly]::LoadFrom($dll)
$system = $mod.GetType('CemeteryTransfers.TransferSystem', $true)
$phase = [Game.SystemUpdatePhase]::GameSimulation
$nativeAI = [Activator]::CreateInstance([Game.Simulation.HearseAISystem])
$transferAI = [Activator]::CreateInstance($system)
if ($transferAI.GetUpdateInterval($phase) -ne $nativeAI.GetUpdateInterval($phase) -or
    $transferAI.GetUpdateOffset($phase) -ne $nativeAI.GetUpdateOffset($phase)) {
    throw 'The transfer check must run on the same tick as the installed hearse AI.'
}
$method = $system.GetMethod('TransfersNeeded', [Reflection.BindingFlags]'Static,NonPublic')
if (!$method) { throw 'Built DLL is missing TransfersNeeded. Rebuild with build.ps1.' }
$needed = $method.CreateDelegate([Func[int,int,int]])

# Each entry specifies the highest occupancy that still leaves at least 5% free.
$targets = [ordered]@{
    1 = 0; 19 = 18; 20 = 19; 21 = 19; 39 = 37; 40 = 38; 41 = 38
    100 = 95; 101 = 95; 1000 = 950; 1500 = 1425; 10000 = 9500
    2147483647 = 2040109464
}
$checks = 0
foreach ($entry in $targets.GetEnumerator()) {
    $capacity = $entry.Key
    $target = $entry.Value
    $occupancies = @(0, [Math]::Max(0, $target - 1), $target, ($target + 1), $capacity)
    if ($capacity -lt [int]::MaxValue) { $occupancies += $capacity + 1 }
    foreach ($used in $occupancies) {
        $expected = [Math]::Max(0, $used - $target)
        $actual = $needed.Invoke($used, $capacity)
        if ($actual -ne $expected) {
            throw "Occupancy $used/$capacity requires $expected transfers, DLL returned $actual."
        }
        $checks++
    }
}

$intake = $system.GetMethod('TransferIntakeRoom', [Reflection.BindingFlags]'Static,NonPublic').CreateDelegate([Func[int,int,int]])
foreach ($capacity in @(1,2,3,99,100,101,[int]::MaxValue)) {
    $allowed = [int][Math]::Floor($capacity / 2.0)
    foreach ($occupied in @(0, [Math]::Max(0,$allowed - 1), $allowed, ($allowed + 1), $capacity)) {
        if ($intake.Invoke($capacity,$occupied) -ne [Math]::Max(0,$allowed - $occupied)) {
            throw "Crematorium $occupied/$capacity did not retain its regular intake reserve."
        }
    }
}

# Both dispatch and the arrival-time recheck must apply the same tested policy.
$null = [Reflection.Assembly]::LoadFrom((Join-Path $managed 'Colossal.Mono.Cecil.dll'))
$module = [Colossal.Mono.Cecil.ModuleDefinition]::ReadModule($dll)
try {
    $type = $module.GetType($system.FullName)
    $schedule = ($module.GetType('CemeteryTransfers.Mod').Methods | Where-Object Name -eq 'OnLoad').Body.Instructions
    if (!($schedule | Where-Object { $_.Operand.Name -eq 'UpdateBefore' -and
        ($_.Operand.GenericArguments.FullName -join ',') -eq 'CemeteryTransfers.TransferSystem,Game.Simulation.HearseAISystem' })) {
        throw 'Transfers must be checked before the native hearse tick.'
    }
    $dispatchCalls = ($type.Methods | Where-Object Name -eq 'Dispatch').Body.Instructions.Operand.Name
    $searchCalls = ($type.Methods | Where-Object Name -eq 'FindCrematorium').Body.Instructions.Operand.Name
    if ($dispatchCalls -notcontains 'RefreshCooldowns' -or $searchCalls -notcontains 'onCooldown' -or
        $searchCalls -contains 'failures') { throw 'Dispatch must look up current cooldowns in the per-pass index.' }
    foreach ($name in 'Dispatch','AdvanceTrip') {
        $caller = $type.Methods | Where-Object Name -eq $name
        $callsPolicy = $caller.Body.Instructions | Where-Object {
            $_.OpCode.Code -eq 'Call' -and $_.Operand.Name -eq $method.Name -and
                $_.Operand.DeclaringType.FullName -eq $system.FullName
        }
        if (!$callsPolicy) { throw "$name does not call the tested transfer policy." }
        if (!($caller.Body.Instructions | Where-Object { $_.Operand.Name -eq 'IntakeRoom' })) {
            throw "$name does not recheck crematorium intake capacity."
        }
    }
    $facilityIntake = $type.Methods | Where-Object Name -eq 'IntakeRoom'
    if (!($facilityIntake.Body.Instructions | Where-Object { $_.Operand.Name -eq 'TransferIntakeRoom' })) {
        throw 'Facility intake bypasses the tested reserve calculation.'
    }
    foreach ($name in 'FindCrematorium','AdvanceTrip') {
        $caller = $type.Methods | Where-Object Name -eq $name
        if (!($caller.Body.Instructions | Where-Object { $_.Operand.Name -eq 'CheckServiceDistrict' })) {
            throw "$name must check the current service district."
        }
    }
    $advance = ($type.Methods | Where-Object Name -eq 'AdvanceTrip').Body.Instructions
    if (!($advance | Where-Object { $_.Operand.Name -eq 'IsTransferVehicle' })) {
        throw 'Active trip bypasses the native dispatch guard.'
    }
} finally { $module.Dispose() }

$guard = $system.GetMethod('IsTransferVehicle', [Reflection.BindingFlags]'Static,NonPublic').CreateDelegate([Func[Game.Vehicles.Hearse,bool,int,bool]])
$hearse = [Game.Vehicles.Hearse]::new([Unity.Entities.Entity]::Null,0)
$returning = [Game.Vehicles.HearseFlags]::Returning
$transporting = [Game.Vehicles.HearseFlags]::Transporting
if (!$guard.Invoke($hearse,$false,0) -or $guard.Invoke($hearse,$true,0) -or $guard.Invoke($hearse,$false,1)) {
    throw 'Outbound transfer must be free of native dispatches.'
}
foreach ($state in @($returning, ($returning -bor $transporting))) {
    $hearse.m_State = $state
    if (!$guard.Invoke($hearse,$true,0) -or $guard.Invoke($hearse,$true,1) -or $guard.Invoke($hearse,$false,0)) {
        throw 'A returning transfer must not consume a new dispatch.'
    }
    foreach ($flag in 'Dispatched','AtTarget','Disembarking','Disabled') {
        $hearse.m_State = $state -bor [Game.Vehicles.HearseFlags]$flag
        if ($guard.Invoke($hearse,$true,0)) { throw "A native $flag task must take precedence." }
    }
}

# Feed each previously shipped layout through the release DLL using the game's actual reader
# and writer interfaces. Entity tokens are distinct so a swapped source, vehicle or home fails.
Add-Type @'
using System;
using System.Collections.Generic;
using System.Reflection;
public class CemeterySaveStream : DispatchProxy
{
    public readonly Queue<object> Values = new Queue<object>();
    protected override object Invoke(MethodInfo method, object[] args)
    {
        if (method.Name == "Write") Values.Enqueue(args[0]);
        else if (method.Name == "Read") args[0] = Values.Dequeue();
        else throw new NotSupportedException(method.Name);
        return null;
    }
}
'@
$readerType = [Colossal.Serialization.Entities.IReader]
$writerType = [Colossal.Serialization.Entities.IWriter]
$read = $system.GetMethod('Deserialize').MakeGenericMethod($readerType)
$write = $system.GetMethod('Serialize').MakeGenericMethod($writerType)
$source = [Unity.Entities.Entity]::new()
$source.Index = 1
$homeSite = [Unity.Entities.Entity]::new()
$homeSite.Index = 2
$vehicle = [Unity.Entities.Entity]::new()
$vehicle.Index = 3
$hearse.m_State = $returning
$hearse.m_TargetCorpse = $source
if ($guard.Invoke($hearse,$true,0)) { throw 'Vehicle with a patient must be left to the native AI.' }
$trip = @(1,$source,$homeSite,$vehicle,[uint32]1250,2,1)
$cooldown = @(1,$source,$homeSite,[uint32]2000)
function Assert-Save($inputValues, $expectedValues) {
    $reader = [Reflection.DispatchProxy]::Create($readerType,[CemeterySaveStream])
    foreach ($token in $inputValues) { $reader.Values.Enqueue($token) }
    $transfer = [Activator]::CreateInstance($system)
    $read.Invoke($transfer, [object[]]@($reader))
    if ($reader.Values.Count) { throw 'Unread transfer save data.' }
    $writer = [Reflection.DispatchProxy]::Create($writerType,[CemeterySaveStream])
    $write.Invoke($transfer, [object[]]@($writer))
    if ($writer.Values.Count -ne $expectedValues.Count) { throw 'Unexpected transfer record length.' }
    foreach ($token in $expectedValues) {
        if (!$writer.Values.Dequeue().Equals($token)) { throw 'Trip, retry time, or queue order changed during round-trip.' }
    }
}
Assert-Save (@(2,$source,$homeSite) + $trip) (@(-2) + $trip + @(0,0))
Assert-Save (@(0) + $trip) (@(-2) + $trip + @(0,0))
Assert-Save (@(-1) + $trip + $cooldown) (@(-2) + $trip + $cooldown + @(0))
$order = @(2,$vehicle,$source)
Assert-Save (@(-2) + $trip + $cooldown + $order) (@(-2) + $trip + $cooldown + $order)
$otherSource = [Unity.Entities.Entity]::new()
$otherSource.Index = 4
$otherHome = [Unity.Entities.Entity]::new()
$otherHome.Index = 5
$otherVehicle = [Unity.Entities.Entity]::new()
$otherVehicle.Index = 6
foreach ($bad in @(
    @([Unity.Entities.Entity]::Null,$homeSite,$vehicle,[uint32]1250,2,1),
    @($source,$homeSite,$vehicle,[uint32]1250,1,2),
    @($source,$homeSite,$vehicle,[uint32]1250,5,1),
    @($source,$homeSite,$vehicle,[uint32]1250,2,-1)
)) {
    Assert-Save (@(-2,2) + $bad + $trip[1..6] + $cooldown + $order) (@(-2) + $trip + $cooldown + $order)
}
foreach ($conflict in @(
    @($source,$otherHome,$otherVehicle), @($otherSource,$homeSite,$otherVehicle), @($otherSource,$otherHome,$vehicle)
)) {
    Assert-Save (@(-2,2) + $trip[1..6] + $conflict + $trip[4..6] + $cooldown + $order) (@(-2) + $trip + $cooldown + $order)
}
$twoTrips = @(-2,2) + $trip[1..6] + @($otherSource,$otherHome,$otherVehicle) + $trip[4..6] + $cooldown + $order
Assert-Save $twoTrips $twoTrips
Write-Output 'Passed reassignment, district integration, invalid and duplicate trip rejection, and independent trip checks.'
# Removed entities may be deserialized as null. Repeated or null queue members must not take turns.
Assert-Save (@(-2) + $trip + $cooldown + @(4,$vehicle,[Unity.Entities.Entity]::Null,$vehicle,$source)) (@(-2) + $trip + $cooldown + $order)

$rotation = $mod.GetType('CemeteryTransfers.DispatchRotation', $true)
$flags = [Reflection.BindingFlags]'Instance,NonPublic'
# Expire the first and third records at the boundary, including a frame
# rollover. The remaining two must keep their exact facility IDs and order.
$retry = $system.GetField('RetryInterval',[Reflection.BindingFlags]'Static,NonPublic').GetRawConstantValue()
if ($retry -ne [Game.Simulation.TimeSystem]::kTicksPerDay / 8) { throw 'The retry delay changed.' }
$expired = [uint32]([uint32]::MaxValue - ($retry - 2))
$current = [uint32]($expired + 1)
$cooldownSave = @(-2,0,4,$source,$homeSite,$expired,$source,$otherHome,$current,
    $otherSource,$otherHome,$expired,$otherSource,$homeSite,[uint32]0,0)
$reader = [Reflection.DispatchProxy]::Create($readerType,[CemeterySaveStream])
foreach ($token in $cooldownSave) { $reader.Values.Enqueue($token) }
$transfer = [Activator]::CreateInstance($system)
$read.Invoke($transfer,[object[]]@($reader))
$cooldownIndex = $system.GetField('onCooldown',$flags).GetValue($transfer)
$refreshCooldown = $system.GetMethod('RefreshCooldowns',$flags)
$refreshCooldown.Invoke($transfer,[object[]]@([uint32]1))
if ($cooldownIndex.Count -ne 2 -or !$cooldownIndex.Contains([ValueTuple]::Create($source,$otherHome)) -or
    !$cooldownIndex.Contains([ValueTuple]::Create($otherSource,$homeSite))) { throw 'Cooldown index mixed up active facility pairs.' }
$writer = [Reflection.DispatchProxy]::Create($writerType,[CemeterySaveStream])
$write.Invoke($transfer,[object[]]@($writer))
foreach ($token in @(-2,0,2,$source,$otherHome,$current,$otherSource,$homeSite,[uint32]0,0)) {
    if (!$writer.Values.Dequeue().Equals($token)) { throw 'Compacting expired cooldowns changed the saved entries.' }
}
if ($writer.Values.Count) { throw 'Unexpected data remained after cooldown compaction.' }
$refreshCooldown.Invoke($transfer,[object[]]@([uint32]2))
if ($cooldownIndex.Count -ne 1) { throw 'Pair did not expire on the expected tick.' }
$refreshCooldown.Invoke($transfer,[object[]]@([uint32]$retry))
if ($cooldownIndex.Count) { throw 'Expired cooldowns remain in the index.' }
Write-Output 'Passed native hearse timing and retry index checks, including the exact deadline and tick rollover.'
$orderField = $rotation.GetField('Order', $flags)
$transfer = [Activator]::CreateInstance($system)
$queue = $system.GetField('rotation',$flags).GetValue($transfer)
$refresh = $rotation.GetMethod('Refresh',$flags)
$dispatch = $rotation.GetMethod('Dispatch',$flags)

function Set-Demand([int[]]$ids) {
    $loads = [Collections.Generic.Dictionary[Unity.Entities.Entity,int]]::new()
    foreach ($id in $ids) {
        $site = [Unity.Entities.Entity]::new()
        $site.Index = $id
        $loads.Add($site, 1)
    }
    $refresh.Invoke($queue, [object[]]@($loads))
}

function Assert-Order([string]$expected) {
    $result = @($orderField.GetValue($queue) | ForEach-Object { $_.Index }) -join ','
    if ($result -ne $expected) { throw "Expected waiting order $expected, got $result." }
}

function Run-Round([int]$homes, [int[]]$blocked, [string]$expected) {
    $served = [Collections.Generic.List[int]]::new()
    $visited = [Collections.Generic.HashSet[int]]::new()
    $action = [Func[Unity.Entities.Entity,uint32,bool]] {
        param($cemetery, $frame)
        if ($frame -ne 1234 -or !$visited.Add($cemetery.Index)) { throw 'Invalid frame or duplicate dispatch attempt.' }
        if ($blocked -contains $cemetery.Index) { return $false }
        $served.Add($cemetery.Index)
        return $true
    }.GetNewClosure()
    $dispatch.Invoke($queue, [object[]]@($homes,[uint32]1234,$action))
    if (($served -join ',') -ne $expected) { throw "Expected assignments $expected, got $($served -join ',')." }
}

# One shared vehicle: changing the ECS enumeration order does not reset the next cemetery.
Set-Demand @(30,10,20)
Assert-Order '10,20,30'
Run-Round 1 @() '10'
Set-Demand @(10,30,20)
Run-Round 1 @() '20'
Assert-Order '30,10,20'
Run-Round 1 @() '30'
Assert-Order '10,20,30'

# Keep the order through zero capacity, failed creation and a temporarily ineligible head.
Run-Round 0 @() ''
Run-Round 1 @(10,20,30) ''
Assert-Order '10,20,30'
Run-Round 1 @(10) '20'
Assert-Order '10,30,20'

# A new site joins at the back; losing demand removes a site without perturbing its neighbors.
Set-Demand @(5,20,10)
Assert-Order '10,20,5'
Run-Round 2 @() '10,20'
Assert-Order '5,10,20'
Run-Round 6 @(10) '5,20'
Assert-Order '10,5,20'

# Resume dispatch in a fresh system with a different collection order and a new facility.
$writer = [Reflection.DispatchProxy]::Create($writerType,[CemeterySaveStream])
$write.Invoke($transfer,[object[]]@($writer))
$reader = [Reflection.DispatchProxy]::Create($readerType,[CemeterySaveStream])
foreach ($token in $writer.Values) { $reader.Values.Enqueue($token) }
$transfer = [Activator]::CreateInstance($system)
$read.Invoke($transfer,[object[]]@($reader))
$queue = $system.GetField('rotation',$flags).GetValue($transfer)
Set-Demand @(2,20,5,10)
Run-Round 1 @() '10'
Assert-Order '5,20,2,10'
Set-Demand @()
Assert-Order ''
Write-Output "Passed $checks cemetery capacity checks, 35 crematorium reserve checks, dispatch/arrival policy calls, four save layouts and round-robin dispatch."
