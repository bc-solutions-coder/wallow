// Only the stable OpenAPI generator needs the legacy TypeScript compiler API.
// Keep tsc and every workspace package on TypeScript 7.
export const hooks = {
  readPackage(pkg) {
    if (pkg.name === "@hey-api/openapi-ts" && pkg.version === "0.99.0") {
      delete pkg.peerDependencies.typescript;
      pkg.dependencies.typescript = "6.0.3";
    }
    return pkg;
  },
};
