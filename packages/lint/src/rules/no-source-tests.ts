import { defineRule } from "@oxlint/plugins";

/** The specifiers that hand a spec a file's bytes. */
const BANNED: ReadonlySet<string> = new Set(["fs", "fs/promises", "node:fs", "node:fs/promises"]);

const MESSAGE: string =
  "Avoid filesystem imports in tests. Import the module and check its behavior. " +
  "Use the resolved Vite config for configuration checks and pnpm check:exports " +
  "for the packed package layout.";

/** A spec file, which is the only place this rule has anything to say. */
function isSpec(filename: string): boolean {
  return /\.test\.[cm]?[jt]sx?$/u.test(filename);
}

/**
 * Reject filesystem imports in files named .test.ts, .test.tsx, and related JS forms.
 * Matches fs and fs/promises with or without node: prefixes. Tests can import
 * modules and resolved configuration objects directly.
 */
export const noSourceTests = defineRule({
  meta: {
    type: "problem",
    docs: { description: "Ban filesystem reads in a spec — tests assert behaviour, not source." },
    schema: [],
  },

  createOnce(context) {
    return {
      ImportDeclaration(node) {
        if (!isSpec(context.filename) || !BANNED.has(String(node.source.value))) {
          return;
        }

        context.report({ node: node.source, message: MESSAGE });
      },

      ImportExpression(node) {
        const source = node.source;

        if (
          !isSpec(context.filename) ||
          source.type !== "Literal" ||
          !BANNED.has(String(source.value))
        ) {
          return;
        }

        context.report({ node: source, message: MESSAGE });
      },

      CallExpression(node) {
        const callee = node.callee;
        const argument = node.arguments[0];

        if (
          !isSpec(context.filename) ||
          callee.type !== "Identifier" ||
          callee.name !== "require" ||
          argument === undefined ||
          argument.type !== "Literal" ||
          !BANNED.has(String(argument.value))
        ) {
          return;
        }

        context.report({ node: argument, message: MESSAGE });
      },
    };
  },
});
