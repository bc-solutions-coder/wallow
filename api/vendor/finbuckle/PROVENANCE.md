# Finbuckle.MultiTenant 11.0.3

Wallow builds the unmodified Abstractions, core, ASP.NET Core and EF Core
projects from [commit fd8536c9cb653b170ee6311b84b51bd92bfb7a77](https://github.com/Finbuckle/Finbuckle.MultiTenant/tree/fd8536c9cb653b170ee6311b84b51bd92bfb7a77).
The upstream [license](LICENSE) is Apache-2.0. Copyright Finbuckle LLC,
Andrew White, and Contributors. No separate NOTICE file accompanies this pin.
The official packages have separate terms. Do not pack or publish these projects
as NuGet packages. The upstream package metadata is preserved in the source.

## Verify or refresh the pin

From a clean directory, compare with the committed SHA256SUMS in this folder.
Use a trusted upstream revision and review the license and all dependency changes
before updating the manifest or the verifier. The four lock files are upstream inputs.

```sh
revision=fd8536c9cb653b170ee6311b84b51bd92bfb7a77
curl -fsSL "https://codeload.github.com/Finbuckle/Finbuckle.MultiTenant/tar.gz/$revision" -o source.tar.gz
echo "f14725fa92a2c9cf861755d718bc0490e17437e2255b84162088548f6ecedf60  source.tar.gz" | sha256sum -c -
tar xzf source.tar.gz --strip-components=1
sha256sum -c "$WALLOW/api/vendor/finbuckle/SHA256SUMS"
```

Set WALLOW to the absolute checkout root. Only LICENSE, src/Directory.Build.props
and the four source folders come from upstream. Wallow isolates its central package,
analyzer and formatting settings here to preserve those bytes.

From the repository root with the pinned SDK, run the following commands.

```sh
dotnet restore api/Wallow.slnx
python3 scripts/tenancy/verify-source.py
dotnet build api/Wallow.slnx --no-restore -c Release --graph
dotnet publish api/src/Wallow.Api -c Release --no-build -o /tmp/wallow-api
python3 scripts/tenancy/verify-source.py --publish /tmp/wallow-api
```

Wallow shared infrastructure maintainers own updates. Review advisories immediately
and check releases monthly and before each Wallow release. Fork owners take on the
same obligation. Rebuild all hosts together, preserve license and provenance in
each output and roll back to the matching verified image set if isolation fails.
