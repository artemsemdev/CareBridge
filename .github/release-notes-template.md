<!-- Appended to the release-please notes of every GitHub release by `scripts/release.sh github-release`. -->
<!-- Before each release, update "Known limitations" in a normal pull request and set reviewed-for to the version. -->
<!-- The script refuses to publish a version that does not match reviewed-for. See docs/developer/releasing.md. -->
<!-- Lines that hold only an HTML comment are dropped and {{tag}} and {{version}} are replaced. Do not wrap lines: -->
<!-- GitHub renders every line break in release notes. -->
<!-- reviewed-for: unreleased -->

## Known limitations

- **No rewritten feature yet.** This milestone builds the v2 platform foundation: the .NET 11 toolchain, the Aspire AppHost, the data, messaging, API and test building blocks, CI and release automation. Every user-facing workflow still runs on the v0.6 services and SPA, with the defects listed in the [`v0.6-legacy` release](https://github.com/artemsemdev/CareBridge/releases/tag/v0.6-legacy).
- **No authentication.** The legacy gateway still injects a mock user, and the services accept anonymous calls. OIDC login and the BFF arrive in M2.
- **Local only.** The stack runs with `aspire run`; there is no deployed environment until M2.
- **Synthetic data only.** CareBridge is a portfolio reference implementation, not a medical device, an EHR or a production-certified clinical system.

## More

- Full changelog: [CHANGELOG.md at {{tag}}](https://github.com/artemsemdev/CareBridge/blob/{{tag}}/CHANGELOG.md)
- Plan and progress: [ROADMAP.md](https://github.com/artemsemdev/CareBridge/blob/master/ROADMAP.md) and the [v2 Rewrite Program](https://github.com/artemsemdev/CareBridge/issues/10)
