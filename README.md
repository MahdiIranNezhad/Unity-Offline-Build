# Offline Build Support

Build Android players with Unity **without internet access**.

A normal Unity Android build needs the internet twice: Gradle downloads the Android libraries and
plugins, and the Unity Package Manager downloads git and registry packages whenever it has to resolve
them again. This package keeps local mirrors of both, refreshes them every time the machine is online,
and switches Android builds to those mirrors when the machine is offline.

- **Online builds are unchanged.** Gradle runs exactly as Unity configures it; the package only copies
  what Gradle and the Package Manager already downloaded into the mirrors.
- **Offline builds** run Gradle in offline mode against the local Maven mirror and add git packages
  from the local package mirror.
- Works with any project: default or custom Gradle templates, External Dependency Manager (EDM4U),
  IL2CPP or Mono, APK or AAB, exported projects.
- Android only. Unity 2022.3 and Unity 6. Editors on Windows, macOS and Linux.

## Installation

Package Manager > **+** > **Add package from git URL**:

```
https://github.com/MahdiIranNezhad/unity-offline-build.git
```

or add to `Packages/manifest.json`:

```json
"com.mahdiirannezhad.offlinebuild": "https://github.com/MahdiIranNezhad/unity-offline-build.git#v1.0.0"
```

The package is active as soon as it is installed. Open the project and build for Android **once with
internet access**: that fills both mirrors. From then on, Android builds work offline.

## How it works

### Gradle (Maven) mirror

| When | What happens |
| --- | --- |
| Editor opens (online) | Background copy of Gradle's cache into the Maven mirror. |
| Before an Android build | The package decides online/offline: in `Auto` mode it tests a TCP connection to the probe hosts (default `dl.google.com:443`, or the `HTTPS_PROXY` host). |
| Online build | Nothing changes in the Gradle project. After a successful build, new files of Gradle's cache are copied into the mirror. |
| Offline build | Gradle's cache is copied into the mirror first. After Unity generates the Gradle project, a marked block is appended to its `settings.gradle`: Gradle offline mode, every non-`file:` repository removed from `pluginManagement` and `dependencyResolutionManagement`, and the mirror added first. Local file repositories of the project (`m2repository` folders, `mavenLocal`, `flatDir`) stay. |

The mirror uses the Maven layout `<group path>/<module>/<version>/<file>` with a `maven-metadata.xml`
per module (dynamic versions such as `[4.1,4.2[` keep working offline). Gradle Module Metadata files
are published under both their cached name and their repository name (for example `x-release.aar` is
also served as `x-1.0.aar`). Copying is incremental and never deletes, so the mirror also keeps
artifacts that Gradle's own 30-day cache cleanup removes.

Your `Assets/Plugins/Android/*.gradle` templates are never modified; the block is added only to the
Gradle project that Unity generates for the build.

### Unity package mirror

- `git/<host>/<path>`: a bare mirror of every git package found in `Packages/manifest.json`,
  `Packages/packages-lock.json` and the **Extra Packages** setting. Each commit pinned by the lock file
  gets a `refs/offline-build-locked/<hash>` ref, and refreshes never prune. A locked commit therefore
  stays available even after its upstream rewrites history or deletes the branch.
- `registry-cache`: a copy of Unity's global registry cache (Unity registry and scoped registries such
  as OpenUPM). New files are copied in both directions.

The package mirror is refreshed once per Editor session in the background, and before each online
Android build. Each git host is refreshed only when it is reachable.

With `Library` intact, Unity resolves packages offline from `Library/PackageCache` and its global
cache. When Unity must download git packages again offline (after `Library` was deleted, or on another
machine), start the Editor with the launcher below.

### Packages added during a build

Build scripts that add git packages during a build (for example per store or per flavour) should call
`OfflinePackages.AddPackage` instead of `UnityEditor.PackageManager.Client.Add`:

```csharp
using OfflineBuildSupport;

// Online: adds the package from its remote URL, exactly like Client.Add.
// Offline: adds it from the local package mirror (git+file URL).
bool added = OfflinePackages.AddPackage("https://github.com/owner/store-sdk.git#v2.0.0");
```

List such URLs under **Extra Packages** so that the mirror contains them before the first offline
build. A package added offline is recorded in `Packages/manifest.json` with its machine-local mirror
URL; the next time the Editor opens online it is switched back to the remote URL automatically
(or use **Tools > Offline Build Support > Restore Remote Package URLs**). Do not commit a manifest
that contains such a `git+file` URL.

## Settings

**Project Settings > Offline Build Support** (stored in `ProjectSettings/OfflineBuildSettings.asset`):

| Setting | Default | Meaning |
| --- | --- | --- |
| Enabled | on | Turns the package on or off for this project. |
| Network Mode | Auto | `Auto` probes the hosts before each Android build; `Online` and `Offline` force the mode. |
| Probe Hosts | `dl.google.com` | Hosts tested on port 443 in Auto mode. Online when any is reachable. |
| Maven Mirror Path | empty | Empty: `~/.unity-offline-build/maven`. |
| Package Mirror Path | empty | Empty: `~/.unity-offline-build/upm`. |
| Refresh On Editor Load | on | Background refresh once per Editor session. |
| Refresh Before Build | on | Refresh the package mirror before each online Android build. |
| Extra Packages | empty | Git URLs added during builds that must also be mirrored. |

Environment variables override the settings, which is useful on build servers:

| Variable | Values |
| --- | --- |
| `UNITY_OFFLINE_BUILD_NETWORK` | `auto`, `online`, `offline` |
| `UNITY_OFFLINE_BUILD_MAVEN_MIRROR` | Maven mirror folder |
| `UNITY_OFFLINE_BUILD_UPM_MIRROR` | Package mirror folder |

The package also honours `GRADLE_USER_HOME` and `UPM_CACHE_ROOT`.

Menu **Tools > Offline Build Support**: *Refresh Mirrors*, *Restore Remote Package URLs*,
*Open Mirror Folder*, *Settings*. For batch mode:

```
Unity -batchmode -quit -projectPath <project> -executeMethod OfflineBuildSupport.OfflineBuildRefresher.RefreshNow
```

## Offline Editor launcher

The scripts are in the package's `Tools~` folder (inside `Library/PackageCache/com.mahdiirannezhad.offlinebuild@<hash>/Tools~`).
They redirect the mirrored git hosts to the local mirror for the Unity process only
(`git url.<mirror>.insteadOf`, so `Packages/manifest.json` keeps its remote URLs), copy missing
registry packages into Unity's global cache, set `UNITY_OFFLINE_BUILD_NETWORK=offline`, and start the
Unity version recorded in `ProjectSettings/ProjectVersion.txt`.

Windows (PowerShell 5.1 or 7; PowerShell 7 also works on macOS and Linux):

```powershell
powershell -ExecutionPolicy Bypass -File Start-UnityOffline.ps1 -ProjectPath C:\Projects\MyGame
```

macOS and Linux:

```sh
./start-unity-offline.sh --project ~/Projects/MyGame
```

Unity arguments can follow, for example `-batchmode -quit -logFile build.log -executeMethod MyBuild.Run`.
Editors started from Unity Hub do not get the git redirection.

## Moving mirrors to another machine

Copy `~/.unity-offline-build` (or the configured folders) to the other machine, open the project
there with the launcher, and build. Both mirrors are plain folders: a Maven repository and bare git
repositories.

## Limits

- **Unity license.** Unity Personal stays activated offline for a limited period after its last
  online license refresh (about 30 days at the time of writing). This package does not change Unity
  licensing; connect at least once in that period, or use a license type that supports offline
  activation (for example a Build Server or a serial-based license).
- **New dependencies need one online build.** A new Android library or package version is only in the
  mirrors after an online build (or Editor session) has downloaded it. This includes the dependencies
  of a package that is added during a build: a registry dependency that this machine never downloaded
  cannot be installed offline. Add such a package once online (it can be removed again afterwards)
  so that Unity's cache and the mirror contain its dependencies.
- **Repositories declared in build files.** The offline block handles repositories declared in
  `settings.gradle` (the Unity 2022.3 and Unity 6 default). Repositories that a custom
  `baseProjectTemplate.gradle` declares under `allprojects` or `buildscript` are still resolved by
  Gradle in offline mode from Gradle's own cache, but not from the mirror.
- **Android only.** iOS (CocoaPods) is not covered.
- Git must be on `PATH` for the package mirror.

## Testing

The package ships EditMode tests. Add the package to `testables` in `Packages/manifest.json`:

```json
"testables": [ "com.mahdiirannezhad.offlinebuild" ]
```

and run them from the Test Runner, or:

```
Unity -batchmode -projectPath <project> -runTests -testPlatform EditMode -assemblyNames OfflineBuildSupport.Editor.Tests -testResults results.xml
```

## License

[MIT](LICENSE.md)
