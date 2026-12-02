#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../.."
export DOTNET_ROOT='E:/dsh/workspace/rimworld/tools/dotnet10'
export TEMP='E:/dsh/workspace/rimworld/rimworld-coop/client/Tests/StorageRuntime/tmp'
export TMP="$TEMP" TMPDIR="$TEMP"
export DOTNET_CLI_HOME="$TEMP/cli" NUGET_PACKAGES="$TEMP/nuget"
export XDG_CACHE_HOME="$TEMP/cache" XDG_CONFIG_HOME="$TEMP/config" HOME="$TEMP/home"
export DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_GENERATE_ASPNET_CERTIFICATE=false MSBUILDDISABLENODEREUSE=1 DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE=true
mkdir -p "$TEMP" "$DOTNET_CLI_HOME" "$NUGET_PACKAGES" "$HOME"
build_args=()
if [[ "${1:-}" == '--baseline-zones' ]]; then
  build_args+=('-p:ZoneSyncSource=../../_lab/storage-repro/ZoneSync.baseline.cs.txt')
  shift
fi
"$DOTNET_ROOT/dotnet.exe" run --project Tests/StorageRuntime/StorageRuntime.csproj --no-launch-profile "${build_args[@]}" -- "$@"
