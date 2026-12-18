# Windows PowerShell 5.1. Emit patches into copies of the installed methods.
param(
    [string]$GameManaged = 'C:\Program Files (x86)\Steam\steamapps\common\Puck\Puck_Data\Managed',
    [string]$PuckManaged = $GameManaged,
    [switch]$Benchmark,
    [string]$TraceDirectory,
    [string]$Dll
)
$ErrorActionPreference = 'Stop'
if (!$Dll) { $Dll = "$PSScriptRoot\..\bin\Debug\netstandard2.1\PuckNetBoost.dll" }
$null = [Reflection.Assembly]::LoadFrom((Join-Path $GameManaged 'DOTween.dll'))
foreach ($file in @('netstandard','Mono.Cecil','MonoMod.Utils','0Harmony','UnityEngine.CoreModule','UnityEngine.PhysicsModule','Unity.Collections','Unity.Mathematics','Unity.Netcode.Runtime','Puck.Core','Puck')) {
    $root = if ($file -in 'Unity.Netcode.Runtime','Puck.Core','Puck') { $PuckManaged } else { $GameManaged }
    $null = [Reflection.Assembly]::LoadFrom((Join-Path $root ($file + '.dll')))
}
$mod = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $Dll).Path)
$entries = @($mod.GetTypes() | Where-Object { [IPuckPlugin].IsAssignableFrom($_) })
if ($entries.Count -ne 1) { throw 'Expected one plugin entry' }
$null = [Activator]::CreateInstance($entries[0])
$flags = [Reflection.BindingFlags]'Instance,NonPublic,Public'
$static = [Reflection.BindingFlags]'Static,NonPublic,Public'
$velocity = $mod.GetType('PuckNetBoost.VelocityHooks')
$velocity.GetMethod('Initialize',$static).Invoke($null,$null)
$entries = $mod.GetType('PuckNetBoost.Bindings').GetMethod('All',$static).Invoke($null,$null)
$hooks = 0
$seen = @{}
foreach ($entry in $entries) {
    $method = $entry.GetType().GetField('Target',$flags).GetValue($entry)
    if ($seen.ContainsKey($method)) { throw "Duplicate binding on $method" }
    $seen[$method] = $true
    $patch = $entry.GetType().GetField('Patch',$flags).GetValue($entry)
    $kind = $patch.Name
    $info = [HarmonyLib.PatchInfo]::new()
    $adder = $info.GetType().GetMethod("Add$kind")
    $null = $adder.Invoke($info, @($patch,'dalf.puck.netboost.check', 400, [string[]]@(), [string[]]@(), $false))
    $hooks++
    $copy = [MonoMod.Utils.DynamicMethodDefinition]::new($method)
    $context = [MonoMod.Cil.ILContext]::new($copy.Definition)
    try {
        $context.Invoke([MonoMod.Cil.ILContext+Manipulator] {
            param($il)
            [HarmonyLib.Public.Patching.HarmonyManipulator]::Manipulate($method, $info, $il)
        })
        $calls = @($copy.Definition.Body.Instructions | Where-Object {
            $_.Operand -is [Mono.Cecil.MethodReference]
        } | ForEach-Object { $_.Operand.FullName })
        $expected = switch ($patch.DeclaringType.Name) {
            'Mesh' { 'VectorMath::GetLocalLookRotation' }
            'Audio' { 'StickPositioner::get_BladeTargetPosition' }
            'Masks' { 'PuckNetBoost.Masks::' }
            'Relay' { 'PuckNetBoost.Relay::Route' }
            'Commit' { 'PuckNetBoost.Metrics::Committed' }
            default { "PuckNetBoost.*::$kind" }
        }
        $n = if ($patch.DeclaringType.Name -in 'Masks','Mesh') { 3 } else { 1 }
        if (@($calls -match $expected).Count -ne $n) { throw "Missing callback $expected on $method" }
        $generated = $copy.Generate()
        if ($Benchmark -and $patch.DeclaringType.Name -eq 'Masks') {
            $refs = @([SynchronizedObjectData].Assembly.Location,[Unity.Netcode.RpcParams].Assembly.Location,
                [UnityEngine.Vector3].Assembly.Location,(Join-Path $GameManaged 'netstandard.dll'))
            Add-Type -TypeDefinition (Get-Content -LiteralPath "$PSScriptRoot\MaskBench.cs.txt" -Raw) -ReferencedAssemblies $refs
            [MaskBench]::Run($method,$generated,$TraceDirectory)
        }
        Write-Output ("Emitted {0}.{1}" -f $method.DeclaringType.Name, $method.Name)
    } finally {
        $context.Dispose()
        $copy.Dispose()
    }
}
$velocity.GetMethod('Shutdown',$static).Invoke($null,$null)
if ($hooks -ne 26) { throw "Expected 26 hooks, got $hooks" }
Write-Output 'PASS one plugin entry, 26 distinct targets and velocity buffer access'
