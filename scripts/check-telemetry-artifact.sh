#!/usr/bin/env bash
set -euo pipefail
repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
consumer_dir="$(mktemp -d)"
trap 'rm -rf "$consumer_dir"' EXIT
source "$repo_root/scripts/ci/install-telemetry.sh"
install_telemetry artifact "$@"
cp -R "$repo_root/tests/observability/otlp" .
cp "$repo_root/packages/telemetry/scripts/fork-example.mjs" "$repo_root/packages/telemetry/scripts/check-fork-example.mjs" .
cat > consumer.ts <<'TS'
import { initializeBrowserTelemetry } from '@bc-solutions-coder/telemetry';
import { initializeTelemetry, createBrowserRelay } from '@bc-solutions-coder/telemetry/server';
export const browser = () => initializeBrowserTelemetry({ relayPath: '/telemetry' });
export const server = () => initializeTelemetry({ endpoint: 'http://localhost:1', credential: 'test.credential' });
export const relay = () => createBrowserRelay({ endpoint: 'http://localhost:1', credential: 'test.credential', origin: 'http://localhost', resolveSession: async () => undefined });
TS
./node_modules/.bin/tsc --noEmit --module NodeNext --moduleResolution NodeNext --target ES2022 --skipLibCheck false consumer.ts
./node_modules/.bin/tsc --allowJs --checkJs --noEmit --strict --module NodeNext --moduleResolution NodeNext --target ES2023 --types node fork-example.mjs
node --input-type=module <<'JS'
import assert from 'node:assert/strict';
import { createServer } from 'node:http';
import { readFile } from 'node:fs/promises';
import { once } from 'node:events';
import { spawn } from 'node:child_process';
import { join } from 'node:path';
import protobuf from 'protobufjs';

const before = process.listenerCount('uncaughtExceptionMonitor');
const { initializeTelemetry } = await import('@bc-solutions-coder/telemetry/server');
assert.equal(process.listenerCount('uncaughtExceptionMonitor'),before);
const manifest = JSON.parse(await readFile('node_modules/@bc-solutions-coder/telemetry/package.json', 'utf8'));
assert.ok(!JSON.stringify(manifest.dependencies ?? {}).match(/workspace:|catalog:/));
assert.ok(manifest.dependencies['@opentelemetry/api']);
const schema = new protobuf.Root();
schema.resolvePath = (_,path) => join('otlp',path);
schema.loadSync('opentelemetry/proto/collector/logs/v1/logs_service.proto');
const logs = schema.lookupType('opentelemetry.proto.collector.logs.v1.ExportLogsServiceRequest');
const reply = schema.lookupType('opentelemetry.proto.collector.logs.v1.ExportLogsServiceResponse');
const records = [];
let rejectNext = false;
const server = createServer(async (req, res) => {
  assert.equal(req.url,'/v1/logs');
  assert.equal(req.headers.authorization,'Bearer test.credential');
  assert.equal(req.headers['content-type'],'application/x-protobuf');
  const chunks=[]; for await (const chunk of req) chunks.push(chunk);
  const request = logs.decode(Buffer.concat(chunks));
  for (const resource of request.resourceLogs) {
    for (const scope of resource.scopeLogs) records.push(...scope.logRecords);
  }
  res.writeHead(200,{'content-type':'application/x-protobuf'});
  if(rejectNext) {
    rejectNext=false;
    res.end(reply.encode({partialSuccess:{rejectedLogRecords:1}}).finish());
  } else res.end();
});
await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
const options = { endpoint: `http://127.0.0.1:${server.address().port}`, credential: 'test.credential' };
const telemetry = initializeTelemetry(options);
try {
  assert.equal(initializeTelemetry(options),telemetry);
  assert.equal(process.listenerCount('uncaughtExceptionMonitor'),before+1);
  telemetry.logger.info('artifact.verified', { email: 'PRIVATE@example.com' });
  await telemetry.flush();
  assert.equal(records[0].body.stringValue,'artifact.verified');
  assert.equal(telemetry.stats().signals.logs.accepted,1);
  await telemetry.shutdown();
  assert.equal(process.listenerCount('uncaughtExceptionMonitor'),before);

  // Node exits naturally. The emergency path only suppresses a known, accepted error.
  for (const [alreadySent,partial,count] of [[false,false,1],[true,false,1],[true,true,2]]) {
    const start=records.length;
    rejectNext=partial;
    const child=spawn(process.execPath,['--input-type=module','-e',`
      import {initializeTelemetry} from '@bc-solutions-coder/telemetry/server';
      let text = "";
      for await (const chunk of process.stdin) text+=chunk;
      const {options,alreadySent}=JSON.parse(text);
      const telemetry=initializeTelemetry(options);
      const error=new Error('PRIVATE crash');
      if(alreadySent){telemetry.captureException(error);await telemetry.flush();}
      throw error;
    `],{stdio:['pipe','ignore','ignore'],timeout:15000});
    child.stdin.end(JSON.stringify({options,alreadySent}));
    const [code]=await once(child,'exit');
    assert.equal(code,1);
    assert.deepEqual(records.slice(start).map(r=>r.body.stringValue),Array(count).fill('exception.unexpected'));
  }
  assert.ok(!JSON.stringify(records).includes('PRIVATE'));
  console.log(JSON.stringify({ version: manifest.version, isolatedInstall: true, declarations: true, nodeRuntime: true, fatalExit:true }));
} finally { await telemetry.shutdown(); server.close(); }
JS
# Install the host only after checking the package without a host SDK.
sdk_version="$(awk '/@opentelemetry\/sdk-node/ { print $2;exit }' "$repo_root/pnpm-workspace.yaml")"
npm install --ignore-scripts --prefer-offline --no-audit --no-fund --registry=https://registry.npmjs.org \
  "@opentelemetry/sdk-node@$sdk_version"
node check-fork-example.mjs
