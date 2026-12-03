<!-- Appended to the release-please notes of every GitHub release by `scripts/release.sh github-release`. -->
<!-- Before each release, update "Known limitations" in a normal pull request and set reviewed-for to the version. -->
<!-- The script refuses to publish a version that does not match reviewed-for. See docs/developer/releasing.md. -->
<!-- Lines that hold only an HTML comment are dropped and {{tag}} and {{version}} are replaced. Do not wrap lines: -->
<!-- GitHub renders every line break in release notes. -->
<!-- reviewed-for: 2.0.0-alpha.3 -->

## Known limitations

- **One context rewritten so far.** Cases and care plans run on the v2 care-management context and the v2 SPA (case list, intake, case detail with the care plan and its milestones); the legacy Case and Care Plan services and the legacy case pages are deleted ([#68](https://github.com/artemsemdev/CareBridge/issues/68)). Monitoring, coordination, notifications, audit and insights still run on the v0.6 services and the legacy SPA under `/legacy/`, with the defects listed in the [`v0.6-legacy` release](https://github.com/artemsemdev/CareBridge/releases/tag/v0.6-legacy), until their own cutovers (M4 to M6).
- **The remaining legacy services no longer see cases or care plans.** v2 care-management publishes its events to the v2 broker, and no bridge feeds the legacy RabbitMQ: the legacy audit log records no case or care plan activity, the legacy dashboard no longer counts or lists cases and case timelines get no case, care plan or milestone entries, no notification is sent for a completed milestone, the care-gap engine raises no missed-milestone alerts (so no task is opened for one), and completing a legacy task or appointment no longer completes a milestone. Legacy alerts, tasks and audit records link to the v2 case page, where cases created before the cutover do not exist. The legacy UI has no screen left for a case's observations, appointments or timeline; those APIs stay reachable through the BFF.
- **The legacy stack has no per-user authorization.** The BFF lets only signed-in users reach the legacy routes, but it forwards no token or user identity, so the v0.6 gateway and services check no roles until their cutovers. Their mock user is switched off. The v2 care-management API checks every request against the authorization matrix.
- **Not deployed, by design.** The Azure templates (Aspire-generated Bicep), the CD workflow and the scripts are a reference that anyone can apply; this project never deploys them. They are verified locally and in CI (drift, Bicep build and lint, a Trivy scan, fake Azure CLI and fake Microsoft Graph tests, migrator container runs), not against a real subscription or Entra External ID tenant. See [Azure](https://github.com/artemsemdev/CareBridge/blob/{{tag}}/docs/deployment/azure.md).
- **Four container images.** The BFF, the care-management context and their two migrators are published to GHCR with provenance and SBOM attestations. The other context images arrive with their contexts.
- **Developer environment verified on macOS (Apple Silicon) and Linux** (the dev container and CI). Windows is untested.
- **Synthetic data only.** CareBridge is a portfolio reference implementation, not a medical device, an EHR or a production-certified clinical system.

## More

- Full changelog: [CHANGELOG.md at {{tag}}](https://github.com/artemsemdev/CareBridge/blob/{{tag}}/CHANGELOG.md)
- Plan and progress: [ROADMAP.md](https://github.com/artemsemdev/CareBridge/blob/master/ROADMAP.md) and the [v2 Rewrite Program](https://github.com/artemsemdev/CareBridge/issues/10)
