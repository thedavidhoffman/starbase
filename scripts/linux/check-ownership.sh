#!/bin/bash
set -euo pipefail
mkdir -p /work/repo
cd /repo
tar --exclude=bin --exclude=obj -cf - src tests tools/ffmpeg/downloads.lock.json tools/dvdnav/native-packages.lock.json tools/process-guard tools/Libdvdnav.Experiment/NuGet.Config | tar -xf - -C /work/repo
cd /work/repo
mkdir -p tools/process-guard/linux-x64
cc -Wall -Wextra -Werror -O2 tools/process-guard/process-guard.c -o tools/process-guard/linux-x64/dvd-process-guard
dotnet build tests/Starbase.Plugin.Checks
# Replace the container entrypoint instead of launching dotnet as its child:
# the official Jellyfin image also runs its managed host as PID 1.
exec tests/Starbase.Plugin.Checks/bin/Debug/net10.0/Starbase.Plugin.Checks --ownership-only --require-pid1
