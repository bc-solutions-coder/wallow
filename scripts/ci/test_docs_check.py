import json
from pathlib import Path
import subprocess
import tempfile
import unittest

import docs_check as checks


class GuideChecks(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.write("docfx.json", json.dumps({"build": {
            "dest": "site",
            "content": [{"src": "docs", "files": ["**/*.md", "toc.yml"],
                         "exclude": ["plans/**", "AGENTS.md", "**/AGENTS.md"]}]
        }}))
        self.write("docs/index.md", "# Home")
        self.write("docs/area/guide.md", "# Guide")
        self.write("docs/plans/2026/completed.md", "Archived")
        self.write("docs/area/AGENTS.md", "Internal")

    def write(self, path, text):
        dest = self.root / path
        dest.parent.mkdir(parents=True, exist_ok=True)
        dest.write_text(text)

    def test_navigation_distinguishes_current_guides_from_generated_and_excluded_pages(self):
        self.write("docs/toc.yml", """- href: index.md
- name: Area
  items:
    - href: old.md
    - href: ../.docfx/api/toc.yml
""")
        self.assertCountEqual(list(checks.check_navigation(self.root)), [
            "docs/toc.yml: missing page area/guide.md",
            "docs/toc.yml: page outside the DocFX content set: old.md"
        ])

    def test_rendered_links_resolve_relative_paths_anchors_and_external_references(self):
        self.write("site/index.html", '<a href="area/guide.html#start%20here">go</a>')
        self.write("site/area/guide.html", """
<h1 id="start here">Guide</h1>
<a href="../index.html">home</a><a href="https://example.org/missing">external</a>
<a href="gone.html">gone</a><a href="#renamed">bad anchor</a>""")
        self.assertCountEqual(list(checks.check_site(self.root)), [
            "area/guide.html: missing rendered target gone.html",
            "area/guide.html: missing fragment #renamed",
        ])

    def test_workspace_examples_are_checked_against_supplied_manifests(self):
        def errors(line):
            return list(checks.guide_errors(line, "11", {"ci.yml"}, {
                "": {"build": "cmd"}, "@bc-solutions-coder/sdk": {"test": "cmd"}
            }))
        self.assertFalse(errors(".NET 11 `ci.yml` pnpm --filter @bc-solutions-coder/sdk test"))
        for sample in (".NET 8", "net9.0", "dotnet/sdk:8", "gh workflow run gone.yml",
                       "`old.yml`", "@bc-solutions-coder/missing", "pnpm run obsolete",
                       "pnpm --filter @bc-solutions-coder/sdk obsolete"):
            with self.subTest(sample=sample):
                self.assertTrue(errors(sample))

    def test_bare_yaml_names_do_not_make_compose_files_workflows(self):
        def errors(line):
            return list(checks.guide_errors(line, "11", {"ci.yml"}, {}, {"compose.operator.yml"}))

        self.assertFalse(errors("`compose.operator.yml` and `ci.yml`"))
        self.assertEqual(errors("`gone.yaml`"), ["unknown YAML file gone.yaml"])
        self.assertEqual(errors("gh workflow run compose.operator.yml"),
                         ["unknown workflow compose.operator.yml"])

    def test_source_links_follow_current_checkout_including_untracked_skills(self):
        subprocess.run(["git", "init", "-q"], cwd=self.root, check=True)
        self.write("api/Directory.Build.props", "<Project><TargetFramework>net11.0</TargetFramework></Project>")
        self.write("api/global.json", '{"sdk": {"version": "11.0.100"}}')
        self.write("package.json", '{"scripts": {}}')
        self.write(".github/workflows/ci.yml", "")
        self.write("docker/compose.operator.yml", "")
        self.write("docs/guide one.md", "# Intro")
        self.write("docs/area/guide.md", """[!INCLUDE [Stack](../../.docfx/technology-stack.md)]
[Stack](../../.docfx/technology-stack.md)
[!INCLUDE [Missing](../../.docfx/missing.md)]""")
        repo = "https://github.com/bc-solutions-coder/wallow"
        missing = f"{repo}/blob/main/docs/gone.md"
        self.write("README.md", f"""Use `compose.operator.yml`.
[File]({repo}/blob/main/docs/guide%20one.md#intro) [Folder]({repo}/tree/main/docs/area)
[Pinned]({repo}/blob/{'a' * 40}/.github/workflows/archived.yml)
[Other project](https://github.com/other/wallow/blob/main/.github/workflows/other.yml)
[Missing]({missing})""")
        self.write(".agents/skills/example/SKILL.md", """```md
[Placeholder](link)
```
[Obsolete](../removed/SKILL.md)""")
        self.assertCountEqual(list(checks.check_guides(self.root)), [
            f"README.md:5: missing repository target {missing}",
            "docs/area/guide.md:2: missing repository target ../../.docfx/technology-stack.md",
            "docs/area/guide.md:3: missing repository target ../../.docfx/missing.md",
            ".agents/skills/example/SKILL.md:4: missing repository target ../removed/SKILL.md",
        ])

    def test_both_issue_forms_follow_registered_modules(self):
        self.write("api/src/Wallow.Modules.Registry/WallowModuleRegistry.cs",
                   "    new ExampleModule(),\n    new OtherModule(),\n")
        for form, option in [("feature_request", "Other"), ("bug_report", "Retired")]:
            self.write(f".github/ISSUE_TEMPLATE/{form}.yml",
                       f"body:\n  - id: module\n    attributes:\n      options: [Example, {option}, Other / Unknown]")
        errors = list(checks.check_modules(self.root))
        self.assertEqual(len(errors), 1)
        self.assertIn("bug_report.yml", errors[0])
        self.assertIn("Other", errors[0])
        self.assertIn("Retired", errors[0])
