/**
 * Lint-staged configuration with protection for generated/drift-checked files
 * and beads integration bridge
 */

// Protected paths that should never be reformatted
const PROTECTED_PATTERNS = [
  "**/api/vendor/finbuckle/src/**",
  "**/packages/sdk/openapi/**",
  "**/generated/**",
  "**/packages/sdk/src/generated/**",
  "**/dist/**",
  // oxfmt has no formatter for pnpm's lockfile and errors with "Expected at
  // least one target file" when asked to format it - never pass it through.
  // lint-staged invokes filterProtected with absolute paths, so anchor with
  // a leading wildcard like the other patterns above.
  "**/pnpm-lock.yaml",
  // Generated TanStack route trees are in oxfmt's ignorePatterns; passing
  // them alone makes oxfmt fail the same way as the lockfile above.
  "**/routeTree.gen.ts",
  // Custom-lint-rule fixtures hold DELIBERATE violations on annotated lines.
  // They are in both oxfmt's and oxlint's ignorePatterns, so oxfmt fails here
  // the same way as the two entries above - and `oxlint --fix` would rewrite
  // the very violations the fixtures exist to state.
  "**/packages/lint/fixtures/**",
];

/**
 * Filter out protected paths from a file list
 */
function filterProtected(files) {
  const protectedRegexes = PROTECTED_PATTERNS.map((pattern) => {
    const escaped = pattern
      .replaceAll(".", String.raw`\.`)
      .replaceAll("*", ".*")
      .replaceAll("?", ".");
    return new RegExp(`^${escaped}$`);
  });

  return files.filter((file) => !protectedRegexes.some((re) => re.test(file)));
}

export default {
  // C# files: format with dotnet
  "*.cs": (files) => {
    const filtered = filterProtected(files);
    if (filtered.length === 0) {
      return [];
    }
    return [`dotnet format api/Wallow.slnx --include ${filtered.join(" ")} --no-restore`];
  },

  // TypeScript/JavaScript: format with oxfmt, lint with oxlint
  "*.{ts,tsx,js,jsx,mjs,cjs}": (files) => {
    const filtered = filterProtected(files);
    if (filtered.length === 0) {
      return [];
    }
    return [`oxfmt --write ${filtered.join(" ")}`, `oxlint --fix ${filtered.join(" ")}`];
  },

  // JSON/YAML: format with oxfmt only
  "*.{json,jsonc,yml,yaml}": (files) => {
    const filtered = filterProtected(files);
    if (filtered.length === 0) {
      return [];
    }
    return [`oxfmt --write ${filtered.join(" ")}`];
  },

  // TypeScript typecheck: run once per commit (no file args)
  // This guard ensures it only runs if any TS/TSX files are staged
  "*.{ts,tsx}": () => ["pnpm typecheck"],
};
