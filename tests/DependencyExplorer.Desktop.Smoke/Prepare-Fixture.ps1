# Creates a new disposable Unity 2022.3 fixture without modifying tracked sources.
$ErrorActionPreference = 'Stop'
$repository = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$fixture = Join-Path $env:TEMP ('DependencyExplorer-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Path $fixture | Out-Null
$source = Join-Path $repository 'tests/CodeGraphFixtures/ControlledUnityProject'
Copy-Item "$source/Assets", "$source/Packages", "$source/ProjectSettings" -Destination $fixture -Recurse
Get-ChildItem "$fixture/Assets" -Filter '*.cs' | ForEach-Object {
    $code = (Get-Content -LiteralPath $_.FullName -Raw) -replace 'namespace ([^;]+);', 'namespace $1 {'
    Set-Content -LiteralPath $_.FullName -Value ($code + "`n}") -Encoding UTF8
}
$package = (Join-Path $repository 'unity/com.gamedev.asset-dependency-visualizer').Replace('\', '/')
@{ dependencies = @{ 'com.gamedev.asset-dependency-visualizer' = "file:$package" } } |
    ConvertTo-Json | Set-Content "$fixture/Packages/manifest.json" -Encoding UTF8
@'
public class ExplorerSmokeComponent : UnityEngine.MonoBehaviour
{
    public string message;
}
'@ | Set-Content "$fixture/Assets/ExplorerSmokeComponent.cs" -Encoding UTF8
@'
fileFormatVersion: 2
guid: aabbccddeeff00112233445566778899
'@ | Set-Content "$fixture/Assets/ExplorerSmokeComponent.cs.meta" -Encoding UTF8
@'
%YAML 1.1
%TAG !u! tag:unity3d.com,2011:
--- !u!1 &1000
GameObject:
  m_ObjectHideFlags: 0
  m_Component:
  - component: {fileID: 4000}
  - component: {fileID: 114000}
  m_Layer: 0
  m_Name: ExplorerSmoke
  m_TagString: Untagged
  m_IsActive: 1
--- !u!4 &4000
Transform:
  m_ObjectHideFlags: 0
  m_GameObject: {fileID: 1000}
  m_LocalRotation: {x: 0, y: 0, z: 0, w: 1}
  m_LocalPosition: {x: 0, y: 0, z: 0}
  m_LocalScale: {x: 1, y: 1, z: 1}
  m_Children: []
  m_Father: {fileID: 0}
--- !u!114 &114000
MonoBehaviour:
  m_ObjectHideFlags: 0
  m_GameObject: {fileID: 1000}
  m_Enabled: 1
  m_Script: {fileID: 11500000, guid: aabbccddeeff00112233445566778899, type: 3}
  m_Name:
  m_EditorClassIdentifier:
  message: Dependency Explorer smoke fixture
'@ | Set-Content "$fixture/Assets/ExplorerSmoke.prefab" -Encoding UTF8
# A repository lets the smoke test check the Changes selector. Unity output stays ignored.
"Library/`nTemp/`nLogs/`nUserSettings/`n" | Set-Content "$fixture/.gitignore" -Encoding UTF8
git -C $fixture init --quiet
git -C $fixture add -A
git -C $fixture -c user.name=Smoke -c user.email=smoke@example.invalid -c commit.gpgsign=false commit --quiet -m fixture
if ($LASTEXITCODE -ne 0) { throw 'git could not commit the fixture.' }
Write-Output $fixture
