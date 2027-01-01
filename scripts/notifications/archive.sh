#!/bin/sh
# Run inside a disposable BusyBox container in an empty tmpfs. The offline
# PostgreSQL volume is read-only. Replace any previously acknowledged restore
# marker in the archive, without modifying the live database.
set -eu -o pipefail
test "${#2}" -eq 64
printf '%s\n' "$2" > .wallow-restore
chmod 0444 .wallow-restore
tar cf marker.tar .wallow-restore
# One tar header and one data block, excluding the end-of-archive padding.
{
  head -c 1024 marker.tar
  tar cf - --exclude=./.wallow-restore -C "$1" .
} | gzip -c
