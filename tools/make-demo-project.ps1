# Creates the demo Unity project for the user-guide screenshots (see CONTRIBUTING.md).
# Run from the repository root: pwsh tools/make-demo-project.ps1 [-Root C:\Demo\SampleGame] [-Force]
# It writes a small game, installs the exporter, imports the project in Unity, and commits it in a new git repository.
# Then it makes the three uncommitted changes that the Git changes screenshots show.
param([string]$Root = 'C:\Demo\SampleGame', [switch]$Force)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$repo = Split-Path $PSScriptRoot
if (Test-Path $Root) {
  if (-not $Force) { throw "$Root exists. Use -Force to delete it and create it again." }
  Remove-Item -Recurse -Force $Root
}
New-Item -ItemType Directory "$Root\Assets\Scripts", "$Root\Assets\Prefabs", "$Root\Assets\Materials", "$Root\Assets\Textures", "$Root\Packages" | Out-Null
Copy-Item -Recurse "$repo\tests\CodeGraphFixtures\ControlledUnityProject\ProjectSettings" $Root
'{ "dependencies": {} }' | Set-Content "$Root\Packages\manifest.json"

$guids = @{}
function Guid($name) { if (-not $guids[$name]) { $guids[$name] = [guid]::NewGuid().ToString('N') }; $guids[$name] }
function Meta($path, $name) { "fileFormatVersion: 2`nguid: $(Guid $name)`n" | Set-Content "$path.meta" -Encoding UTF8 }
function Write-Asset($path, $name, $text) { $text | Set-Content $path -Encoding UTF8; Meta $path $name }

$scripts = [ordered]@{
  Health = 'public class Health : MonoBehaviour { public int maxHealth = 100; public void Damage(int amount) { } }'
  Projectile = 'public class Projectile : MonoBehaviour { public int damage = 10; public void Hit(Health target) => target.Damage(damage); }'
  Weapon = 'public class Weapon : MonoBehaviour { public Projectile projectilePrefab; public float fireRate = 2f; public void Fire() => Instantiate(projectilePrefab, transform.position, transform.rotation); }'
  PlayerController = 'public class PlayerController : MonoBehaviour { public Health health; public Weapon weapon; public float speed = 5f; }'
  EnemyAI = 'public class EnemyAI : MonoBehaviour { public Health health; public Weapon weapon; public Transform target; }'
  EnemySpawner = 'public class EnemySpawner : MonoBehaviour { public EnemyAI enemyPrefab; public int count = 5; }'
  ScoreBoard = 'public class ScoreBoard { public int Score { get; private set; } public void Add(int points) => Score += points; }'
  SaveSystem = 'public class SaveSystem { public void Save(ScoreBoard board) { } }'
  GameManager = 'public class GameManager : MonoBehaviour { public PlayerController player; public EnemySpawner spawner; private readonly ScoreBoard score = new ScoreBoard(); private readonly SaveSystem save = new SaveSystem(); }'
}
foreach ($s in $scripts.Keys) {
  Write-Asset "$Root\Assets\Scripts\$s.cs" $s "using UnityEngine;`n`nnamespace SampleGame`n{`n    $($scripts[$s])`n}"
}

foreach ($t in @(@{n='PlayerTexture'; c='#2563EB'}, @{n='EnemyTexture'; c='#DC2626'}, @{n='ProjectileTexture'; c='#F59E0B'})) {
  $bmp = New-Object System.Drawing.Bitmap 64, 64
  [System.Drawing.Graphics]::FromImage($bmp).Clear([System.Drawing.ColorTranslator]::FromHtml($t.c))
  $bmp.Save("$Root\Assets\Textures\$($t.n).png"); $bmp.Dispose(); Meta "$Root\Assets\Textures\$($t.n).png" $t.n
}

$header = "%YAML 1.1`n%TAG !u! tag:unity3d.com,2011:"
foreach ($m in @(@{n='Player'; t='PlayerTexture'}, @{n='Enemy'; t='EnemyTexture'}, @{n='Projectile'; t='ProjectileTexture'})) {
  Write-Asset "$Root\Assets\Materials\$($m.n).mat" "$($m.n)Material" @"
$header
--- !u!21 &2100000
Material:
  serializedVersion: 8
  m_ObjectHideFlags: 0
  m_Name: $($m.n)
  m_Shader: {fileID: 46, guid: 0000000000000000f000000000000000, type: 0}
  m_SavedProperties:
    serializedVersion: 3
    m_TexEnvs:
    - _MainTex:
        m_Texture: {fileID: 2800000, guid: $(Guid $m.t), type: 3}
        m_Scale: {x: 1, y: 1}
        m_Offset: {x: 0, y: 0}
    m_Floats: []
    m_Colors: []
"@
}

# A prefab: one GameObject with a Transform, an optional MeshRenderer, and MonoBehaviours (script name -> field lines).
function Write-Prefab($name, $material, $behaviours) {
  $ids = @(); $i = 0; $body = ''
  foreach ($b in $behaviours) {
    $id = 114000 + $i++; $ids += "  - component: {fileID: $id}"
    $fields = ($b.Fields | ForEach-Object { "  $_" }) -join "`n"
    $body += @"

--- !u!114 &$id
MonoBehaviour:
  m_ObjectHideFlags: 0
  m_GameObject: {fileID: 1000}
  m_Enabled: 1
  m_Script: {fileID: 11500000, guid: $(Guid $b.Script), type: 3}
  m_Name:
  m_EditorClassIdentifier:
$fields
"@
  }
  $renderer = ''
  if ($material) {
    $ids += "  - component: {fileID: 23000}"
    $renderer = @"

--- !u!23 &23000
MeshRenderer:
  m_ObjectHideFlags: 0
  m_GameObject: {fileID: 1000}
  m_Enabled: 1
  m_Materials:
  - {fileID: 2100000, guid: $(Guid "$($material)Material"), type: 2}
"@
  }
  Write-Asset "$Root\Assets\Prefabs\$name.prefab" "$($name)Prefab" @"
$header
--- !u!1 &1000
GameObject:
  m_ObjectHideFlags: 0
  m_Component:
  - component: {fileID: 4000}
$($ids -join "`n")
  m_Layer: 0
  m_Name: $name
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
  m_Father: {fileID: 0}$renderer$body
"@
}
$projectile = "{fileID: 114000, guid: $(Guid 'ProjectilePrefab'), type: 3}"
Write-Prefab 'Projectile' 'Projectile' @(@{Script='Projectile'; Fields=@('damage: 10')})
Write-Prefab 'Player' 'Player' @(
  @{Script='PlayerController'; Fields=@('health: {fileID: 114001}', 'weapon: {fileID: 114002}', 'speed: 5')},
  @{Script='Health'; Fields=@('maxHealth: 100')},
  @{Script='Weapon'; Fields=@("projectilePrefab: $projectile", 'fireRate: 4')})
Write-Prefab 'Enemy' 'Enemy' @(
  @{Script='EnemyAI'; Fields=@('health: {fileID: 114001}', 'weapon: {fileID: 114002}', 'target: {fileID: 0}')},
  @{Script='Health'; Fields=@('maxHealth: 40')},
  @{Script='Weapon'; Fields=@("projectilePrefab: $projectile", 'fireRate: 1')})
Write-Prefab 'Level' $null @(
  @{Script='GameManager'; Fields=@("player: {fileID: 114000, guid: $(Guid 'PlayerPrefab'), type: 3}", 'spawner: {fileID: 114001}')},
  @{Script='EnemySpawner'; Fields=@("enemyPrefab: {fileID: 114000, guid: $(Guid 'EnemyPrefab'), type: 3}", 'count: 5')})


function Commit($message) {
  git -C $Root add -A
  git -C $Root -c user.name=Demo -c user.email=demo@example.invalid -c commit.gpgsign=false commit --quiet -m $message
}
"Library/`nTemp/`nLogs/`nUserSettings/`n" | Set-Content "$Root\.gitignore" -Encoding UTF8
git -C $Root init --quiet
Commit 'Add the sample game'

# Install a copy of the exporter, as CADEX does. Then let Unity import the project and write its settings.
Copy-Item -Recurse "$repo\unity\com.gamedev.asset-dependency-visualizer" "$Root\Packages\"
$version = ((Get-Content "$Root\ProjectSettings\ProjectVersion.txt" | Where-Object { $_ -match '^m_EditorVersion:' }) -replace '^m_EditorVersion:\s*', '').Trim()
$unity = "$env:ProgramFiles\Unity\Hub\Editor\$version\Editor\Unity.exe"
if (-not (Test-Path $unity)) { throw "Install Unity $version. $unity does not exist." }
Start-Process $unity -ArgumentList '-batchmode', '-nographics', '-quit', '-projectPath', "`"$Root`"", '-logFile', "`"$Root\Logs\import.log`"" -Wait
Commit 'Install the exporter'

# The uncommitted changes: one changed script and one new script.
$health = "$Root\Assets\Scripts\Health.cs"
(Get-Content $health -Raw).Replace('public int maxHealth = 100;', 'public int maxHealth = 100; public int armor = 5;') | Set-Content $health -NoNewline
Write-Asset "$Root\Assets\Scripts\PowerUp.cs" 'PowerUp' "using UnityEngine;`n`nnamespace SampleGame`n{`n    public class PowerUp : MonoBehaviour { public int healing = 25; public void Apply(Health target) => target.Damage(-healing); }`n}"
git -C $Root status --short
