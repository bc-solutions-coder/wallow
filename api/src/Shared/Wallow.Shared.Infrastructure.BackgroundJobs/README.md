# Wallow.Shared.Infrastructure.BackgroundJobs

Hangfire integration for scheduled and recurring work.

- `HangfireJobScheduler` — scoped `IJobScheduler.Enqueue<T>()` for a registered `ITenantJob`
- `TenantJobRunner<T>` — fresh owner verification before resolving each attempt
- `BackgroundJobsExtensions` — DI registration

The API host registers the recurring jobs themselves and exposes the Hangfire dashboard. See
[`../../Wallow.Api/README.md`](../../Wallow.Api/README.md).
