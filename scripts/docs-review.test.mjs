// Exercise real pushes against disposable local remotes. No network or repository credentials.
import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { copyFileSync, mkdirSync, mkdtempSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join, resolve } from "node:path";
import { test } from "node:test";

const script = "scripts/docs-review.mjs";
const guide = "packages/widgets/README.md";
const code = "packages/widgets/button with spaces.ts";

function fixture(t, hooks = ".husky") {
  const cwd = mkdtempSync(join(tmpdir(), "docs-review-"));
  t.after(() => rmSync(cwd, { recursive: true, force: true }));
  function run(command, args, success = true, input = "") {
    const result = spawnSync(command, args, { cwd, encoding: "utf8", input });
    const output = result.stdout + result.stderr;
    if (success) {
      assert.equal(result.status, 0, output);
    } else {
      assert.notEqual(result.status, 0, output);
    }
    return output.trim();
  }
  const git = (...args) => run("git", args);
  const push = (success, ...refs) =>
    run("git", ["-c", `core.hooksPath=${resolve(hooks)}`, "push", "origin", ...refs], success);
  const write = (path, text) => writeFileSync(join(cwd, path), text);
  function commit() {
    git("add", "--", "packages", "docs");
    git("commit", "-qm", "fixture");
    return git("rev-parse", "HEAD");
  }
  git("init", "-q", "-b", "main");
  git("config", "user.name", "Documentation test");
  git("config", "user.email", "test@example.invalid");
  git("config", "commit.gpgsign", "false");
  git("config", "core.hooksPath", join(cwd, "unused-hooks"));
  git("init", "--bare", "-q", "remote.git");
  git("remote", "add", "origin", join(cwd, "remote.git"));
  for (const path of ["packages/widgets", "docs/plans", "scripts"]) {
    mkdirSync(join(cwd, path), { recursive: true });
  }
  copyFileSync(script, join(cwd, script));
  write(guide, "Original options");
  write("docs/plans/old.md", "Historical review");
  const base = commit();
  push(true, "main");
  git("switch", "-qc", "topic");
  write(code, "export const label = 'Save';");
  const tip = commit();
  const record = (success, head, ...args) =>
    run(process.execPath, [script, "record", base, head, ...args], success);
  return { base, tip, push, write, commit, record, git, run };
}

for (const hooks of [".husky", ".githooks"]) {
  test(`${hooks} requires review for new and updated branches, even with a dirty checkout`, (t) => {
    const { base, tip, push, write, commit, record, git } = fixture(t, hooks);
    const output = push(false, "--dry-run", "topic");
    assert.ok(output.includes(`${base} ${tip}`));
    assert.ok(output.includes(guide));
    assert.match(push(false, "topic"), /Documentation review needed/u);
    write(guide, "Uncommitted edit");
    assert.match(record(false, tip, "updated", "Changed options", guide), /Commit the guide/u);
    record(true, tip, "unchanged", "Only the label changed, the options still match.", guide);
    push(true, "topic");
    assert.equal(git("rev-parse", "origin/topic"), tip);
    write(code, "export const label = 'Submit';");
    const next = commit();
    const blocked = push(false, "topic");
    assert.ok(blocked.includes(`${tip} ${next}`));
    assert.ok(blocked.includes(`Changed guides: ${guide}`));
  });
}

test("the tip must contain the reviewed guides and any claimed update", (t) => {
  const { write, commit, record, push } = fixture(t);
  write(guide, "New label");
  const head = commit();
  for (const path of ["docs/plans/old.md", "missing.md", code]) {
    assert.match(record(false, head, "updated", "Checked", path), /current guide/u);
  }
  assert.match(record(false, head, "unchanged", " ", guide), /specific explanation/u);
  assert.match(record(false, head, "updated", "Updated options"), /guide paths/u);
  record(true, head, "updated", "The example now shows the new label.", guide);
  push(true, "topic");
  write(guide, "Spelling correction");
  commit();
  push(true, "topic");
  push(true, ":topic");
});

test("a later ref still blocks a multi-ref push and tags need no review", (t) => {
  const { git, record, tip, write, commit, push } = fixture(t);
  git("tag", "v1");
  push(true, "refs/tags/v1");
  record(true, tip, "unchanged", "The published options still match.", guide);
  git("switch", "-qc", "other");
  write(code, "export const label = 'Other';");
  commit();
  assert.match(push(false, "topic", "other"), /review needed for refs\/heads\/other/u);
  assert.equal(git("ls-remote", "--heads", "origin", "topic", "other"), "");
});

test("a missing remote commit fails closed", (t) => {
  const { run, tip } = fixture(t);
  const line = `refs/heads/topic ${tip} refs/heads/topic ${"a".repeat(tip.length)}\n`;
  assert.match(
    run(process.execPath, [script, "pre-push", "origin"], false, line),
    /Fetch the destination/u,
  );
});
