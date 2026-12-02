<!-- Appended to the release-please notes of every GitHub release by `scripts/release.sh github-release`. -->
<!-- Before each release, update "Known limitations" in a normal pull request and set reviewed-for to the version. -->
<!-- The script refuses to publish a version that does not match reviewed-for. See docs/developer/releasing.md. -->
<!-- Lines that hold only an HTML comment are dropped and {{tag}} and {{version}} are replaced. Do not wrap lines: -->
<!-- GitHub renders every line break in release notes. -->
<!-- reviewed-for: 2.0.0-alpha.2 -->

## Known limitations

- **No rewritten feature yet.** This milestone builds the walking skeleton: OIDC sign-in with demo personas through the YARP BFF, the v2 SPA shell with role-gated navigation, the design system and the typed API client. The screens behind the navigation are placeholders; every user-facing workflow still runs on the v0.6 services and SPA, with the defects listed in the [`v0.6-legacy` release](https://github.com/artemsemdev/CareBridge/releases/tag/v0.6-legacy). The first real contexts arrive in M3.
- **The legacy stack still uses a mock user.** The v2 SPA signs in through the BFF (Keycloak locally); the v0.6 gateway still injects a mock care coordinator until its services are replaced.
- **Not deployed, by design.** The Azure templates (Aspire-generated Bicep), the CD workflow and the scripts are a reference that anyone can apply; this project never deploys them. They are verified locally and in CI (drift, Bicep build and lint, a Trivy scan, fake Azure CLI and fake Microsoft Graph tests, migrator container runs), not against a real subscription or Entra External ID tenant. See [Azure](https://github.com/artemsemdev/CareBridge/blob/{{tag}}/docs/deployment/azure.md).
- **Two container images.** Only the BFF and its migrator are published to GHCR, with provenance and SBOM attestations; the context images arrive with the contexts.
- **Developer environment verified on macOS (Apple Silicon) and Linux** (the dev container and CI). Windows is untested.
- **Synthetic data only.** CareBridge is a portfolio reference implementation, not a medical device, an EHR or a production-certified clinical system.

## More

- Full changelog: [CHANGELOG.md at {{tag}}](https://github.com/artemsemdev/CareBridge/blob/{{tag}}/CHANGELOG.md)
- Plan and progress: [ROADMAP.md](https://github.com/artemsemdev/CareBridge/blob/master/ROADMAP.md) and the [v2 Rewrite Program](https://github.com/artemsemdev/CareBridge/issues/10)
