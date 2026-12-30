import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { dirname, join, resolve } from "node:path";
import { test } from "node:test";

test("the stack follows resolved versions, consumers and local images on each build", (t) => {
  const output = resolve(".docfx");
  mkdirSync(output, { recursive: true });
  const root = mkdtempSync(join(output, "stack-test-"));
  t.after(() => rmSync(root, { recursive: true, force: true }));
  function write(path, data) {
    const file = join(root, path);
    mkdirSync(dirname(file), { recursive: true });
    writeFileSync(file, typeof data === "string" ? data : JSON.stringify(data));
  }
  function generate() {
    execFileSync("dotnet", ["run", "--project", "scripts/docs-stack", "--", root]);
    return readFileSync(join(root, ".docfx/technology-stack.md"), "utf8");
  }

  write(".nvmrc", "24\n");
  write("api/global.json", { sdk: { version: "11.0.101" } });
  write("package.json", { packageManager: "pnpm@11.24.0" });
  write(".config/dotnet-tools.json", { tools: { docfx: { version: "2.82.0" } } });
  write("apps/demo/package.json", { name: "demo", description: "Demo | App" });
  write(
    "docker/docker-compose.yml",
    "services:\n  db:\n    image: postgres:18\n    environment: { KEY: PRIVATE }\n",
  );
  const project = (path) => ({
    path: join(root, "api", path, "Demo.csproj"),
    frameworks: [
      {
        topLevelPackages: [{ id: "Demo.Core", requestedVersion: "1.*", resolvedVersion: "1.8.0" }],
        transitivePackages: [{ id: "Indirect", resolvedVersion: "2.0.0" }],
      },
    ],
  });
  write(".docfx/nuget.json", { projects: [project("src/Modules/Orders"), project("tests/Demo")] });
  write(
    "pnpm-lock.yaml",
    `importers:
  apps/demo:
    dependencies:
      '@demo/view': {version: '1.2.3(react@19)'}
      internal: {version: 'link:../../packages/internal'}
  .:
    devDependencies:
      '@demo/view': {version: '2.0.0'}
`,
  );
  const first = generate();
  assert.match(first, /Demo\.Core.*1\.8\.0.*Orders, Tests/);
  assert.match(first, /@demo\/view.*1\.2\.3.*demo/);
  assert.match(first, /@demo\/view.*2\.0\.0.*root/);
  assert.match(first, /postgres:18/);
  assert.ok(first.includes(String.raw`Demo \| App`));
  assert.doesNotMatch(first, /PRIVATE|Indirect|internal|react@19/);

  write(
    "pnpm-lock.yaml",
    "importers:\n  .:\n    optionalDependencies:\n      added: {version: '3.2.1'}\n",
  );
  write("docker/docker-compose.yml", "services:\n  db:\n    image: postgres:19\n");
  const second = generate();
  assert.match(second, /added.*3\.2\.1/);
  assert.match(second, /postgres:19/);
  assert.doesNotMatch(second, /@demo\/view|apps\/demo|postgres:18/);
});

// Check the actual DocFX artifacts. A missing Markdown include may only emit a build warning.
test("DocFX links and indexes the current technology stack", () => {
  const path = "getting-started/technology-stack.html";
  const read = (file) => JSON.parse(readFileSync(join(".docfx", file), "utf8"));
  const toc = read("_site/toc.json");
  assert.ok(toc.items.some((section) => section.items?.some((item) => item.href === path)));
  const { summary } = read("_site/index.json")[path];
  assert.match(summary, /npm packages/);
  for (const project of read("nuget.json").projects) {
    for (const framework of project.frameworks) {
      for (const { id, resolvedVersion } of framework.topLevelPackages ?? []) {
        const entry = `${id} ${resolvedVersion}`;
        assert.ok(summary.includes(entry), `Missing from the DocFX search index: ${entry}`);
      }
    }
  }
});
