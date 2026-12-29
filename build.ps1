param([string]$GamePath = "${env:ProgramFiles(x86)}\Steam\steamapps\common\Cities Skylines II")
$ErrorActionPreference = 'Stop'
$managed = Join-Path $GamePath 'Cities2_Data/Managed'
$output = Join-Path $PSScriptRoot 'dist/CemeteryTransfers/CemeteryTransfers.dll'
$assemblies = 'mscorlib','System','System.Core','netstandard','Game','Unity.Entities','Unity.Collections',
    'Unity.Mathematics','UnityEngine.CoreModule','Colossal.Core','Colossal.Collections','Colossal.Mathematics',
    'Colossal.UI.Binding','Colossal.Localization'
Add-Type -Path "$PSHOME/Microsoft.CodeAnalysis.dll"
Add-Type -Path "$PSHOME/Microsoft.CodeAnalysis.CSharp.dll"
$references = [Microsoft.CodeAnalysis.MetadataReference[]] @(foreach ($name in $assemblies) {
    [Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile((Join-Path $managed "$name.dll"))
})
$sources = [Microsoft.CodeAnalysis.SyntaxTree[]] @(foreach ($file in 'Mod.cs','TransferSystem.cs','DispatchRotation.cs','TransferStatusUISystem.cs') {
    [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText((Join-Path $PSScriptRoot $file)))
})
$options = [Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new([Microsoft.CodeAnalysis.OutputKind]::DynamicallyLinkedLibrary)
$build = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create('CemeteryTransfers', $sources, $references,
    $options.WithDeterministic($true).WithOptimizationLevel([Microsoft.CodeAnalysis.OptimizationLevel]::Release))
$stream = [IO.MemoryStream]::new()
try {
    $result = $build.Emit($stream)
    if (!$result.Success) { throw ($result.Diagnostics -join [Environment]::NewLine) }
    $null = New-Item -ItemType Directory -Path (Split-Path $output) -Force
    [IO.File]::WriteAllBytes($output, $stream.ToArray())
    Copy-Item -LiteralPath "$PSScriptRoot/CemeteryTransfers.mjs","$PSScriptRoot/CemeteryTransfers.css" -Destination (Split-Path $output)
    Write-Output $output
} finally { $stream.Dispose() }
