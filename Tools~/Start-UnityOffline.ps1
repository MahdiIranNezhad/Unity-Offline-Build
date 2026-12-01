<#
.SYNOPSIS
Starts the Unity Editor for a project without internet access, using the Offline Build Support mirrors.

.DESCRIPTION
Use this launcher offline when Unity has to download packages again: after Library was deleted, or on a
machine that received a copy of the mirror folder.

- Every https://<host>/ git URL whose host has a folder under <mirror>/git is redirected to that folder
  (git url.<base>.insteadOf, for the Unity process only; Packages/manifest.json keeps its remote URLs).
- Registry packages missing from Unity's global package cache are copied from <mirror>/registry-cache.
- UNITY_OFFLINE_BUILD_NETWORK is set to offline, so Android builds use the local Maven mirror.

Works with Windows PowerShell 5.1 and PowerShell 7 on Windows, macOS and Linux.

.PARAMETER ProjectPath
Unity project folder. Default: the current folder.

.PARAMETER UnityPath
Unity Editor executable. Default: the Unity Hub install of the version in ProjectSettings/ProjectVersion.txt.

.PARAMETER MirrorPath
Unity package mirror folder. Default: UNITY_OFFLINE_BUILD_UPM_MIRROR, else ~/.unity-offline-build/upm.

.EXAMPLE
pwsh ./Start-UnityOffline.ps1 -ProjectPath ~/Projects/MyGame

.EXAMPLE
powershell -ExecutionPolicy Bypass -File Start-UnityOffline.ps1 -ProjectPath C:\Projects\MyGame -batchmode -quit -logFile C:\Temp\unity.log
#>
param(
    [string]$ProjectPath = (Get-Location).Path,
    [string]$UnityPath,
    [string]$MirrorPath,
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$UnityArguments
)

$ErrorActionPreference = 'Stop'
$onWindows = [System.IO.Path]::DirectorySeparatorChar -eq '\'
$onMac = (-not $onWindows) -and (Test-Path '/Applications')
$homeFolder = if ($onWindows) { $env:USERPROFILE } else { $env:HOME }

$ProjectPath = (Resolve-Path -LiteralPath $ProjectPath).Path
$versionFile = Join-Path $ProjectPath (Join-Path 'ProjectSettings' 'ProjectVersion.txt')
if (-not (Test-Path -LiteralPath $versionFile)) {
    throw "Not a Unity project (ProjectSettings/ProjectVersion.txt is missing): $ProjectPath"
}

if (-not $UnityPath) {
    $versionLine = Get-Content -LiteralPath $versionFile | Where-Object { $_ -match '^m_EditorVersion:\s*(\S+)' } | Select-Object -First 1
    $null = $versionLine -match '^m_EditorVersion:\s*(\S+)'
    $version = $Matches[1]
    if ($onWindows) {
        $UnityPath = Join-Path $env:ProgramFiles "Unity\Hub\Editor\$version\Editor\Unity.exe"
    }
    elseif ($onMac) {
        $UnityPath = "/Applications/Unity/Hub/Editor/$version/Unity.app/Contents/MacOS/Unity"
    }
    else {
        $UnityPath = Join-Path $homeFolder "Unity/Hub/Editor/$version/Editor/Unity"
    }
}
if (-not (Test-Path -LiteralPath $UnityPath)) {
    throw "Unity Editor not found: $UnityPath. Pass -UnityPath."
}

if (-not $MirrorPath) { $MirrorPath = $env:UNITY_OFFLINE_BUILD_UPM_MIRROR }
if (-not $MirrorPath) { $MirrorPath = Join-Path $homeFolder (Join-Path '.unity-offline-build' 'upm') }
$gitRoot = Join-Path $MirrorPath 'git'
if (-not (Test-Path -LiteralPath $gitRoot)) {
    throw "The Unity package mirror is empty: $gitRoot. Open the project once with internet access first."
}

# Git URL redirection for this process tree only.
$index = 0
foreach ($hostFolder in @(Get-ChildItem -LiteralPath $gitRoot -Directory)) {
    $folder = $hostFolder.FullName -replace '\\', '/'
    if (-not $folder.StartsWith('/')) { $folder = '/' + $folder }
    $mirrorBase = "file://$folder/"
    Set-Item -Path "Env:GIT_CONFIG_KEY_$index" -Value "url.$mirrorBase.insteadOf"
    Set-Item -Path "Env:GIT_CONFIG_VALUE_$index" -Value "https://$($hostFolder.Name)/"
    Write-Host "Redirecting https://$($hostFolder.Name)/ to $mirrorBase"
    $index++
}
$env:GIT_CONFIG_COUNT = "$index"
$env:UNITY_OFFLINE_BUILD_NETWORK = 'offline'

# Registry packages: copy what Unity's global cache lacks.
$unityCache = $env:UPM_CACHE_ROOT
if (-not $unityCache) {
    if ($onWindows) { $unityCache = Join-Path $env:LOCALAPPDATA 'Unity\cache' }
    elseif ($onMac) { $unityCache = Join-Path $homeFolder 'Library/Unity/cache' }
    else {
        $configHome = if ($env:XDG_CONFIG_HOME) { $env:XDG_CONFIG_HOME } else { Join-Path $homeFolder '.config' }
        $unityCache = Join-Path $configHome 'unity3d/cache'
    }
}
$registryMirror = Join-Path $MirrorPath 'registry-cache'
$copied = 0
if (Test-Path -LiteralPath $registryMirror) {
    $sourceRoot = (Resolve-Path -LiteralPath $registryMirror).Path
    foreach ($file in Get-ChildItem -LiteralPath $sourceRoot -Recurse -File) {
        if ($file.Name -like '*.lock' -or $file.Name -like '*.offline-build-part*') { continue }
        $target = Join-Path $unityCache $file.FullName.Substring($sourceRoot.Length).TrimStart('\', '/')
        if (Test-Path -LiteralPath $target) { continue }
        $null = New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target)
        Copy-Item -LiteralPath $file.FullName -Destination $target
        $copied++
    }
}
Write-Host "Registry cache: $copied files restored to $unityCache"

$arguments = @('-projectPath', $ProjectPath) + @($UnityArguments)
$batch = $UnityArguments -contains '-batchmode'
$quoted = $arguments | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }
$process = Start-Process -FilePath $UnityPath -ArgumentList $quoted -PassThru -Wait:$batch
if ($batch) {
    exit $process.ExitCode
}
