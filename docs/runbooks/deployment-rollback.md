# Deployment rollback

**Document type:** Operational runbook
**Last updated:** 2026-12-05
**Replaces:** the v0.6 deployment rollback runbook (Helm, `kubectl`, AKS), retired with #98

---

## When to use it

- The `Deploy` workflow ([`deploy.yml`](../../.github/workflows/deploy.yml)) failed after `aspire deploy`: it has
  already rolled back on its own ([CI/CD, rollback](../deployment/ci-cd.md#rollback)). Use this runbook to check that
  the rollback is complete and to deal with what it cannot undo.
- A deployment **passed** its probes and smoke tests, but afterwards: an SLO burn-rate alert
  (`cb-<env>-slo-availability-fast-burn`, `cb-<env>-slo-latency-fast-burn`) fires, errors start at the deployment's
  time, dead letters appear (`JsonException`, `UnknownMessageTypeNameException`: a contract change), or users report a
  broken feature.
- Locally: a change you pulled or switched to broke the stack.

**Do not roll back when** the trouble started before the deployment (compare the timeline with the run's time), when
an external dependency is the cause ([incident response](incident-response.md#the-first-ten-minutes)), or when the
deployment carried a migration that the previous revision cannot run on (see [migrations](#migrations-are-never-rolled-back)).

## How rollback works here

Every container app runs in **multiple-revision mode**. A deployment adds a new revision of every app and moves the
traffic to it; the previous revisions stay until the deployment is retired. So a rollback is a **traffic switch** back
to revisions that already ran, not a redeployment: it takes seconds and needs no image build. Before `aspire deploy`,
the workflow records which revisions served traffic (`revisions.sh capture`) in `previous-revisions.tsv`, uploaded with
the run as the artifact `deploy-<env>`.

| Situation | What exists | Rollback |
|---|---|---|
| The run failed after `aspire deploy` | The workflow already ran `revisions.sh rollback` | Check it ([verify](#verify)) |
| The run passed, the previous revisions were **retired** (deactivated) | The old revisions, inactive, and the capture file in the run's artifact (14 days) | [Roll back with the capture file](#roll-back-with-the-capture-file) |
| The capture file is gone | The old revisions, inactive | [Roll back by hand](#roll-back-by-hand) |
| A migration job failed | No app changed: nothing to roll back | Fix the migration, redeploy |

## Triage

1. **Confirm the deployment is the cause.** The run's time (GitHub Actions, *Deploy*, the run's summary: commit,
   environment, revisions) against the start of the errors (the workbook, *RED per service*; the alert's time).
2. **Which apps?** Every deployment changes every app. Narrow down which one fails (the RED query in the
   [toolbox](incident-response.md#azure-only)), but roll back **all** apps of the deployment together: the contexts
   talk through events, and mixing new producers with old consumers is what the contract policy
   ([ADR-016](../decisions/016-messaging-wolverine-outbox.md)) only partly protects against.
3. **Did it carry a migration?** The run's *migration jobs* section, or `git diff <previous>..<deployed> -- 'src/**/Migrations/*'`.
   Migrations are expand-only, so the previous revisions run on the new schema ([below](#migrations-are-never-rolled-back)).
4. **Did it change an event contract?** `git diff <previous>..<deployed> -- 'src/Contexts/*/*.Contracts'` and
   `tests/Contracts.Tests`. A new event version consumed by old revisions will dead-letter after the rollback.

## Roll back

### Roll back with the capture file

*Azure only.* From a machine with the repository, the Azure CLI (`containerapp` extension) and Contributor on the
resource group:

```bash
gh run download <run-id> -n deploy-<env> -D artifacts/deploy          # previous-revisions.tsv
scripts/azure/revisions.sh rollback cb-<env>-rg artifacts/deploy/previous-revisions.tsv --dry-run   # read the plan
scripts/azure/revisions.sh rollback cb-<env>-rg artifacts/deploy/previous-revisions.tsv
```

For every app in the file it reactivates the recorded revisions (`az containerapp revision activate`), gives them their
recorded traffic weights (`az containerapp ingress traffic set --revision-weight <revision>=<weight>`), and deactivates
the newer revision. Apps that did not exist before the deployment are left as they are, with a warning.

### Roll back by hand

*Azure only*, when there is no capture file. Per app (the BFF first, then the contexts):

```bash
rg=cb-<env>-rg
az containerapp revision list -n <app> -g "$rg" --all \
  --query "sort_by([], &properties.createdTime)[].{revision:name, active:properties.active, traffic:properties.trafficWeight, created:properties.createdTime}" -o table
az containerapp revision activate -n <app> -g "$rg" --revision <previous-revision>
az containerapp ingress traffic set -n <app> -g "$rg" --revision-weight <previous-revision>=100
az containerapp revision deactivate -n <app> -g "$rg" --revision <bad-revision>
```

`--all` lists inactive revisions too. The previous revision is the newest one created before the deployment's time.

### Locally

There are no revisions: go back to the last good commit and restart the AppHost.

```bash
aspire stop                                   # or Ctrl+C in the aspire run terminal
git switch --detach <last-good-commit>        # or revert the change on your branch
dotnet build CareBridge.slnx -c Release
aspire run                                    # data survives in the Docker volumes (AppHost:PersistData=true)
```

If the bad change applied a migration to the local databases and the old code cannot run on it, start with throwaway
containers instead (`aspire run -- --AppHost:PersistData=false`): local data is synthetic and reseeded.

## Migrations are never rolled back

Migrations are **expand-only**: a release adds tables, nullable columns or columns with defaults, and removes nothing
the previous release reads; the removal comes in a later release (contract). That is what lets the previous revisions
run on the migrated schema after a rollback ([deploy workflow](../deployment/ci-cd.md#deploy-workflow)).

- Never run `dotnet ef database update <earlier migration>` against a deployed database: a down migration drops data.
- If a migration broke compatibility anyway, roll **forward**: a new migration that restores what the old code needs,
  deployed like any change.

## Events after a rollback

While the new revisions ran, they may have published events in a new version, or consumed events and stored state the
old code does not know:

1. **Dead letters.** After the rollback, check every context ([dead-letter replay](dead-letter-replay.md)). Messages the
   old revision cannot read (`JsonException`, `UnknownMessageTypeNameException`) wait there; replay them after the fix
   is deployed, not before.
2. **Nothing is lost by the switch itself.** Messages in flight stay in the subscriptions and the outboxes; the old
   revisions take over the same subscriptions.

## Verify

1. **Traffic:** every app's traffic is on the intended revision and only it is active:
   `az containerapp revision list -n <app> -g <rg> --query "[?properties.active].{revision:name, traffic:properties.trafficWeight, health:properties.healthState}" -o table`.
2. **Health:** each revision `Healthy` and running; the BFF's probes answer:
   `curl -s https://bff.<environment domain>/health/ready` returns `Healthy`.
3. **Smoke:** the Playwright `@smoke` suite against the environment, as the workflow runs it:
   `scripts/azure/post-deploy-smoke.sh <rg> https://bff.<environment domain>`.
4. **Errors back to baseline** in the workbook; the burn-rate alert resolves.
5. **Dead letters 0**, or only the ones you are keeping for replay after the fix.

Locally: `aspire describe` shows everything `Running`/`Healthy`, and the [service degradation checks](service-degradation.md#verify)
pass.

## Escalate

- The rollback itself fails (a revision will not activate, traffic will not move): Azure support with the activity log
  (`az monitor activity-log list -g <rg> --offset 1h`); meanwhile, keep the BFF on any healthy revision.
- Data written by the bad release is wrong (not just unreadable): a SEV1 data incident
  ([incident response](incident-response.md#severity)).

## After the rollback

1. Post the update ([template](incident-response.md#communication)): what was rolled back, why, the state now.
2. Fix forward: the fix with a test that would have caught it, through a pull request; the merge deploys `dev` again.
3. Replay the dead letters that waited for the fix.
4. If the gate missed it, improve the gate (a smoke test, a contract test, a probe) in the same week.

## How this was checked

The rollback's `az` calls, their order and the capture file format are exercised against a fake Azure CLI on every pull
request (`scripts/azure/tests/cd-scripts.test.sh`, [testing the deployment scripts](../deployment/ci-cd.md#testing-the-deployment-scripts));
the suite passed locally on 2026-12-05. The manual `az` commands above are documented from the Azure CLI reference and
have not run against a real environment.
