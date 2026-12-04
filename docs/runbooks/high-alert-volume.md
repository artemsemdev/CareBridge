# High Alert Volume

**Document type:** Operational runbook
**Last updated:** 2026-03-27

---

## Overview

The monitoring context ([src/Contexts/Monitoring](../../src/Contexts/Monitoring/README.md)) raises alerts when its rules
detect abnormal readings or a trend, and when a milestone is missed. Under normal conditions, alert volume correlates
with case count and observation rate. A sudden spike in alert volume indicates either a legitimate clinical pattern
(bulk discharge), a configuration error, or a system bug.

> **Monitoring cutover (#76):** the v0.6 Care-Gap Engine, which this runbook described, was deleted. The monitoring
> context evaluates the rules after each recorded batch on its durable local queue `rule-evaluation` and collapses
> repeated hits of one rule for one case into one alert (de-duplication). It publishes its alert events to the v2
> broker. Since the coordination cutover (#83) the coordination context creates one follow-up task per raised alert and
> the notifications context sends an in-app notification and an e-mail for each raised or escalated alert, by its
> rules; the legacy Task and Notification services were deleted. An alert spike therefore fills the work queue and the
> inboxes: check `carebridge.tasks.created` and `carebridge.notifications.delivered` next to `carebridge.alerts.raised`.

---

## Possible Causes

| Cause | Indicators |
|---|---|
| **Bulk discharge import** | High case creation rate precedes alert spike. Expected behavior. |
| **Threshold misconfiguration** | Alert spike follows a new rule version (`Monitoring.Domain/Rules/Definitions`). Many alerts of the same rule ID and version. |
| **Rule evaluation bug** | Single rule producing alerts for all cases, or several current alerts of one rule for one case. |
| **Observation data quality issue** | Many observations refused at ingestion but a subset triggering rules with extreme values. |
| **De-duplication bypassed** | `carebridge.rule_hits.recorded` grows but `carebridge.rule_hits.deduplicated` stays flat: repeats raise new alerts instead of joining the current one. Check `Monitoring:Alerts:DeduplicationWindow`. |

---

## Impact

When alert volume spikes:
1. **Coordinator alert queue flooded** — the open alert count in the v2 SPA becomes unmanageable, and Critical alerts
   escalate when nobody acknowledges them in time.
2. **Service Bus topic grows** — `alert-raised` and `alert-escalated` subscribers can't keep pace.
3. Since M5 (coordination and notifications): tasks and notifications created from the alert events multiply too.

---

## Investigation Steps

1. **Check alert creation rate** (`carebridge.alerts.raised` on the `CareBridge.Monitoring` meter). Is it 10x+ normal?
2. **Check which rule(s) are firing:** `carebridge.rule_hits.recorded` by `carebridge.rule.kind` and severity, and the
   alert queue's counters (`GET /api/monitoring/v1/alerts:summarize`). Each alert names its rule id and version.
3. **Check for recent rule changes.** Was a new version of a rule file added, with lower limits?
4. **Check observation ingestion rate** (`carebridge.observations.recorded` by source). Did a device feed or the
   device simulator flood the pipeline?
5. **Check de-duplication.** Compare `carebridge.rule_hits.deduplicated` (by outcome) with the hits recorded: repeats
   should join the current alert of a rule, not raise new ones.

---

## Mitigation

### Immediate: Stop the source
Ingestion and rule evaluation run in the same monitoring service, so stopping evaluation alone is not possible. Stop
the feed that floods it instead (the device simulator, or the offending device client), or scale the monitoring
service to zero: recorded batches whose evaluation was staged stay in the durable `rule-evaluation` inbox and run when
it is back.

### If Threshold Misconfiguration
1. Identify the misconfigured rule id and version.
2. Add a corrected version of its file (rules are versioned configuration; there is no admin API and no
   per-environment override), with its tests.
3. Deploy the monitoring service.

### If De-duplication Fails
1. Check `Monitoring:Alerts:DeduplicationWindow` and the unique index `ux_alerts_case_id_deduplication_key`.
2. Fix the cause, with a test in `AlertDeduplicationTests`.
3. Deploy the fix.

### Manage Downstream Impact
- Coordinators can acknowledge a page of alerts at once (`POST /api/monitoring/v1/alerts:batchAcknowledge`, the alert
  queue's bulk acknowledge) and resolve the noise with a note.
- Since M5: if the coordination or notification context is flooding, address its backlog after alert volume
  stabilizes.

---

## Recovery

1. Restore the feed or the monitoring service.
2. Monitor alert generation rate — should return to normal levels.
3. Verify the `rule-evaluation` inbox drains and the Service Bus subscriptions return to near zero.
4. Check `wolverine_dead_letters` in `monitoring-db` for evaluations that failed during the spike.
5. Review the alert queue — bulk-acknowledge and resolve noise alerts if needed.

---

## Prevention

- **De-duplication:** one current alert per case and rule; repeats within the window join it instead of raising new
  alerts.
- **Alert on alert rate:** Grafana alert when `carebridge_alerts_raised_total` exceeds 5x the trailing 24h average.
- **Rule change review:** a rule change is a new versioned file in a pull request, validated at startup and by
  `RuleLoadValidationTests` and the threshold acceptance cases; every alert names the rule version that raised it.
- **Staged rule deployment:** New rules deployed to dev/staging first, monitored before production activation.
