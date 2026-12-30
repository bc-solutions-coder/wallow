**status: active**

# Main cache verification

[Issue #280](https://github.com/bc-solutions-coder/wallow/issues/280) tracks the remaining tailnet grant review and
server restart persistence check. The main pipeline and remote cache hit checks passed.
See the [original implementation log](https://github.com/bc-solutions-coder/wallow/blob/9d6e807f9f221606faf66ca434a0963cfafa5c36/docs/plans/2026-09-07/1600-shared-ci-validation.md)
for the earlier experiments and the [CI guide](../../operations/ci-publication.md)
for the current workflow.

## Verified main cache outcome

Main run `34172463275`, attempt 2, at `aa359e6249b8e5c87ca90c7d1c392b08a51e7832`, passed JS job `101897858735` with 34 remote hits, zero local hits and zero misses, without restored GitHub Turbo outputs. Main run `34174774273` at `bcf6a802173af1aef1d9b8f13d1c0ebf7df07052` passed the complete CI graph; its cache probe returned HTTP 200 and JS reported 34 local hits from the optional GitHub cache.
