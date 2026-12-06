// The environment's operations workbook (#96): RED metrics per service, the SLOs, the availability test and the domain
// metrics the services emit, on the Log Analytics workspace behind Application Insights.
//
// A hand-written module that the AppHost adds with AddBicepTemplate("workbook", "azure/workbook.bicep") when it is
// published; aspire publish copies it into infra/azure/workbook/.
//
// Where the data comes from: ServiceDefaults exports every service's OpenTelemetry signals with the Azure Monitor exporter
// (#96). Server spans, and the consumer spans of the BFF's live relay (#301), become AppRequests rows (AppRoleName is
// the service: bff, care-management, monitoring, coordination, notifications, audit, insights), client spans
// AppDependencies rows, and every instrument of the CareBridge.* and Wolverine meters AppMetrics rows whose Name is the
// instrument name and whose Properties are its tags.
// The domain metric names below are the instruments the code defines (docs/architecture/observability.md lists them);
// tests/CareBridge.AppHost.Tests (AppHostAzureMonitorTests) fails when an instrument is added to the code without a
// panel here, or a panel queries a name the code does not define.

@description('Name prefix of the environment, cb-<env>.')
param namePrefix string

@description('Resource ID of the Log Analytics workspace behind Application Insights (logs module output).')
param workspaceId string

@description('Start of demo hours, hour of the day in UTC (inclusive).')
param demoHoursStartUtc string

@description('End of demo hours, hour of the day in UTC (exclusive).')
param demoHoursEndUtc string

@description('true: demo hours are on Monday to Friday only; false: every day.')
param demoWeekdaysOnly string

@description('Tags of every resource as a JSON object: app, env, owner, cost-center (the AppHost\'s AzureLandingZoneOptions.Tags).')
param tagsJson string

@description('The location for the resource(s) to be deployed.')
param location string = resourceGroup().location

var demoHoursFilter = 'hourofday(TimeGenerated) >= ${demoHoursStartUtc} and hourofday(TimeGenerated) < ${demoHoursEndUtc} and (${demoWeekdaysOnly} == false or dayofweek(TimeGenerated) between (1d .. 5d))'

var resourceType = 'microsoft.operationalinsights/workspaces'

// A markdown text item.
func text(name string, markdown string) object => {
  type: 1
  name: name
  content: {
    json: markdown
  }
}

// A query item over the workbook's time range.
func chart(name string, title string, query string, visualization string, width string) object => {
  type: 3
  name: name
  customWidth: width
  content: {
    version: 'KqlItem/1.0'
    title: title
    query: query
    size: 0
    timeContextFromParameter: 'TimeRange'
    queryType: 0
    resourceType: 'microsoft.operationalinsights/workspaces'
    visualization: visualization
  }
}

// A query item over a fixed time range (the SLO window), independent of the TimeRange parameter.
func fixedRangeChart(name string, title string, query string, visualization string, width string, durationMs int) object => {
  type: 3
  name: name
  customWidth: width
  content: {
    version: 'KqlItem/1.0'
    title: title
    query: query
    size: 4
    timeContext: {
      durationMs: durationMs
    }
    queryType: 0
    resourceType: 'microsoft.operationalinsights/workspaces'
    visualization: visualization
  }
}

// Sums counters (AppMetrics rows of one export interval each) per instrument over time.
func countersOverTime(names array) string => 'AppMetrics\n| where Name in (${join(map(names, name => '"${name}"'), ', ')})\n| summarize Count = sum(Sum) by Name, bin(TimeGenerated, {TimeRange:grain})\n| render timechart'

// Sums one counter per value of one of its tags over time.
func counterByTag(name string, tag string) string => 'AppMetrics\n| where Name == "${name}"\n| summarize Count = sum(Sum) by Value = tostring(Properties["${tag}"]), bin(TimeGenerated, {TimeRange:grain})\n| render timechart'

var serviceFilter = '| where AppRoleName in ({Service})'

var thirtyDaysMs = 2592000000

var content = {
  version: 'Notebook/1.0'
  items: [
    text('header', '# CareBridge operations (${namePrefix})\nRED metrics per service, the service level objectives (docs/architecture/05-quality-attributes.md), the availability test and the domain metrics. Data: the services\' OpenTelemetry signals in Application Insights. Contexts that are scaled to zero send nothing while they are at zero.')
    {
      type: 9
      name: 'parameters'
      content: {
        version: 'KqlParameterItem/1.0'
        parameters: [
          {
            id: '4f1c7a2e-96a0-4c4e-9d8e-0d7f2b6a9601'
            version: 'KqlParameterItem/1.0'
            name: 'TimeRange'
            label: 'Time range'
            type: 4
            isRequired: true
            value: {
              durationMs: 86400000
            }
            typeSettings: {
              selectableValues: [
                {
                  durationMs: 3600000
                }
                {
                  durationMs: 14400000
                }
                {
                  durationMs: 86400000
                }
                {
                  durationMs: 604800000
                }
                {
                  durationMs: thirtyDaysMs
                }
              ]
              allowCustom: true
            }
          }
          {
            id: '4f1c7a2e-96a0-4c4e-9d8e-0d7f2b6a9602'
            version: 'KqlParameterItem/1.0'
            name: 'Service'
            label: 'Service'
            type: 2
            multiSelect: true
            quote: '\''
            delimiter: ','
            query: 'AppRequests\n| summarize by AppRoleName\n| order by AppRoleName asc'
            queryType: 0
            resourceType: resourceType
            timeContextFromParameter: 'TimeRange'
            typeSettings: {
              additionalResourceOptions: [
                'value::all'
              ]
              showDefault: false
            }
            defaultValue: 'value::all'
            value: [
              'value::all'
            ]
          }
        ]
      }
    }

    text('red-header', '## RED: rate, errors, duration per service\nServer requests (AppRequests) of the BFF and every context API; for the BFF they include the messages of the live relay (consumer spans, result code 0). Errors are 5xx responses; health probes are not traced.')
    chart('red-summary', 'Requests, errors and duration per service', 'AppRequests\n${serviceFilter}\n| summarize Requests = sum(ItemCount), Errors = sumif(ItemCount, toint(ResultCode) >= 500), P50 = percentile(DurationMs, 50), P95 = percentile(DurationMs, 95), P99 = percentile(DurationMs, 99) by Service = AppRoleName\n| extend ErrorRate = round(100.0 * Errors / Requests, 2)\n| project Service, Requests, Errors, ErrorRate, P50, P95, P99\n| order by Service asc', 'table', '100')
    chart('red-rate', 'Request rate (requests per interval)', 'AppRequests\n${serviceFilter}\n| summarize Requests = sum(ItemCount) by AppRoleName, bin(TimeGenerated, {TimeRange:grain})\n| render timechart', 'timechart', '33')
    chart('red-errors', 'Error rate (% 5xx)', 'AppRequests\n${serviceFilter}\n| summarize ErrorRate = 100.0 * sumif(ItemCount, toint(ResultCode) >= 500) / sum(ItemCount) by AppRoleName, bin(TimeGenerated, {TimeRange:grain})\n| render timechart', 'timechart', '33')
    chart('red-duration', 'Duration p95 (ms)', 'AppRequests\n${serviceFilter}\n| summarize P95 = percentile(DurationMs, 95) by AppRoleName, bin(TimeGenerated, {TimeRange:grain})\n| render timechart', 'timechart', '33')
    chart('red-dependencies', 'Failed dependency calls (database, Service Bus, HTTP) per service', 'AppDependencies\n${serviceFilter}\n| summarize Calls = sum(ItemCount), Failed = sumif(ItemCount, Success == false), P95 = percentile(DurationMs, 95) by Service = AppRoleName, Type = DependencyType\n| order by Failed desc', 'table', '100')

    text('slo-header', '## Service level objectives (last 30 days, demo hours ${demoHoursStartUtc}:00-${demoHoursEndUtc}:00 UTC${demoWeekdaysOnly == 'true' ? ', Monday to Friday' : ''})\nAvailability: 99.5 % of the BFF\'s requests (5xx = bad) and availability-test results succeed. Latency: 95 % of the BFF\'s API requests (/api/...) take less than 500 ms. The burn-rate alerts are the scheduled query rules cb-<env>-slo-*-burn.')
    fixedRangeChart('slo-availability', 'Availability SLO', 'union\n  (AppRequests | where AppRoleName == "bff" and isnotempty(Url) | project TimeGenerated, Total = ItemCount, Bad = iff(toint(ResultCode) >= 500, ItemCount, 0)),\n  (AppAvailabilityResults | project TimeGenerated, Total = ItemCount, Bad = iff(Success == true, 0, ItemCount))\n| where ${demoHoursFilter}\n| summarize Total = sum(Total), Bad = sum(Bad)\n| extend Availability = round(100.0 * (Total - Bad) / Total, 3), Target = 99.5, BudgetRemaining = round(100.0 * (1.0 - todouble(Bad) / Total / 0.005), 1)\n| project Availability, Target, BudgetRemaining, Bad, Total', 'table', '50', thirtyDaysMs)
    fixedRangeChart('slo-latency', 'BFF latency SLO', 'AppRequests\n| where AppRoleName == "bff"\n| where tostring(parse_url(Url).Path) startswith "/api/"\n| where ${demoHoursFilter}\n| summarize Total = sum(ItemCount), Slow = sumif(ItemCount, DurationMs >= 500), P95 = percentile(DurationMs, 95)\n| extend FastShare = round(100.0 * (Total - Slow) / Total, 2), Target = 95.0, BudgetRemaining = round(100.0 * (1.0 - todouble(Slow) / Total / 0.05), 1)\n| project P95, FastShare, Target, BudgetRemaining, Slow, Total', 'table', '50', thirtyDaysMs)
    chart('slo-availability-test', 'Availability test: success per location', 'AppAvailabilityResults\n| summarize Availability = 100.0 * sumif(ItemCount, Success == true) / sum(ItemCount) by Location, bin(TimeGenerated, {TimeRange:grain})\n| render timechart', 'timechart', '50')
    chart('slo-bff-latency', 'BFF API latency p95 (ms) against the 500 ms objective', 'AppRequests\n| where AppRoleName == "bff"\n| where tostring(parse_url(Url).Path) startswith "/api/"\n| summarize P95 = percentile(DurationMs, 95), Objective = 500.0 by bin(TimeGenerated, {TimeRange:grain})\n| render timechart', 'timechart', '50')
    text('slo-alerts', 'Fired burn-rate alerts: Monitor > Alerts, filtered by the alert rules `${namePrefix}-slo-*-burn`. Each rule fires while its long and its short window both burn the error budget faster than its rate (fast 14.4x, medium 6x, slow 3x).')

    text('domain-header', '## Domain metrics\nThe CareBridge.* meters, one AppMetrics row per instrument and export interval (docs/architecture/observability.md, "Metric catalog").')
    chart('domain-monitoring', 'Monitoring: observations, rule hits, alerts', countersOverTime([
      'carebridge.observations.recorded'
      'carebridge.rule_hits.recorded'
      'carebridge.rule_hits.deduplicated'
      'carebridge.alerts.raised'
      'carebridge.alerts.transitioned'
    ]), 'timechart', '50')
    chart('domain-alerts-severity', 'Alerts raised by severity', counterByTag('carebridge.alerts.raised', 'carebridge.alert.severity'), 'timechart', '50')
    chart('domain-care-management', 'Care management: cases, milestones, care plans', countersOverTime([
      'carebridge.cases.opened'
      'carebridge.cases.transitioned'
      'carebridge.milestones.transitioned'
      'carebridge.care_plans.completed'
      'carebridge.milestone_completions.received'
    ]), 'timechart', '50')
    chart('domain-coordination', 'Coordination: tasks and appointments', countersOverTime([
      'carebridge.tasks.created'
      'carebridge.tasks.assigned'
      'carebridge.tasks.transitioned'
      'carebridge.appointments.created'
      'carebridge.appointments.transitioned'
      'carebridge.appointments.missed'
    ]), 'timechart', '50')
    chart('domain-notifications', 'Notifications: created, delivered, failed e-mail attempts', countersOverTime([
      'carebridge.notifications.created'
      'carebridge.notifications.delivered'
      'carebridge.delivery_attempts.failed'
    ]), 'timechart', '50')
    chart('domain-audit', 'Audit: records appended and chain verifications', countersOverTime([
      'carebridge.audit_records.appended'
      'carebridge.audit_chain.verifications'
    ]), 'timechart', '50')
    chart('domain-audit-chain', 'Audit chain verifications by outcome (broken = tampering)', counterByTag('carebridge.audit_chain.verifications', 'carebridge.audit_chain.outcome'), 'timechart', '50')
    chart('domain-insights', 'Insights: events projected and skipped (duplicates)', countersOverTime([
      'carebridge.events.projected'
      'carebridge.events.skipped'
    ]), 'timechart', '50')
    chart('domain-bff', 'BFF: live pushes and access audit events', countersOverTime([
      'carebridge.bff.live.pushes'
      'carebridge.bff.access_audit.events'
    ]), 'timechart', '50')
    chart('domain-access-audit', 'Access audit events by outcome (dropped or failed = gaps in the audit trail)', counterByTag('carebridge.bff.access_audit.events', 'carebridge.access_audit.outcome'), 'timechart', '50')
    chart('domain-totals', 'Domain counters in the time range', 'AppMetrics\n| where Name startswith "carebridge." and Name != "carebridge.messaging.dead_letters"\n| summarize Total = sum(Sum) by Name, Service = AppRoleName\n| order by Service asc, Name asc', 'table', '100')

    text('messaging-header', '## Messaging\nDead letters (the CareBridge.Messaging gauge, by store: the Wolverine table or a Service Bus dead-letter queue), and Wolverine\'s own meter: handled, failed and sent messages, handler time, and the durable inbox and outbox.')
    chart('messaging-dead-letters', 'Dead letters per service and store (latest value)', 'AppMetrics\n| where Name == "carebridge.messaging.dead_letters"\n| extend Store = tostring(Properties["carebridge.dead_letter.store"]), Subscription = tostring(Properties["messaging.destination.subscription.name"])\n| summarize arg_max(TimeGenerated, Sum) by AppRoleName, Store, Subscription\n| where Sum > 0\n| project Service = AppRoleName, Store, Subscription, DeadLetters = Sum, LastReported = TimeGenerated\n| order by DeadLetters desc', 'table', '50')
    chart('messaging-dead-letters-trend', 'Dead letters over time', 'AppMetrics\n| where Name == "carebridge.messaging.dead_letters"\n| summarize DeadLetters = max(Sum) by AppRoleName, Store = tostring(Properties["carebridge.dead_letter.store"]), bin(TimeGenerated, {TimeRange:grain})\n| summarize DeadLetters = sum(DeadLetters) by AppRoleName, TimeGenerated\n| render timechart', 'timechart', '50')
    chart('messaging-throughput', 'Wolverine: messages succeeded, failed, sent, dead-lettered', 'AppMetrics\n| where Name in ("wolverine-messages-succeeded", "wolverine-execution-failure", "wolverine-messages-sent", "wolverine-dead-letter-queue")\n${serviceFilter}\n| summarize Count = sum(Sum) by Name, bin(TimeGenerated, {TimeRange:grain})\n| render timechart', 'timechart', '50')
    chart('messaging-execution-time', 'Wolverine: average handler time per service (ms)', 'AppMetrics\n| where Name == "wolverine-execution-time"\n${serviceFilter}\n| summarize AverageMs = sum(Sum) / sum(ItemCount) by AppRoleName, bin(TimeGenerated, {TimeRange:grain})\n| render timechart', 'timechart', '50')
    chart('messaging-durability', 'Wolverine: durable inbox, outbox and scheduled envelopes (latest value)', 'AppMetrics\n| where Name in ("wolverine-inbox-count", "wolverine-outbox-count", "wolverine-scheduled-count")\n${serviceFilter}\n| summarize arg_max(TimeGenerated, Sum) by AppRoleName, Name\n| project Service = AppRoleName, Name, Envelopes = Sum, LastReported = TimeGenerated\n| order by Service asc, Name asc', 'table', '100')
  ]
  fallbackResourceIds: [
    workspaceId
  ]
  '$schema': 'https://github.com/Microsoft/Application-Insights-Workbooks/blob/master/schema/workbook.json'
}

resource workbook 'Microsoft.Insights/workbooks@2023-06-01' = {
  // Workbook names are GUIDs; this one is stable per resource group, so a redeployment updates it in place.
  name: guid(resourceGroup().id, 'carebridge-operations-workbook')
  location: location
  tags: json(tagsJson)
  kind: 'shared'
  properties: {
    displayName: 'CareBridge operations (${namePrefix})'
    category: 'workbook'
    sourceId: workspaceId
    version: 'Notebook/1.0'
    serializedData: string(content)
  }
}

@description('Resource ID of the workbook.')
output id string = workbook.id
