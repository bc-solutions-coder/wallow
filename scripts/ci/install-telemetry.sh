# Sourced by the package checks. The caller owns a temporary consumer_dir and its cleanup.
install_telemetry() {
  local scenario="$1" archive version compiler key
  shift
  cd "$repo_root"
  case "$(realpath "$consumer_dir")/" in
    "$repo_root"/*) echo "Use a TMPDIR outside the checkout" >&2; return 1 ;;
  esac
  unset NODE_PATH NODE_OPTIONS
  # Local OTEL settings must never divert a proof to the caller's collector.
  for key in "${!OTEL_@}" "${!WALLOW_OTLP_@}" "${!WALLOW_TELEMETRY_@}" "${!Telemetry__@}"; do
    unset "$key"
  done
  if (( $# )); then
    if [[ $# != 2 || $1 != --version || ! ${2:-} =~ ^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$ || -n ${CI_PACKAGE_DIR:-} ]]; then
      echo "Use --version X.Y.Z for a published release, without CI_PACKAGE_DIR" >&2
      return 2
    fi
    version="$2"
    # Use the caller's read-only npm credentials only for the explicit registry check.
    (cd "$consumer_dir" && npm pack --ignore-scripts --silent --registry=https://npm.pkg.github.com \
      "@bc-solutions-coder/telemetry@$version" >/dev/null)
    archive="$consumer_dir/bc-solutions-coder-telemetry-$version.tgz"
  else
    version="$(node -p "require('./packages/telemetry/package.json').version")"
    if [[ -n ${CI_PACKAGE_DIR:-} ]]; then
      archive="$(realpath -e "$CI_PACKAGE_DIR/telemetry.tgz")"
    else
      pnpm exec turbo run build --filter=@bc-solutions-coder/telemetry...
      archive="$consumer_dir/telemetry.tgz"
      pnpm --dir packages/telemetry pack --out "$archive"
    fi
  fi
  test -s "$archive"
  unset NODE_AUTH_TOKEN NPM_TOKEN GITHUB_TOKEN NPM_CONFIG_USERCONFIG
  local -a packages=("$archive")
  if [[ $scenario != browser ]]; then
    compiler="$(awk '$1 == "typescript:" {print $2;exit}' pnpm-workspace.yaml)"
    packages+=("typescript@$compiler" '@types/node@24')
  fi
  if [[ $scenario == artifact ]]; then
    packages+=(protobufjs@8.8.1 "playwright@$(sed -n 's/^  playwright@\([0-9.]*\):$/\1/p' pnpm-lock.yaml | head -1)")
  fi
  cd "$consumer_dir"
  printf '%s\n' '{"private":true,"type":"module"}' > package.json
  npm install --ignore-scripts --prefer-offline --no-audit --no-fund --registry=https://registry.npmjs.org "${packages[@]}"
  node --input-type=module - "$version" <<'JS'
import assert from 'node:assert/strict';
import {readFileSync,realpathSync} from 'node:fs';
import {resolve} from 'node:path';
import {fileURLToPath} from 'node:url';
const name = '@bc-solutions-coder/telemetry';
const root = resolve('node_modules',name);
const manifest = JSON.parse(readFileSync(resolve(root,'package.json')));
assert.equal(manifest.name,name);
assert.equal(manifest.version,process.argv[2]);
for (const [entry,file] of [[name,'index.js'],[name+'/server','server.js']]) {
  assert.equal(realpathSync(fileURLToPath(import.meta.resolve(entry))),resolve(root,'dist',file));
}
JS
}
