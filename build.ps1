param(
  [string]$Game='C:\Program Files (x86)\Steam\steamapps\common\Lethal Company',
  [string]$Core="$env:APPDATA\Thunderstore Mod Manager\DataFolder\LethalCompany\profiles\test\BepInEx\core"
)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$managed=Join-Path $Game 'Lethal Company_Data\Managed'
$compiler=Get-ChildItem "$env:ProgramFiles\dotnet\sdk\*\Roslyn\bincore\csc.dll" | Select-Object -Last 1
. "$PSScriptRoot\publicize.ps1"
$references=Get-Item "$managed\mscorlib.dll","$managed\netstandard.dll","$managed\System.dll","$managed\System.Core.dll","$managed\UnityEngine*.dll","$managed\Unity.Netcode.Runtime.dll","$managed\Unity.Collections.dll","$managed\Unity.TextMeshPro.dll","$managed\Unity.RenderPipelines.HighDefinition.Runtime.dll","$managed\Unity.RenderPipelines.Core.Runtime.dll","$managed\Unity.InputSystem.dll",$publicRef,"$core\BepInEx.dll","$core\0Harmony.dll"
$refs=$references | ForEach-Object {"/reference:$($_.FullName)"}
New-Item -ItemType Directory -Force dist | Out-Null
dotnet $compiler.FullName /nologo /deterministic+ /debug- /nostdlib /target:library /optimize+ /out:dist\ControllingCompany.dll @refs ControllingCompany.cs Possession.cs EasterEggs.cs PersonalBadge.cs
if ($LASTEXITCODE) {throw 'Compilation failed'}

. "$PSScriptRoot\pack.ps1"

