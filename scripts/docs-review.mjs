// Pre-push receives the actual ref updates from Git. Do not infer them from HEAD or the worktree.
import { execFileSync } from "node:child_process";
import { existsSync, mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { dirname } from "node:path";

// Leave room for Git path lists (32 MiB).
const maxBuffer = 33_554_432;

function git(...args) {
  return execFileSync("git", args, {
    encoding: "utf8",
    input: "",
    maxBuffer,
    stdio: ["pipe", "pipe", "pipe"],
  }).trimEnd();
}

function newBranchBase(remote, tip) {
  // The remote reports an all-zero old OID for new branches. Compare with its default
  // branch if available. A first push to an empty repository covers the complete tree.
  for (const name of ["HEAD", "main", "master"]) {
    const ref = `refs/remotes/${remote}/${name}`;
    const oid = git("for-each-ref", "--format=%(objectname)", "--count=1", "--", ref);
    if (oid) {
      try {
        return git("merge-base", oid, tip);
      } catch {
        // Unrelated history or a shallow clone. Review the entire tree.
        break;
      }
    }
  }
  return git("hash-object", "-t", "tree", "--stdin");
}

function isGuide(path) {
  return (
    /\.mdx?$/iu.test(path) &&
    !/(?:^|\/)(?:CHANGELOG\.md|plans\/|audits\/|beads-archive\/|api-comment-review-233\/)/iu.test(
      path,
    )
  );
}

function suggestedGuide(path) {
  const [area, project, group, module] = path.split("/");
  if (area === "apps" || area === "packages") {
    return [area, project, "README.md"].join("/");
  }
  if (area === "api") {
    if (project === "src" && group === "Modules" && module) {
      return `api/src/Modules/${module}/README.md`;
    }
    return "api/README.md";
  }
  if (area === "docker") {
    return "docs/operations/deployment.md";
  }
  if (area === ".github" || (area === "scripts" && project === "ci")) {
    return "docs/operations/ci-publication.md";
  }
  if (area === ".agents" || area === ".codex") {
    return "AGENTS.md";
  }
  return "CONTRIBUTING.md";
}

function range(base, tip) {
  if (![base, tip].every((id) => /^(?:[a-f0-9]{40}|[a-f0-9]{64})$/u.test(id))) {
    throw new Error("Use the full base and tip IDs printed by the pre-push hook.");
  }
  const paths = git("diff", "--name-only", "-z", "--no-renames", base, tip, "--")
    .split("\0")
    .filter(Boolean);
  const implementation = paths.filter(
    (p) => !/\.mdx?$/iu.test(p) || p.startsWith(".agents/skills/"),
  );
  // Read committed path names only. Do not crawl the filesystem or inspect untracked files.
  if (!implementation.some(Boolean)) {
    return null;
  }
  const guides = new Set(
    git("ls-tree", "-rz", "--name-only", tip)
      .split("\0")
      .filter((path) => isGuide(path)),
  );
  const suggestions = new Set(
    implementation.map((path) => suggestedGuide(path)).filter((p) => guides.has(p)),
  );
  const changed = paths.filter((p) => guides.has(p));
  const file = git("rev-parse", "--git-path", `docs-review/${base}-${tip}.json`);
  return { base, tip, guides, suggestions, changed, file };
}

function validate(review, { base, tip, decision, note, reviewed }) {
  if (base !== review.base || tip !== review.tip) {
    throw new Error("The documentation review is out of date.");
  }
  if (!["updated", "unchanged"].includes(decision) || !note?.trim() || !reviewed.some(Boolean)) {
    throw new Error(
      "Provide updated or unchanged, a specific explanation, and the guide paths you read.",
    );
  }
  for (const path of reviewed) {
    if (!review.guides.has(path)) {
      throw new Error(`Expected a current guide at the pushed revision: ${path}`);
    }
  }
  if (decision === "updated" && !reviewed.some((path) => review.changed.includes(path))) {
    throw new Error("Commit the guide update first. No reviewed guide changed in this range.");
  }
}

function record([base, tip, decision, note, ...reviewed]) {
  const review = range(base, tip);
  if (!review) {
    throw new Error("This range has no implementation changes to review.");
  }
  const result = { base, tip, decision, note, reviewed };
  validate(review, result);
  mkdirSync(dirname(review.file), { recursive: true });
  writeFileSync(review.file, `${JSON.stringify(result)}\n`, {
    mode: 0o600,
  });
  console.log(`Recorded documentation review for ${tip} in this checkout.`);
}

function checkRef(remote, line) {
  const [, tip, ref, old] = line.split(" ");
  if (!ref.startsWith("refs/heads/") || /^0+$/u.test(tip)) {
    return;
  }
  const base = /^0+$/u.test(old) ? newBranchBase(remote, tip) : old;
  const review = range(base, tip);
  if (!review) {
    return;
  }
  if (existsSync(review.file)) {
    try {
      validate(review, JSON.parse(readFileSync(review.file, "utf8")));
      return;
    } catch {
      console.error("Invalid local review. Record it again.");
    }
  }

  console.error(
    `Documentation review needed for ${ref}. Check the outgoing changes against current guides.`,
  );
  console.error(`  git diff --stat ${base} ${tip}`);
  console.error("Suggested starting points:", [...review.suggestions].join(", ") || "README.md");
  console.error("Changed guides:", review.changed.join(", ") || "none");
  console.error("Commit any corrections and rerun git push --dry-run for the new range.");
  console.error(
    "Record updated or unchanged, a reason and the guide paths you checked. See CONTRIBUTING.md.",
  );
  console.error(
    `  node scripts/docs-review.mjs record ${base} ${tip} <updated|unchanged> "<explanation>" <guide.md> [more guides...]`,
  );
  process.exitCode = 1;
}

try {
  const firstArgument = 2;
  const [action, ...args] = process.argv.slice(firstArgument);
  if (action === "pre-push") {
    const [remote] = args;
    for (const line of readFileSync(process.stdin.fd, "utf8").split("\n").filter(Boolean)) {
      checkRef(remote, line);
    }
  } else if (action === "record") {
    record(args);
  } else {
    throw new Error(
      "Run git push --dry-run to see the outgoing range and documentation review instructions.",
    );
  }
} catch (error) {
  console.error("Documentation review failed.", error.message);
  if (error.stderr) {
    console.error("Fetch the destination branch and retry if its old commit is unavailable.");
  }
  process.exitCode = 1;
}
