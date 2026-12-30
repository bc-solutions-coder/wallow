# Compose changes

- Check the file for the intended environment. `docker-compose.yml` provides local
  services. The [E2E runner](../scripts/e2e.sh) owns the disposable test stack.
  See [deployment](../docs/operations/deployment.md) before changing production inputs.
- For production, distinguish a host-managed reverse proxy from the `direct` and
  `pangolin` profiles. Avoid running a second tunnel for the same deployment.
- Keep real secrets out of examples and version control. Check the pairings in
  [check-env.sh](../scripts/check-env.sh) and update the appropriate example for
  every new interpolation. For generated secrets also check `secret_for` in
  [prod-secrets.sh](../scripts/prod-secrets.sh).
- Run `pnpm lint:env` from the repository root. This checks documentation coverage.
  Validate required values and service behavior separately with disposable inputs.
  Do not print resolved credentials or use live volumes for validation.
