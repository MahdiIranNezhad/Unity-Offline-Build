# Changelog

All notable changes to this package are documented in this file. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the package uses
[Semantic Versioning](https://semver.org/).

## [1.0.0] - 2026-12-02

### Added

- Android builds without internet access: the generated `settings.gradle` of an offline build is
  switched to Gradle offline mode and to a local Maven mirror; online builds are left unchanged.
- Local Maven mirror filled from Gradle's dependency cache, including `maven-metadata.xml` and Gradle
  Module Metadata file-name aliases; refreshed before and after online builds and once per Editor session.
- Local Unity package mirror: bare mirrors of all git packages (lock-file commits are pinned and never
  pruned) and a copy of Unity's global registry cache.
- `OfflinePackages.AddPackage` for build scripts that add git packages during a build.
- Project Settings page, `Tools > Offline Build Support` menu, environment-variable overrides.
- Offline Editor launchers for Windows, macOS and Linux (`Tools~`).
