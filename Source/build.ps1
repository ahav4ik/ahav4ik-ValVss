param(
    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string]$SptPath,
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '..\BepInEx\plugins\ValVssThermalControl'),
    [string]$TestDirectory
)
$ErrorActionPreference = 'Stop'
# Use the Roslyn compiler bundled with PowerShell 7; no SDK installation or game writes.
if ($PSVersionTable.PSVersion.Major -lt 7) { throw 'Run with PowerShell 7 (pwsh), not Windows PowerShell 5.' }
Add-Type -Path (Join-Path $PSHOME 'Microsoft.CodeAnalysis.dll')
Add-Type -Path (Join-Path $PSHOME 'Microsoft.CodeAnalysis.CSharp.dll')
$managed = Join-Path $SptPath 'EscapeFromTarkov_Data\Managed'
$core = Join-Path $SptPath 'BepInEx\core'
$referencePaths = @(
    "$managed\mscorlib.dll", "$managed\System.dll", "$managed\System.Core.dll", "$managed\netstandard.dll",
    "$managed\Assembly-CSharp.dll", "$managed\Comfort.dll", "$managed\Comfort.Unity.dll",
    "$managed\UnityEngine.dll", "$managed\UnityEngine.CoreModule.dll", "$managed\UnityEngine.IMGUIModule.dll",
    "$managed\UnityEngine.InputLegacyModule.dll", "$core\BepInEx.dll", "$core\0Harmony.dll"
)
$references = [Microsoft.CodeAnalysis.MetadataReference[]]@(
    foreach ($path in $referencePaths) {
        if (!(Test-Path -LiteralPath $path)) { throw "Missing build reference: $path" }
        [Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($path)
    }
)
$trees = [Microsoft.CodeAnalysis.SyntaxTree[]]@(
    foreach ($file in @('ThermalPolicy.cs', 'Plugin.cs', 'WeaponPatches.cs')) {
        $path = Join-Path $PSScriptRoot $file
        [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText($path))
    }
)
$options = [Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new([Microsoft.CodeAnalysis.OutputKind]::DynamicallyLinkedLibrary)
$options = $options.WithOptimizationLevel([Microsoft.CodeAnalysis.OptimizationLevel]::Release)
$options = $options.WithDeterministic($true)
$compilation = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create('ValVssThermalControl', $trees, $references, $options)
[IO.Directory]::CreateDirectory($OutputDirectory) | Out-Null
$destination = Join-Path $OutputDirectory 'ValVssThermalControl.dll'
$stream = [IO.File]::Create($destination)
try { $result = $compilation.Emit($stream) } finally { $stream.Dispose() }
$result.Diagnostics | Where-Object Severity -NE Hidden | ForEach-Object { $_.ToString() } | Sort-Object -Unique
if (!$result.Success) { Remove-Item -LiteralPath $destination; throw 'Compilation failed.' }
Write-Output "Built: $destination"
if ($TestDirectory) {
    [IO.Directory]::CreateDirectory($TestDirectory) | Out-Null
    # SPT publicizes its game assembly for Mono, including delegate flags. Desktop CLR
    # requires sealed delegates. Fix only those metadata flags in a test-only copy.
    # Core thermal/malfunction method bodies, the installed game, and the
    # distributed DLL are not changed by the test fixture preparation.
    Add-Type -Path "$core\Mono.Cecil.dll"
    $fixtureDirectory = Join-Path $TestDirectory 'fixtures'
    [IO.Directory]::CreateDirectory($fixtureDirectory) | Out-Null
    $resolver = [Mono.Cecil.DefaultAssemblyResolver]::new()
    $resolver.AddSearchDirectory($managed)
    $resolver.AddSearchDirectory($core)
    $reader = [Mono.Cecil.ReaderParameters]::new()
    $reader.AssemblyResolver = $resolver
    $fixture = [Mono.Cecil.AssemblyDefinition]::ReadAssembly("$managed\Assembly-CSharp.dll", $reader)
    function Seal-TestDelegates($types) {
        foreach ($type in $types) {
            if ($type.BaseType -and $type.BaseType.FullName -eq 'System.MulticastDelegate') { $type.IsSealed = $true }
            if ($type.HasNestedTypes) { Seal-TestDelegates $type.NestedTypes }
        }
    }
    Seal-TestDelegates $fixture.MainModule.Types
    # The desktop CLR has no Unity frame counter: fixtures supply their own empty
    # attachment list. Preserve the actual heat, cooling and malfunction methods.
    $weaponType = $fixture.MainModule.GetType('EFT.InventoryLogic.Weapon')
    $modsGetter = $weaponType.Methods | Where-Object Name -EQ 'get_Mods'
    $modsGetter.Body.Instructions.Clear()
    $modsGetter.Body.ExceptionHandlers.Clear()
    $modsGetter.Body.Variables.Clear()
    $il = $modsGetter.Body.GetILProcessor()
    $il.Emit([Mono.Cecil.Cil.OpCodes]::Ldarg_0)
    $il.Emit([Mono.Cecil.Cil.OpCodes]::Ldfld, ($weaponType.Fields | Where-Object Name -EQ '_mods'))
    $il.Emit([Mono.Cecil.Cil.OpCodes]::Ret)
    $fixture.Write((Join-Path $fixtureDirectory 'Assembly-CSharp.dll'))
    $fixture.Dispose()
    $testTree = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Tests\Program.cs')))
    $testReferences = [Microsoft.CodeAnalysis.MetadataReference[]]@($references + [Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile([IO.Path]::GetFullPath($destination)))
    $testOptions = $options.WithOutputKind([Microsoft.CodeAnalysis.OutputKind]::ConsoleApplication)
    $tests = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create('ValVssThermalControl.Tests', [Microsoft.CodeAnalysis.SyntaxTree[]]@($testTree), $testReferences, $testOptions)
    $testExe = Join-Path $TestDirectory 'ValVssThermalControl.Tests.exe'
    $stream = [IO.File]::Create($testExe)
    try { $testResult = $tests.Emit($stream) } finally { $stream.Dispose() }
    $testResult.Diagnostics | Where-Object Severity -NE Hidden | ForEach-Object { $_.ToString() } | Sort-Object -Unique
    if (!$testResult.Success) { throw 'Test harness compilation failed.' }
    & $testExe $SptPath ([IO.Path]::GetFullPath($destination))
    if ($LASTEXITCODE -ne 0) { throw "Integration tests failed: $LASTEXITCODE" }
}
