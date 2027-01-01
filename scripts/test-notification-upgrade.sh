#!/usr/bin/env bash
# Exercise both committed delivery implementations with one external test driver.
set -euo pipefail
cd "$(dirname "$0")/.."
umask 077
[[ $# == 2 ]] || { echo "Usage: $0 PREVIOUS_COMMIT CANDIDATE_COMMIT" >&2; exit 2; }
old=$(git rev-parse --verify --end-of-options "$1^{commit}")
new=$(git rev-parse --verify --end-of-options "$2^{commit}")
module=api/src/Modules/Notifications/Wallow.Notifications
project=api/tests/Modules/Notifications/Wallow.Notifications.Tests
if git diff --quiet "$old" "$new" -- "$module"; then
  echo "Select two compatible releases with distinct Notifications implementations." >&2
  exit 1
fi

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
for revision in "$old" "$new"; do
  echo "Building $revision"
  root="$work/$revision"
  mkdir "$root"
  git archive --format=tar "$revision" | tar -xf - -C "$root"
  # No change to either revision's production sources. A driver incompatible
  # with one of the versions fails the build and blocks the rehearsal.
  cp scripts/notifications/UpgradeJourney.cs "$root/$project/Infrastructure/Delivery/UpgradeJourney.cs"
  (cd "$root/api" && dotnet build "${project#api/}" --configuration Release -p:SourceRevisionId="$revision" -p:RunAnalyzers=false)
  output="$root/$project/bin/Release/net11.0"
  sha256sum <"$output/Wallow.Notifications.dll"
  mv "$output" "$work/bin-$revision"
  rm -rf "$root"
done
if cmp -s "$work/bin-$old/Wallow.Notifications.dll" "$work/bin-$new/Wallow.Notifications.dll"; then
  echo "Identical delivery binaries cannot prove compatibility." >&2
  exit 1
fi
bash scripts/notifications/upgrade.sh "$work" "$old" "$new"
