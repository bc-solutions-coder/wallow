#!/usr/bin/env python3
"""Exercise only a disposable observability project on its private network."""
import concurrent.futures
import hashlib
import json
import os
import secrets
import time
import sys
import urllib.error
import urllib.request
import uuid
from collections import Counter

registration = str(uuid.uuid4())
key, secret = uuid.uuid4().hex, secrets.token_hex(32)
application = 'load-' + registration
management = os.environ['GATEWAY_MANAGEMENT_SECRET']
desired = dict(revision=1, clientId=application, applicationId=application,
               browserService=application+'-browser', serverService=application+'-server',
               environments=['test'], state='Enabled',
               credentials=[dict(id=key, verifier=hashlib.sha256(secret.encode()).hexdigest())], rotation=None)

def request(path, payload, control=False, extra=None, token=None):
    started = time.monotonic()
    headers = {'Content-Type': 'application/json', 'Authorization': 'Bearer '+(management if control else token or key+'.'+secret),
               'X-Wallow-Environment': 'test', 'X-Wallow-Release': 'load-1', **(extra or {})}
    body = payload if isinstance(payload, bytes) else json.dumps(payload).encode()
    try:
        with urllib.request.urlopen(urllib.request.Request(('http://gateway:8081' if control else 'http://gateway:8080')+path,
              body, headers, method='PUT' if control else 'POST'), timeout=7) as response:
            response.read()
            status = response.status
    except urllib.error.HTTPError as error:
        status = error.code
    return status, round(time.monotonic()-started, 4)

control_path = '/control/v1/registrations/'+registration
assert request(control_path, desired, True)[0] == 200
payload = dict(resourceLogs=[dict(resource=dict(attributes=[]), scopeLogs=[dict(logRecords=[dict(
    timeUnixNano=str(time.time_ns()), severityNumber=9, body=dict(stringValue='load.proof'),
    attributes=[dict(key='data', value=dict(stringValue='x'*8192))])])])])
if '--outage' in sys.argv:
    status, elapsed = request('/v1/logs', payload)
    assert status == 503, status
    control_status, control_elapsed = request(control_path, desired, True)
    assert control_status == 200 and control_elapsed < 2
    print(json.dumps(dict(collector_stopped=True, ingestion_status=status, ingestion_seconds=elapsed,
                         management_status=control_status, management_seconds=control_elapsed)))
    raise SystemExit(0)
assert request('/v1/logs', payload)[0] == 200
# Fixed ExportLogsServiceRequest with one ResourceLogs / ScopeLogs / LogRecord.
# The wire fixture carries Body.StringValue = 'load.proof'.
protobuf = bytes.fromhex("0a121210120e2a0c0a0a") + b"load.proof"
protobuf_headers = {"Content-Type": "application/x-protobuf"}
assert request('/v1/logs', protobuf, extra=protobuf_headers)[0] == 200
assert request('/v1/logs', b'x'*(1024*1024+1))[0] == 413
assert request('/v1/logs', payload, extra={'Content-Encoding':'gzip'})[0] == 415
# A distinct registration and dedicated clients avoid accidentally serializing
# the control plane and the quiet client behind the entire burst.
quiet_id = str(uuid.uuid4())
quiet_key, quiet_secret = uuid.uuid4().hex, secrets.token_hex(32)
quiet_app = 'quiet-' + quiet_id
quiet = dict(desired, clientId=quiet_app, applicationId=quiet_app,
             browserService=quiet_app+'-browser', serverService=quiet_app+'-server',
             credentials=[dict(id=quiet_key, verifier=hashlib.sha256(quiet_secret.encode()).hexdigest())])
assert request('/control/v1/registrations/'+quiet_id, quiet, True)[0] == 200


def quiet_stream():
    result = []
    for _ in range(5):
        result.append(request('/v1/logs', payload, token=quiet_key+'.'+quiet_secret))
        time.sleep(0.25)
    return result


def update():
    return [request(control_path, dict(desired, revision=n), True) for n in range(2, 10)]


statuses = Counter()
latencies = []
started = time.monotonic()
with concurrent.futures.ThreadPoolExecutor(max_workers=32) as pool, concurrent.futures.ThreadPoolExecutor(max_workers=2) as clients:
    controls = clients.submit(update)
    normal = clients.submit(quiet_stream)
    requests = [pool.submit(request, '/v1/logs', protobuf if n % 2 else payload,
                            extra=protobuf_headers if n % 2 else None) for n in range(256)]
    for item in requests:
        status, elapsed = item.result()
        statuses[status] += 1
        latencies.append(elapsed)
    control_results = controls.result()
    quiet_results = normal.result()
assert all(status == 200 for status, _ in quiet_results), quiet_results
assert set(statuses) <= {200, 429}, statuses
assert statuses[429] > 0, statuses
assert all(status == 200 for status, elapsed in control_results), control_results
assert max(elapsed for status, elapsed in control_results) < 2, control_results
with urllib.request.urlopen('http://gateway:8083/metrics') as response:
    metrics = response.read().decode()
assert 'wallow_gateway_requests_total{status="429"}' in metrics
print(json.dumps(dict(application=application, requests=256, protobuf_requests=128, protobuf_bytes=len(protobuf), json_bytes=len(json.dumps(payload).encode()),
    elapsed_seconds=round(time.monotonic()-started,3), statuses=dict(statuses),
    max_ingestion_seconds=max(latencies), max_control_seconds=max(elapsed for status,elapsed in control_results),
    quiet_successes=len(quiet_results), max_quiet_seconds=max(v for _, v in quiet_results),
    p95_seconds=sorted(latencies)[int(len(latencies)*0.95)], body_limit_status=413, compression_status=415, metrics_count_refusals=True)))
