<#
.SYNOPSIS
    DWDN synchronization: working module copy -> Dedicated Server (DaewdenM + DWDN_TRY),
    the dedicated server bin folder and the optional banAImod mirror.

.PARAMETER ModuleDir
    Working module copy (clone/checkout with SubModule.xml). Defaults to the script's
    folder, and if there is none — the author's previous E:\...\Modules\DWDN_TRY path.

.PARAMETER BannerlordDir
    The "Mount & Blade II Bannerlord" game folder. Defaults to the BANNERLORD_DIR
    environment variable, otherwise the module's <game>\Modules\<module> location,
    otherwise Steam steamapps\common, otherwise the author's previous E: path.

.PARAMETER DedicatedServerDir
    The "Mount & Blade II Dedicated Server" root. Defaults to the BANNERLORD_SERVER_DIR
    environment variable, otherwise <steamapps\common>\Mount & Blade II Dedicated Server.

.PARAMETER BanAiDir
    Additional developer mirror (defaults to d:\banAImod\DWDN_TRY — used only when
    d:\banAImod exists). The value "-" disables the mirror entirely.

.PARAMETER Force
    Do not ask for confirmation before stopping game/server processes.

.EXAMPLE
    .\sync_all.ps1 -BannerlordDir "D:\Games\Mount & Blade II Bannerlord" -BanAiDir "-" -Force
#>
[CmdletBinding()]
param(
    [string]$ModuleDir = "",
    [string]$BannerlordDir = "",
    [string]$DedicatedServerDir = "",
    [string]$BanAiDir = "",
    [switch]$Force
)

$ErrorActionPreference = "Stop"

Write-Host "==================================================" -ForegroundColor Cyan
Write-Host " [DWDN] Sacred Sync Ritual: DWDN_TRY -> DaewdenM (Dedicated Server)" -ForegroundColor Cyan
Write-Host "==================================================" -ForegroundColor Cyan

function Test-ModuleRoot([string]$Path) {
    return (-not [string]::IsNullOrWhiteSpace($Path)) -and (Test-Path (Join-Path $Path "SubModule.xml"))
}

function Test-BannerlordRoot([string]$Path) {
    return (-not [string]::IsNullOrWhiteSpace($Path)) -and (Test-Path (Join-Path $Path "bin\Win64_Shipping_Client"))
}

function Find-SteamCommon([string]$fromPath) {
    $curr = Get-Item -LiteralPath $fromPath -ErrorAction SilentlyContinue
    while ($curr -ne $null -and $curr.Parent -ne $null) {
        if ($curr.Name -eq "common") { return $curr.FullName }
        $curr = $curr.Parent
    }
    $drive = (Get-Item -LiteralPath $fromPath).Root.Name
    foreach ($c in @(
        (Join-Path $drive "SteamLibrary\steamapps\common"),
        "E:\SteamLibrary\steamapps\common",
        "D:\SteamLibrary\steamapps\common",
        "C:\Program Files (x86)\Steam\steamapps\common",
        "C:\SteamLibrary\steamapps\common"
    )) {
        if (Test-Path $c) { return $c }
    }
    return $null
}

# 0. Resolution of directories: explicit parameters -> environment variables -> auto-detection
if (-not $ModuleDir) {
    $ModuleDir = if (Test-ModuleRoot $PSScriptRoot) { $PSScriptRoot }
                 else { "E:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord\Modules\DWDN_TRY" }
}
$resolvedMaster = Resolve-Path -LiteralPath $ModuleDir -ErrorAction SilentlyContinue
if (-not $resolvedMaster -or -not (Test-ModuleRoot $resolvedMaster.Path)) {
    Write-Host "Module not found at '$ModuleDir' (no SubModule.xml). Specify -ModuleDir." -ForegroundColor Red
    exit 1
}
$masterDir = $resolvedMaster.Path

if (-not $BannerlordDir) { $BannerlordDir = $env:BANNERLORD_DIR }
if (-not $BannerlordDir) {
    # Module inside <game>\Modules\<module>: the game folder sits above Modules.
    $modulesDir = Split-Path $masterDir -Parent
    if ((Split-Path $modulesDir -Leaf) -eq "Modules") {
        $candidate = Split-Path $modulesDir -Parent
        if (Test-BannerlordRoot $candidate) { $BannerlordDir = $candidate }
    }
}
if (-not $BannerlordDir) {
    $steamCommon = Find-SteamCommon $masterDir
    if ($steamCommon) {
        $candidate = Join-Path $steamCommon "Mount & Blade II Bannerlord"
        if (Test-BannerlordRoot $candidate) { $BannerlordDir = $candidate }
    }
}
if (-not $BannerlordDir) {
    # Previous author's layout as the last fallback.
    $candidate = "E:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord"
    if (Test-BannerlordRoot $candidate) { $BannerlordDir = $candidate }
}
if (-not $BannerlordDir) {
    Write-Host "Game folder 'Mount & Blade II Bannerlord' not found. Specify -BannerlordDir or BANNERLORD_DIR." -ForegroundColor Red
    exit 1
}

if (-not $DedicatedServerDir) { $DedicatedServerDir = $env:BANNERLORD_SERVER_DIR }
if (-not $DedicatedServerDir) {
    $serverCandidates = @(
        (Join-Path (Split-Path $BannerlordDir -Parent) "Mount & Blade II Dedicated Server"),
        (Join-Path (Find-SteamCommon $masterDir) "Mount & Blade II Dedicated Server")
    )
    foreach ($c in $serverCandidates) {
        if ($c -and (Test-Path $c)) { $DedicatedServerDir = $c; break }
    }
}
if (-not $DedicatedServerDir) {
    Write-Host "Dedicated Server not found. Specify -DedicatedServerDir or BANNERLORD_SERVER_DIR." -ForegroundColor Red
    exit 1
}

$useBanAiDir = $false
if ($BanAiDir -eq "-") {
    $BanAiDir = ""
} elseif ($BanAiDir) {
    $useBanAiDir = $true
} elseif (Test-Path "d:\banAImod") {
    $BanAiDir = "d:\banAImod\DWDN_TRY"
    $useBanAiDir = $true
}

Write-Host ("Module:            {0}" -f $masterDir)              -ForegroundColor Gray
Write-Host ("Game:              {0}" -f $BannerlordDir)          -ForegroundColor Gray
Write-Host ("Dedicated Server:  {0}" -f $DedicatedServerDir)     -ForegroundColor Gray
Write-Host ("banAi mirror:      {0}" -f $(if ($useBanAiDir) { $BanAiDir } else { "<disabled>" })) -ForegroundColor Gray

$serverRoot    = $DedicatedServerDir
$serverDir     = Join-Path $serverRoot "Modules\DaewdenM"
$serverDir2    = Join-Path $serverRoot "Modules\DWDN_TRY"
$serverBinDir  = Join-Path $serverRoot "bin\Win64_Shipping_Server"
$banAiDir      = $BanAiDir

$masterClientDll = "$masterDir\bin\Win64_Shipping_Client\DWDN_Script.dll"
$masterClientPdb = "$masterDir\bin\Win64_Shipping_Client\DWDN_Script.pdb"
$masterFluidDll  = "$masterDir\bin\Win64_Shipping_Client\libfluidsynth-3.dll"
$masterSndDll    = "$masterDir\bin\Win64_Shipping_Client\sndfile.dll"
$masterServerDll = "$masterDir\bin\Win64_Shipping_Server\DWDN_Script.Server.dll"
$masterServerPdb = "$masterDir\bin\Win64_Shipping_Server\DWDN_Script.Server.pdb"

# 1. Stop game/server processes holding file locks — exact names only, after confirmation
$procNames = @(
    "Bannerlord",
    "Bannerlord.x64",
    "Bannerlord.Native",
    "DedicatedCustomServer",
    "DedicatedCustomServer.Starter"
)
$procs = @(Get-Process | Where-Object { $procNames -contains $_.ProcessName })
if ($procs.Count -gt 0) {
    $procList = ($procs | ForEach-Object { "$($_.ProcessName) (PID $($_.Id))" }) -join ", "
    $answer = "y"
    if (-not $Force) {
        $answer = Read-Host "Detected: $procList. Stop them to release DLL locks? [y/N]"
    }
    if ($answer -match '^(y|yes|д|да)$') {
        Write-Host "Terminating game/server processes to release DLL locks..." -ForegroundColor Yellow
        $procs | Stop-Process -Force -ErrorAction SilentlyContinue
        Start-Sleep -Milliseconds 500
    } else {
        Write-Host "Cancellation: processes were not stopped. Close the game/server manually or re-run with -Force." -ForegroundColor Red
        exit 1
    }
}

# Generate the custom playback clips from the local Native package.
$luteClips = "AssetPackages\dwdn_lute_clips.tpac"
& (Join-Path $masterDir "Tools\Build-LuteClips.ps1") `
    -NativeClips (Join-Path $BannerlordDir "Modules\Native\AssetPackages\animation_clips.tpac") `
    -OutputPath (Join-Path $masterDir $luteClips)

# 2. Ensure target directories exist
$targetDirs = @(
    "$serverDir\bin\Win64_Shipping_Client",
    "$serverDir\bin\Win64_Shipping_Server",
    "$serverDir2\bin\Win64_Shipping_Client",
    "$serverDir2\bin\Win64_Shipping_Server",
    "$serverBinDir",
    "$serverDir\ModuleData\scripts",
    "$serverDir2\ModuleData\scripts"
)
if ($useBanAiDir) {
    $targetDirs += "$banAiDir\bin\Win64_Shipping_Client"
    $targetDirs += "$banAiDir\ModuleData\scripts"
}
$targetDirs | ForEach-Object {
    if (-not (Test-Path $_)) { New-Item -ItemType Directory -Force -Path $_ | Out-Null }
}

# 3. Deploy DLLs & PDBs to Dedicated Server (DaewdenM + DWDN_TRY + server bin)
Write-Host "Deploying server binaries..." -ForegroundColor Gray
Copy-Item $masterClientDll "$serverDir\bin\Win64_Shipping_Client\DWDN_Script.dll" -Force
Copy-Item $masterClientDll "$serverDir2\bin\Win64_Shipping_Client\DWDN_Script.dll" -Force
Copy-Item $masterClientDll "$serverBinDir\DWDN_Script.dll" -Force
if (Test-Path $masterClientPdb) { 
    Copy-Item $masterClientPdb "$serverDir\bin\Win64_Shipping_Client\DWDN_Script.pdb" -Force 
    Copy-Item $masterClientPdb "$serverDir2\bin\Win64_Shipping_Client\DWDN_Script.pdb" -Force 
    Copy-Item $masterClientPdb "$serverBinDir\DWDN_Script.pdb" -Force 
}

# Native FluidSynth client audio DLLs (x64)
foreach ($nativeDll in @($masterFluidDll, $masterSndDll)) {
    if (Test-Path $nativeDll) {
        $dllName = Split-Path $nativeDll -Leaf
        Copy-Item $nativeDll "$serverDir\bin\Win64_Shipping_Client\$dllName" -Force
        Copy-Item $nativeDll "$serverDir2\bin\Win64_Shipping_Client\$dllName" -Force
        if ($useBanAiDir) { Copy-Item $nativeDll "$banAiDir\bin\Win64_Shipping_Client\$dllName" -Force }
        $gameClientBin = Join-Path $BannerlordDir "bin\Win64_Shipping_Client"
        if (Test-Path $gameClientBin) {
            Copy-Item $nativeDll (Join-Path $gameClientBin $dllName) -Force
        }
    }
}

Copy-Item $masterServerDll "$serverDir\bin\Win64_Shipping_Client\DWDN_Script.Server.dll" -Force
Copy-Item $masterServerDll "$serverDir\bin\Win64_Shipping_Server\DWDN_Script.Server.dll" -Force
Copy-Item $masterServerDll "$serverDir2\bin\Win64_Shipping_Client\DWDN_Script.Server.dll" -Force
Copy-Item $masterServerDll "$serverDir2\bin\Win64_Shipping_Server\DWDN_Script.Server.dll" -Force
Copy-Item $masterServerDll "$serverBinDir\DWDN_Script.Server.dll" -Force
if (Test-Path $masterServerPdb) {
    Copy-Item $masterServerPdb "$serverDir\bin\Win64_Shipping_Client\DWDN_Script.Server.pdb" -Force
    Copy-Item $masterServerPdb "$serverDir\bin\Win64_Shipping_Server\DWDN_Script.Server.pdb" -Force
    Copy-Item $masterServerPdb "$serverDir2\bin\Win64_Shipping_Client\DWDN_Script.Server.pdb" -Force
    Copy-Item $masterServerPdb "$serverDir2\bin\Win64_Shipping_Server\DWDN_Script.Server.pdb" -Force
    Copy-Item $masterServerPdb "$serverBinDir\DWDN_Script.Server.pdb" -Force
}

foreach ($dest in @($serverDir, $serverDir2)) {
    $packageDir = Join-Path $dest "DsAssetPackages"
    New-Item -ItemType Directory -Force -Path $packageDir | Out-Null
    Copy-Item (Join-Path $masterDir $luteClips) $packageDir -Force

    $linuxBin = Join-Path $dest "bin\Linux64_Shipping_Server"
    New-Item -ItemType Directory -Force -Path $linuxBin | Out-Null
    foreach ($extension in @("dll", "pdb")) {
        $linuxArtifact = Join-Path $masterDir "bin\Linux64_Shipping_Server\DWDN_Script.Server.$extension"
        if (Test-Path $linuxArtifact) { Copy-Item $linuxArtifact $linuxBin -Force }
    }
}

# 4. Mirror scripts from Master DWDN_TRY to Server and optional banAiDir
Write-Host "Mirroring scripts across modules..." -ForegroundColor Gray
Copy-Item "$masterDir\ModuleData\scripts\*" "$serverDir\ModuleData\scripts\" -Recurse -Force
Copy-Item "$masterDir\ModuleData\scripts\*" "$serverDir2\ModuleData\scripts\" -Recurse -Force
if ($useBanAiDir) { Copy-Item "$masterDir\ModuleData\scripts\*" "$banAiDir\ModuleData\scripts\" -Recurse -Force }

# 5. Mirror SubModule.xml
Write-Host "Mirroring SubModule.xml..." -ForegroundColor Gray
Copy-Item "$masterDir\SubModule.xml" "$serverDir\SubModule.xml" -Force
Copy-Item "$masterDir\SubModule.xml" "$serverDir2\SubModule.xml" -Force
if ($useBanAiDir) { Copy-Item "$masterDir\SubModule.xml" "$banAiDir\SubModule.xml" -Force }

# 6. Mirror XMLs
Write-Host "Mirroring XML data..." -ForegroundColor Gray
$xmlFiles = @(
    "mpclassdivisions.xml",
    "mpcharacters.xml",
    "mpcultures.xml",
    "crafting_pieces.xml",
    "crafting_templates.xml",
    "weapon_descriptions.xml",
    "artillery_config.xml",
    "dwdn_loadouts.xml",
    "project.mbproj",
    "physics_materials.xml",
    "collision_infos.xml",
    "face_animations.xml",
    "action_sets.xml",
    "action_types.xml",
    "combat_parameters.xml",
    "native_parameters.xml",
    "item_holsters.xml",
    "skins.xml",
    "item_usage_sets.xml",
    "module_sounds.xml",
    "minstrel_playlist.xml"
)
foreach ($xml in $xmlFiles) {
    $srcXml = "$masterDir\ModuleData\$xml"
    if (Test-Path $srcXml) {
        Copy-Item $srcXml "$serverDir\ModuleData\$xml" -Force
        Copy-Item $srcXml "$serverDir2\ModuleData\$xml" -Force
        if ($useBanAiDir) { Copy-Item $srcXml "$banAiDir\ModuleData\$xml" -Force }
    }
}

# 6b. Mirror client Audio resources (MIDI playlist + bundled DWDN_Minstrel.sf2; note optional 148MB FluidR3_GM.sf2 is excluded from git)
if (Test-Path "$masterDir\ModuleData\Audio") {
    Write-Host "Mirroring ModuleData\Audio (MIDI + SoundFont)..." -ForegroundColor Gray
    foreach ($audioTargetRoot in @($serverDir, $serverDir2)) {
        New-Item -ItemType Directory -Force -Path "$audioTargetRoot\ModuleData\Audio" | Out-Null
        Copy-Item "$masterDir\ModuleData\Audio\*" "$audioTargetRoot\ModuleData\Audio\" -Recurse -Force
    }
    if ($useBanAiDir) {
        New-Item -ItemType Directory -Force -Path "$banAiDir\ModuleData\Audio" | Out-Null
        Copy-Item "$masterDir\ModuleData\Audio\*" "$banAiDir\ModuleData\Audio\" -Recurse -Force
    }
}

# Mirror the instrument sound bank to both Dedicated Server modules.
if (Test-Path -LiteralPath "$masterDir\ModuleSounds" -PathType Container) {
    Write-Host "Mirroring ModuleSounds..." -ForegroundColor Gray
    foreach ($moduleTargetRoot in @($serverDir, $serverDir2)) {
        $soundTarget = Join-Path $moduleTargetRoot "ModuleSounds"
        New-Item -ItemType Directory -Force -Path $soundTarget | Out-Null
        Copy-Item "$masterDir\ModuleSounds\*" $soundTarget -Recurse -Force
    }
}

# 7. Mirror mpitems (weapons, armors, shields, banners)
if (Test-Path "$masterDir\ModuleData\mpitems") {
    Write-Host "Mirroring mpitems directory..." -ForegroundColor Gray
    New-Item -ItemType Directory -Force -Path "$serverDir\ModuleData\mpitems" | Out-Null
    New-Item -ItemType Directory -Force -Path "$serverDir2\ModuleData\mpitems" | Out-Null
    Copy-Item "$masterDir\ModuleData\mpitems\*" "$serverDir\ModuleData\mpitems\" -Recurse -Force
    Copy-Item "$masterDir\ModuleData\mpitems\*" "$serverDir2\ModuleData\mpitems\" -Recurse -Force
    if ($useBanAiDir) {
        New-Item -ItemType Directory -Force -Path "$banAiDir\ModuleData\mpitems" | Out-Null
        Copy-Item "$masterDir\ModuleData\mpitems\*" "$banAiDir\ModuleData\mpitems\" -Recurse -Force
    }
}

# 8. Mirror GUI prefabs
if (Test-Path "$masterDir\GUI") {
    Write-Host "Mirroring GUI prefabs..." -ForegroundColor Gray
    New-Item -ItemType Directory -Force -Path "$serverDir\GUI" | Out-Null
    New-Item -ItemType Directory -Force -Path "$serverDir2\GUI" | Out-Null
    Copy-Item "$masterDir\GUI\*" "$serverDir\GUI\" -Recurse -Force
    Copy-Item "$masterDir\GUI\*" "$serverDir2\GUI\" -Recurse -Force
    if ($useBanAiDir) {
        New-Item -ItemType Directory -Force -Path "$banAiDir\GUI" | Out-Null
        Copy-Item "$masterDir\GUI\*" "$banAiDir\GUI\" -Recurse -Force
    }
}

Write-Host "Sync successful! Master DWDN_TRY -> DaewdenM (Dedicated Server) fully deployed." -ForegroundColor Green
