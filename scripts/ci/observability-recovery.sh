#!/usr/bin/env bash
# All directories and compose project names are generated inside the Python runner.
set -euo pipefail
cd "$(dirname "$0")/../.."
python3 docker/observability/verify-retention.py --configuration-only
# This one bounded tmpfs is the only filesystem the exhaustion probe ever writes to.
docker run --rm -i --network none --read-only --user 65534:65534 \
  --tmpfs /limited:rw,size=4m,mode=1777 --memory 64m \
  python:3.13-alpine@sha256:2dafa4c95926379dcc636436837cce19e084c7c42cf65f141e011529febca06e python -IB - <<'PY'
import errno, json, os
stats = os.statvfs("/limited")
assert 0 < stats.f_blocks * stats.f_frsize <= 4 * 1024 * 1024
states = set()
try:
    with open("/limited/fixture", "wb", buffering=0) as output:
        for _ in range(80):
            output.write(b"0" * 65536)
            stats = os.statvfs("/limited")
            used = 1 - stats.f_bavail / stats.f_blocks
            states.add("critical" if used >= .9 else "warning" if used >= .8 else "normal")
except OSError as error:
    assert error.errno == errno.ENOSPC
else:
    raise AssertionError("Expected bounded tmpfs exhaustion")
assert states == {"normal", "warning", "critical"}
print(json.dumps(dict(tmpfs="ENOSPC", states=sorted(states), host_quota_verified=False)))
PY
if [[ ${1:-} != --quota-only ]]; then
  python3 scripts/ci/observability-recovery.py "$@"
fi
