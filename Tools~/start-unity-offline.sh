#!/usr/bin/env bash
# Starts the Unity Editor for a project without internet access, using the Offline Build Support mirrors.
# macOS and Linux. (On Windows use Start-UnityOffline.ps1.)
#
# Use it offline when Unity has to download packages again: after Library was deleted, or on a machine
# that received a copy of the mirror folder.
#  - Every https://<host>/ git URL whose host has a folder under <mirror>/git is redirected to that folder
#    (git url.<base>.insteadOf, for the Unity process only; Packages/manifest.json keeps its remote URLs).
#  - Registry packages missing from Unity's global package cache are copied from <mirror>/registry-cache.
#  - UNITY_OFFLINE_BUILD_NETWORK=offline, so Android builds use the local Maven mirror.
#
# Usage: start-unity-offline.sh [--project <folder>] [--unity <editor executable>] [--mirror <folder>] [Unity arguments...]
# Example: ./start-unity-offline.sh --project ~/Projects/MyGame -batchmode -quit -logFile /tmp/unity.log
set -euo pipefail

project="$PWD"
unity=""
mirror="${UNITY_OFFLINE_BUILD_UPM_MIRROR:-$HOME/.unity-offline-build/upm}"
unity_args=()
while [ $# -gt 0 ]; do
    case "$1" in
        --project) project="$2"; shift 2 ;;
        --unity) unity="$2"; shift 2 ;;
        --mirror) mirror="$2"; shift 2 ;;
        *) unity_args+=("$1"); shift ;;
    esac
done

project="$(cd "$project" && pwd)"
version_file="$project/ProjectSettings/ProjectVersion.txt"
[ -f "$version_file" ] || { echo "Not a Unity project (ProjectSettings/ProjectVersion.txt is missing): $project" >&2; exit 1; }

if [ -z "$unity" ]; then
    version="$(sed -n 's/^m_EditorVersion:[[:space:]]*\([^[:space:]]*\).*/\1/p' "$version_file" | head -n 1)"
    if [ "$(uname -s)" = "Darwin" ]; then
        unity="/Applications/Unity/Hub/Editor/$version/Unity.app/Contents/MacOS/Unity"
    else
        unity="$HOME/Unity/Hub/Editor/$version/Editor/Unity"
    fi
fi
[ -x "$unity" ] || { echo "Unity Editor not found: $unity. Pass --unity." >&2; exit 1; }

git_root="$mirror/git"
[ -d "$git_root" ] || { echo "The Unity package mirror is empty: $git_root. Open the project once with internet access first." >&2; exit 1; }

# Git URL redirection for this process tree only.
index=0
for host_folder in "$git_root"/*/; do
    [ -d "$host_folder" ] || continue
    host="$(basename "$host_folder")"
    base="file://${host_folder%/}/"
    export "GIT_CONFIG_KEY_$index=url.$base.insteadOf"
    export "GIT_CONFIG_VALUE_$index=https://$host/"
    echo "Redirecting https://$host/ to $base"
    index=$((index + 1))
done
export GIT_CONFIG_COUNT="$index"
export UNITY_OFFLINE_BUILD_NETWORK=offline

# Registry packages: copy what Unity's global cache lacks.
if [ -n "${UPM_CACHE_ROOT:-}" ]; then
    unity_cache="$UPM_CACHE_ROOT"
elif [ "$(uname -s)" = "Darwin" ]; then
    unity_cache="$HOME/Library/Unity/cache"
else
    unity_cache="${XDG_CONFIG_HOME:-$HOME/.config}/unity3d/cache"
fi
registry_mirror="$mirror/registry-cache"
copied=0
if [ -d "$registry_mirror" ]; then
    while IFS= read -r -d '' file; do
        relative="${file#"$registry_mirror"/}"
        case "$relative" in *.lock|*.offline-build-part*) continue ;; esac
        target="$unity_cache/$relative"
        [ -e "$target" ] && continue
        mkdir -p "$(dirname "$target")"
        cp "$file" "$target"
        copied=$((copied + 1))
    done < <(find "$registry_mirror" -type f -print0)
fi
echo "Registry cache: $copied files restored to $unity_cache"

exec "$unity" -projectPath "$project" "${unity_args[@]+"${unity_args[@]}"}"
