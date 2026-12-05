<!-- Title: Conventional Commit, e.g. `feat(care-management): add discharge milestone`. It becomes the squash commit on master. See CONTRIBUTING.md. -->

## Summary

<!-- What changed, in a few bullets. Call out breaking, schema or infrastructure changes. -->
<!-- A material change (cross-context topology, messaging or state machine, schema, API or event contract) can get an archify-pr walkthrough as a PR comment, never in this description: see CONTRIBUTING.md, "Diagrams and PR walkthrough diagrams". -->

## Why

<!-- The problem this solves and any decisions made along the way. -->

Closes #

## Testing

<!-- Tick the test types you added or ran, per the test-type matrix in docs/testing/test-strategy.md (§3). Say why for any type the issue requires that you skipped. -->

- [ ] Unit / property-based
- [ ] Component / API
- [ ] Contract (OpenAPI / event schema snapshots)
- [ ] Integration (messaging, migrations)
- [ ] End-to-end (Playwright)
- [ ] Accessibility (axe, keyboard)
- [ ] Performance (k6)
- [ ] Manual verification (steps below)

<!-- Commands run and manual steps: -->

## Screenshots

<!-- UI changes only: before and after, light and dark theme. Synthetic data only. Delete this section otherwise. -->

## Checklist

- [ ] Tests added or updated, and the [Definition of Done test checklist](https://github.com/artemsemdev/CareBridge/blob/master/docs/testing/test-strategy.md#10-definition-of-done-test-checklist) is met
- [ ] Docs and ADRs updated where behavior, contracts or architecture changed
- [ ] Diagrams in `docs/diagrams` re-rendered and re-exported if their sources changed (`scripts/ci/verify-diagrams.sh`)
- [ ] CI is green with zero warnings
- [ ] No secrets, credentials or tokens in code, config, logs or screenshots
- [ ] No real PHI: synthetic data only
- [ ] The title is a Conventional Commit and the body has `Closes #<issue>`
