<!-- Appended to the release-please notes of every GitHub release by `scripts/release.sh github-release`. -->
<!-- Before each release, update "Known limitations" in a normal pull request and set reviewed-for to the version. -->
<!-- The script refuses to publish a version that does not match reviewed-for. See docs/developer/releasing.md. -->
<!-- Lines that hold only an HTML comment are dropped and {{tag}} and {{version}} are replaced. Do not wrap lines: -->
<!-- GitHub renders every line break in release notes. -->
<!-- reviewed-for: 2.0.0-alpha.3 -->

## Known limitations

- **Two contexts rewritten so far.** Cases and care plans run on the v2 care-management context ([#68](https://github.com/artemsemdev/CareBridge/issues/68)), and observations, care-gap rules and alerts on the v2 monitoring context ([#76](https://github.com/artemsemdev/CareBridge/issues/76)). The v2 SPA covers both: the case list, intake, the case detail with the care plan, its milestones and an observations tab with vitals charts, and the alert queue. A device simulator records demo readings. The legacy Case, Care Plan and Observation services, the Care-Gap Engine, and the legacy case and alerts pages are deleted. Coordination, notifications, audit and insights still run on the v0.6 services and the legacy SPA under `/legacy/`, with the defects listed in the [`v0.6-legacy` release](https://github.com/artemsemdev/CareBridge/releases/tag/v0.6-legacy), until their own cutovers (M5 and M6).
- **The remaining legacy services no longer see cases, care plans, observations or alerts.** The v2 contexts publish their events to the v2 broker, and no bridge feeds the legacy RabbitMQ. The legacy audit log records no case, care plan, observation or alert activity. The legacy dashboard no longer counts or lists cases or alerts, and case timelines get no case, care plan, milestone, observation or alert entries. No notification is sent for a raised alert or a completed milestone. No legacy task is opened for an alert, whether for an abnormal reading or a missed milestone. Completing a legacy task or appointment no longer completes a milestone. Legacy tasks and audit records link to the v2 case page, where cases created before the cutovers do not exist. Observations and alerts recorded by the legacy services are not migrated (synthetic data, ADR-013). The legacy UI has no screen left for a case's appointments or timeline; those APIs stay reachable through the BFF.
- **The legacy stack has no per-user authorization.** The BFF lets only signed-in users reach the legacy routes, but it forwards no token or user identity, so the v0.6 gateway and services check no roles until their cutovers. Their mock user is switched off. The v2 care-management and monitoring APIs check every request against the authorization matrix.
- **Not deployed, by design.** The Azure templates (Aspire-generated Bicep), the CD workflow and the scripts are a reference that anyone can apply; this project never deploys them. They are verified locally and in CI (drift, Bicep build and lint, a Trivy scan, fake Azure CLI and fake Microsoft Graph tests, migrator container runs), not against a real subscription or Entra External ID tenant. See [Azure](https://github.com/artemsemdev/CareBridge/blob/{{tag}}/docs/deployment/azure.md).
- **Seven container images.** The BFF, the care-management and monitoring contexts, their three migrators and the device simulator are published to GHCR with provenance and SBOM attestations. The other context images arrive with their contexts.
- **Developer environment verified on macOS (Apple Silicon) and Linux** (the dev container and CI). Windows is untested.
- **Synthetic data only.** CareBridge is a portfolio reference implementation, not a medical device, an EHR or a production-certified clinical system.

## More

- Full changelog: [CHANGELOG.md at {{tag}}](https://github.com/artemsemdev/CareBridge/blob/{{tag}}/CHANGELOG.md)
- Plan and progress: [ROADMAP.md](https://github.com/artemsemdev/CareBridge/blob/master/ROADMAP.md) and the [v2 Rewrite Program](https://github.com/artemsemdev/CareBridge/issues/10)
