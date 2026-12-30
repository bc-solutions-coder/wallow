using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using YamlDotNet.RepresentationModel;

Directory.SetCurrentDirectory(args.Single());
StringBuilder page = new();

page.AppendLine("## Toolchain");
page.AppendLine();
page.AppendLine("| Tool | Repository version |");
page.AppendLine("| --- | --- |");
page.AppendLine($"| .NET SDK | {ReadJson("api/global.json")["sdk"]!["version"]} |");
page.AppendLine($"| Node.js | {File.ReadAllText(".nvmrc").Trim()} |");
string[] manager = ReadJson("package.json")["packageManager"]!.ToString().Split('@');
page.AppendLine($"| {manager[0]} | {manager[1]} |");
foreach ((string name, JsonNode? spec) in ReadJson(".config/dotnet-tools.json")["tools"]!.AsObject().OrderBy(t => t.Key, StringComparer.Ordinal))
{
    page.AppendLine($"| [{name}](https://www.nuget.org/packages/{name}) | {spec!["version"]} |");
}

page.AppendLine();
page.AppendLine("## Local services");
page.AppendLine();
page.AppendLine("Images from `docker/docker-compose.yml`. Profiles such as `clamav` are optional. Aspire and deployment images can differ.");
page.AppendLine();
page.AppendLine("| Service | Image |");
page.AppendLine("| --- | --- |");
foreach ((YamlNode name, YamlNode service) in ReadYaml("docker/docker-compose.yml", "services"))
{
    // Publish only literal image references. Do not expand environment variables or read .env.
    if (((YamlMappingNode)service).Children.TryGetValue("image", out YamlNode? image) &&
        !image.ToString().Contains('$'))
    {
        page.AppendLine($"| {name} | `{image}` |");
    }
}

page.AppendLine();
page.AppendLine("## Web apps and shared packages");
page.AppendLine();
page.AppendLine("| Workspace | Purpose from package.json |");
page.AppendLine("| --- | --- |");
List<Dependency> npm = [];
foreach ((YamlNode path, YamlNode importer) in ReadYaml("pnpm-lock.yaml", "importers"))
{
    string directory = path.ToString();
    if (directory != ".")
    {
        JsonObject manifest = ReadJson(Path.Combine(directory, "package.json"));
        string description = manifest["description"]?.ToString() ?? manifest["name"]!.ToString();
        page.AppendLine($"| `{directory}` | {Cell(description)} |");
    }

    foreach (string group in new[] { "dependencies", "devDependencies", "optionalDependencies" })
    {
        if (!((YamlMappingNode)importer).Children.TryGetValue(group, out YamlNode? dependencies))
            continue;

        foreach ((YamlNode name, YamlNode spec) in (YamlMappingNode)dependencies)
        {
            // pnpm appends the peer resolution context in parentheses to the installed version.
            string version = spec["version"].ToString().Split('(', 2)[0];
            if (!version.StartsWith("link:", StringComparison.Ordinal))
                npm.Add(new(name.ToString(), version, directory == "." ? "root" : Path.GetFileName(directory)));
        }
    }
}

List<Dependency> nuget = [];
JsonObject report = ReadJson(".docfx/nuget.json");
foreach (JsonNode? project in report["projects"]!.AsArray())
{
    string path = Path.GetRelativePath("api", project!["path"]!.ToString()).Replace('\\', '/');
    string[] parts = path.Split('/');
    string owner = parts[0] == "tests" ? "Tests" : parts[1] == "Modules" ? parts[2] : parts[1].Replace("Wallow.", "");
    foreach (JsonNode? framework in project["frameworks"]!.AsArray())
    {
        foreach (JsonNode? package in framework!["topLevelPackages"]?.AsArray() ?? [])
        {
            nuget.Add(new(package!["id"]!.ToString(), package["resolvedVersion"]!.ToString(), owner));
        }
    }
}

Packages("NuGet packages", "Top-level packages resolved for `api/Wallow.slnx`, grouped by module, host or test suite. Shared build rules also add references.", nuget, "https://www.nuget.org/packages/");
Packages("npm packages", "Direct dependencies from the pnpm lockfile, including development tools. Workspace links appear in the workspace table above.", npm, "https://www.npmjs.com/package/");
File.WriteAllText(".docfx/technology-stack.md", page.ToString());

void Packages(string title, string note, List<Dependency> packages, string registry)
{
    if (packages.Count == 0)
        throw new InvalidDataException($"No {title} found. Check the restore and lockfile.");

    page.AppendLine();
    page.AppendLine($"## {title}");
    page.AppendLine();
    page.AppendLine(note);
    page.AppendLine();
    page.AppendLine("| Package | Version | Referenced by |");
    page.AppendLine("| --- | --- | --- |");
    foreach (IGrouping<(string Name, string Version), Dependency> group in packages
        .GroupBy(p => (p.Name, p.Version))
        .OrderBy(g => g.Key.Name, StringComparer.OrdinalIgnoreCase)
        .ThenBy(g => g.Key.Version, StringComparer.Ordinal))
    {
        (string name, string version) = group.Key;
        string owners = string.Join(", ", group.Select(p => p.Owner).Distinct().Order(StringComparer.OrdinalIgnoreCase));
        page.AppendLine($"| [{name}]({registry}{name}) | {Cell(version)} | {Cell(owners)} |");
    }
}

static string Cell(string value) => Regex.Replace(value, @"\s+", " ").Replace("|", "\\|").Replace("<", "&lt;");

static JsonObject ReadJson(string path) => JsonNode.Parse(File.ReadAllText(path))!.AsObject();

static YamlMappingNode ReadYaml(string path, string section)
{
    using StreamReader reader = File.OpenText(path);
    YamlStream yaml = new();
    yaml.Load(reader);
    return (YamlMappingNode)yaml.Documents.Single().RootNode[section];
}

record Dependency(string Name, string Version, string Owner);
