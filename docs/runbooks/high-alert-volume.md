# High alert volume

**Document type:** Operational runbook
**Last updated:** 2026-12-05
**Replaces:** the v0.6 high alert volume runbook (Care-Gap Engine, Grafana), retired with #98

---

## When to use it

The monitoring context ([README](../../src/Contexts/Monitoring/README.md)) raises a clinical alert when a rule grades a
reading or a trend as abnormal, or when care-management reports a missed milestone. Every raised alert fans out:
coordination creates a follow-up task, notifications sends an in-app notification and an e-mail, the BFF pushes it to
the SPA, audit and insights record it. A flood of alerts therefore floods the work queue and the inboxes too.

Use this runbook when:

- `carebridge.alerts.raised` (meter `CareBridge.Monitoring`) runs at many times its usual rate. *Local:* dashboard,
  **Metrics**, resource `monitoring`. *Azure:* the workbook's *Alerts raised by severity* panel. There is **no alert
  rule** for it in Azure; a flood shows as stress elsewhere first (below).
- Coordinators report an alert queue they cannot work through, or the open count in the SPA jumps.
- Indirectly: `carebridge.tasks.created` and `carebridge.notifications.created` jump together; Mailpit (locally) fills
  with alert e-mails; a `latency-*-burn` alert fires while monitoring, coordination and notifications are busy.

The opposite, **no alerts at all** while readings arrive, is a monitoring failure: [service degradation](service-degradation.md),
then the `rule-evaluation` checks below.

## What it can be

| Cause | Indicators |
|---|---|
| **A real clinical pattern** (many discharges, a cohort deteriorating) | Many cases, each with a few alerts; the alert count follows the case count. Not an incident: tell the coordinators |
| **A feed flood** | `carebridge.observations.recorded` by `carebridge.observation.source` jumps first; one device client or the simulator sends far more than usual |
| **A rule change** | The spike starts with a deployment that added a rule file version (`Monitoring.Domain/Rules/Definitions/<id>.v<n>.json`); most new alerts name that rule id and version |
| **De-duplication bypassed** | `carebridge.rule_hits.recorded` grows and `carebridge.rule_hits.deduplicated` stays flat; one case has several current alerts of one rule |
| **Escalations** | Many Critical alerts unacknowledged for `Monitoring:Alerts:CriticalAcknowledgementSla` (15 minutes) become `alert-escalated`: more notifications, not more alerts |

## Triage

1. **Confirm the rate.** *Local:* **Metrics** > `monitoring` > `CareBridge.Monitoring` > `carebridge.alerts.raised`,
   split by `carebridge.alert.severity` and `carebridge.alert.type`. *Azure only:*

   ```kusto
   AppMetrics
   | where TimeGenerated > ago(6h) and Name in ("carebridge.alerts.raised", "carebridge.observations.recorded", "carebridge.rule_hits.recorded")
   | summarize Count = sum(Sum) by Name, bin(TimeGenerated, 5m)
   | render timechart
   ```

2. **Which rules, which cases?** From monitoring's database (no readings or patient data in the output):

   ```bash
   # q <database> "<sql>": psql in the PostgreSQL container (service-degradation.md, "A context's database is unavailable")
   q monitoring "select rule_id, rule_version, severity, count(*) as alerts, count(distinct case_id) as cases
     from alerts where raised_at > now() - interval '1 hour' group by 1, 2, 3 order by alerts desc limit 20"
   ```

   One rule across many cases points at the rule; many rules on few cases at the feed or de-duplication; many cases
   and many rules at a real pattern. Through the API: `GET /api/monitoring/v1/alerts:summarize` (the queue's counters)
   and `GET /api/monitoring/v1/alerts?status=open` as Cora.
   *Azure only:* the same query over the server's `monitoring` database, signed in as a member of the PostgreSQL
   administrators group with an Entra token ([Azure security notes](../deployment/azure.md#security-notes)).
3. **Was a rule changed?** `git log --oneline -- src/Contexts/Monitoring/Monitoring.Domain/Rules/Definitions` and the
   deployments at the spike's start.
4. **Is the feed flooding?** `carebridge.observations.recorded` by source; locally `aspire logs device-simulator --tail 20`.
5. **Is de-duplication working?** Compare `carebridge.rule_hits.recorded` with `carebridge.rule_hits.deduplicated`,
   the hits that raised no alert (outcome a repeat or a duplicate): with a steady abnormal feed most hits should be
   repeats. Then look for cases with two current alerts of one rule:

   ```bash
   q monitoring "select case_id, rule_id, count(*) from alerts
     where status <> 'Resolved' and rule_id is not null group by 1, 2 having count(*) > 1 limit 20"
   ```

   Several rows can be legitimate (a more severe hit, or one past `Monitoring:Alerts:DeduplicationWindow`, 24 hours):
   the demo's deteriorating patient alone has two current alerts each for `threshold.oxygen-saturation` and
   `trend.weight-gain`, one per severity. Many rows are not.

## Mitigate

### Stop the source

Ingestion and rule evaluation run in the same service, so evaluation cannot be stopped alone. Stop what floods it:

- *Local:* `aspire resource device-simulator stop` (or the dashboard's **Stop**).
- *Azure only:* the device clients are outside the stack. Stop the offending client at its source; as a last resort,
  remove the device client's `Observations.Ingest` role assignment in Entra so its new tokens are refused. Deactivating
  monitoring's revision (`az containerapp revision deactivate -n monitoring -g <rg> --revision <revision>`) stops
  ingestion and triage for everyone; avoid it.

Readings already stored stay in the durable `rule-evaluation` queue and are evaluated; nothing needs to be replayed.

### A rule change

1. Identify the rule id and version from triage step 2.
2. Add a corrected **next version** of the file with its tests (rules are versioned configuration: no admin API, no
   per-environment override, [rules as configuration](../../src/Contexts/Monitoring/README.md#rules-as-configuration)).
   Never edit or delete the faulty version: alerts already raised name it.
3. Deploy monitoring. If the deployment that introduced it must go now, [roll it back](deployment-rollback.md): the
   previous revision evaluates with the previous catalog.

### De-duplication bypassed

1. Check `Monitoring:Alerts:DeduplicationWindow` in the configuration (locally `appsettings*.json` of
   `Monitoring.Api` and the resource's environment variables in the dashboard; in Azure
   `az containerapp show -n monitoring -g <rg> --query "properties.template.containers[0].env"`) and
   that the partial unique index `ux_alerts_case_id_deduplication_key` exists (`\d alerts` in psql).
2. Fix forward with a test in `AlertDeduplicationTests`.

### The downstream flood

- Coordinators acknowledge a page at once in the SPA's alert queue (`POST /api/monitoring/v1/alerts:batchAcknowledge`,
  up to 100 per call) and resolve the noise with a note. Omar can read the queue but not triage.
- Tasks created from noise alerts are closed by the coordinators; there is no bulk delete, by design (audit).
- E-mails already sent cannot be recalled; locally Mailpit can be emptied.

## Verify

1. `carebridge.alerts.raised` back at its usual rate; the open count in the SPA falling.
2. The `rule-evaluation` queue drained:
   `q monitoring "select status, count(*) from wolverine.wolverine_incoming_envelopes group by status"` shows no
   growing `Incoming` (`Scheduled` rows are the pending escalations of Critical alerts).
3. Every alert reached its consumers: raised alerts equal created tasks (one per `alert-raised`) and insights' and
   audit's `alert-raised` records ([service degradation, verify](service-degradation.md#verify), step 5).
4. Dead letters 0 in monitoring, coordination and notifications ([dead-letter replay](dead-letter-replay.md)).

## Escalate

- A rule that raises false Critical alerts at scale is a clinical safety issue: the rule's owner (the clinician who
  signed the `basis`) and the maintainer, before the next demo.
- Alerts not raised at all for readings that should raise them: SEV1 ([incident response](incident-response.md#severity)).

## After the incident

- Record which rule or feed, the number of alerts, tasks and notifications created by the noise.
- If a rule caused it: the acceptance cases (`tests/AcceptanceCases`) get a case that would have caught it.
- There is no alert on the alert rate in Azure. If this happens twice, add one (a log alert on
  `carebridge.alerts.raised`, about $1.50 a month) with the action group `cb-<env>-ag-ops`.
