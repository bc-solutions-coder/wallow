#!/usr/bin/env bash
# Load a matched pair of CI artifacts on the target Docker engine.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
[[ $# == 2 ]] || { echo "Usage: ./wallow import APP.tar.gz INFRA.tar.gz" >&2; exit 2; }
[[ -r $here/images.lock ]] || { echo "Use the deployment bundle from the same main CI run." >&2; exit 1; }
{
  read -r revision
  read -r app infra
} < "$here/images.lock"
[[ $revision =~ ^[0-9a-f]{40}$ ]] || exit 1
check() {
  local actual
  actual=$(sha256sum < "$1")
  [[ ${actual%% *} == "$2" ]] || { echo "Image archive does not match this deployment bundle." >&2; exit 1; }
}
check "$1" "$app"
check "$2" "$infra"
case $(docker version --format '{{.Server.Os}}/{{.Server.Arch}}') in
  linux/amd64) platform=amd64 ;;
  linux/arm64) platform=arm64 ;;
  *) echo "Use a Linux amd64 or arm64 engine." >&2; exit 1 ;;
esac
docker load -i "$1"
docker load -i "$2"
while read -r repository amd64 arm64; do
  source=$amd64
  if [[ $platform == arm64 ]]; then source=$arm64; fi
  [[ $(docker image inspect --format '{{.Os}}/{{.Architecture}}' "$source") == "linux/$platform" ]] || exit 1
  docker tag "$source" "$repository:sha-$revision"
done < <(tail -n +3 "$here/images.lock")
echo "Local images ready. Use sha-$revision as VERSION."
