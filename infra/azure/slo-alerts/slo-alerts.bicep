// Service level objectives of the demo (#96, docs/architecture/05-quality-attributes.md "Service level objectives"):
//
//   availability   99.5 % of the BFF's requests (5xx = bad) and availability-test results succeed, in demo hours
//   latency        95 % of the BFF's API requests (/api/...) complete in less than 500 ms (p95 < 500 ms), in demo hours
//
// This module provisions the standard availability test on the BFF's public URL and, for each SLO, three multi-window,
// multi-burn-rate alerts (Google SRE workbook, "Alerting on SLOs"): an alert fires only while the error budget burns
// faster than the rule's rate over both its long and its short window, and stops when the short window recovers.
//
//   rule     long window   short window   burn rate   budget spent at that rate   severity   evaluated every
//   fast     1 hour        5 minutes      14.4        2 % in 1 hour               1          5 minutes
//   medium   6 hours       30 minutes     6           5 % in 6 hours              2          15 minutes
//   slow     1 day         2 hours        3           10 % in 1 day               3          1 hour
//
// Every rule is a scheduled query rule on the Log Analytics workspace that holds Application Insights' tables (AppRequests,
// AppAvailabilityResults), where the services' OpenTelemetry spans land through the Azure Monitor exporter (ServiceDefaults).
// Only events inside demo hours count, so the night, when the demo is not meant to be up (#97 can stop PostgreSQL then),
// never burns the budget. A long window needs a minimum number of events, so one failed request on an idle demo does not
// page anyone. The rules notify the action group of alert-routing.bicep.
//
// Next to them, two dead-letter alerts (#278), severity 3, on the same action group, with the runbook
// docs/runbooks/dead-letter-replay.md; between them they cover both places a dead letter can be (docs/developer/messaging.md
// section 8):
//
//   servicebus-dead-letters  metric alert on the Service Bus namespace's DeadletteredMessages, the maximum over 15 minutes
//                            split by EntityName (one time series per topic): a message in a subscription's native
//                            dead-letter sub-queue. A running context drains its sub-queues into wolverine_dead_letters
//                            (#92), so this catches above all a context that is down or scaled to zero.
//   wolverine-dead-letters   log alert on the workspace: the latest carebridge.messaging.dead_letters gauge of each
//                            context for the store "wolverine" (the rows of its wolverine_dead_letters table, where handler
//                            failures land) is above 0. It sees a context only while it runs and exports the gauge.
//
// Both fire at any hour, not only in demo hours, and resolve by themselves when their condition clears.
//
// A hand-written module that the AppHost adds with AddBicepTemplate("slo-alerts", "azure/slo-alerts.bicep") when it is
// published; aspire publish copies it into infra/azure/slo-alerts/.

@description('Name prefix of the environment, cb-<env>.')
param namePrefix string

@description('Resource ID of the workspace-based Application Insights component (appinsights module output id).')
param appInsightsId string

@description('Resource ID of the Log Analytics workspace behind Application Insights (logs module output).')
param workspaceId string

@description('Resource ID of the action group the alerts notify (alert-routing module output id).')
param actionGroupId string

@description('Default domain of the Container Apps environment; the BFF\'s public FQDN is bff.<domain>.')
param containerAppsDefaultDomain string

@description('Resource ID of the Service Bus namespace (messaging module output id), whose dead letters alert.')
param serviceBusNamespaceId string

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

@description('Availability target, as a fraction.')
param availabilityTarget string = '0.995'

@description('Latency target: the fraction of BFF API requests faster than latencyThresholdMs.')
param latencyTarget string = '0.95'

@description('Latency threshold of the latency SLO, in milliseconds.')
param latencyThresholdMs string = '500'

@description('Seconds between two runs of the availability test from each location (300, 600 or 900).')
param availabilityTestFrequencySeconds int = 600

var tags = json(tagsJson)

// The BFF's readiness endpoint through the public ingress: it answers 200 only when the BFF and its database are ready.
var availabilityTestUrl = 'https://bff.${containerAppsDefaultDomain}/health/ready'

// Three locations near the default region (East US): two of three failing within an hour is enough to burn the budget
// fast; fewer locations cost less, more find regional network trouble sooner (docs/architecture/05-quality-attributes.md).
var availabilityTestLocations = [
  'us-va-ash-azr' // East US
  'us-il-ch1-azr' // North Central US
  'us-tx-sn1-azr' // South Central US
]

// KQL that keeps only the events inside demo hours. dayofweek() counts days from Sunday, so 1d..5d is Monday to Friday.
var demoHoursFilter = 'hourofday(TimeGenerated) >= ${demoHoursStartUtc} and hourofday(TimeGenerated) < ${demoHoursEndUtc} and (${demoWeekdaysOnly} == false or dayofweek(TimeGenerated) between (1d .. 5d))'

// Good and bad events of each SLO, one row per event with Total and Bad weights. ItemCount restores the counts of
// sampled telemetry. The BFF's health probes are not traced (ServiceDefaults), so the availability test's requests are
// counted once, as AppAvailabilityResults rows. The SignalR hub (/bff/hubs/...) holds long-lived connections and is
// left out of the latency SLO, which covers the context APIs the SPA loads its data from. The live relay's consumer
// spans (#301) are AppRequests rows of the BFF too, without a URL or an HTTP status: the availability SLO counts the
// HTTP requests only.
var availabilityEvents = '''
union
  (AppRequests
    | where AppRoleName == "bff" and isnotempty(Url)
    | project TimeGenerated, Total = ItemCount, Bad = iff(toint(ResultCode) >= 500, ItemCount, 0)),
  (AppAvailabilityResults
    | project TimeGenerated, Total = ItemCount, Bad = iff(Success == true, 0, ItemCount))
'''

var latencyEvents = '''
AppRequests
| where AppRoleName == "bff"
| where tostring(parse_url(Url).Path) startswith "/api/"
| project TimeGenerated, Total = ItemCount, Bad = iff(DurationMs >= __THRESHOLD_MS__, ItemCount, 0)
'''

// The events are trimmed: a blank line would end the KQL statement.
// Fires (one row) while both windows burn the budget at least burnRate times faster than the SLO allows.
var burnRateQueryTemplate = '''
let errorBudget = 1.0 - __TARGET__;
let burnRate = __BURN_RATE__;
let shortWindow = __SHORT_WINDOW__;
let events = __EVENTS__
| where TimeGenerated > ago(__LONG_WINDOW__)
| where __DEMO_HOURS__;
events
| summarize
    LongTotal = sum(Total), LongBad = sum(Bad),
    ShortTotal = sumif(Total, TimeGenerated > ago(shortWindow)), ShortBad = sumif(Bad, TimeGenerated > ago(shortWindow))
| where LongTotal >= __MIN_EVENTS__ and ShortTotal > 0
| extend LongBurnRate = todouble(LongBad) / LongTotal / errorBudget, ShortBurnRate = todouble(ShortBad) / ShortTotal / errorBudget
| where LongBurnRate >= burnRate and ShortBurnRate >= burnRate
| project LongBurnRate, ShortBurnRate, LongBad, LongTotal, ShortBad, ShortTotal
'''

var slos = [
  {
    name: 'availability'
    title: 'Availability 99.5 %'
    target: availabilityTarget
    events: trim(availabilityEvents)
  }
  {
    name: 'latency'
    title: 'BFF latency p95 < ${latencyThresholdMs} ms'
    target: latencyTarget
    events: trim(replace(latencyEvents, '__THRESHOLD_MS__', latencyThresholdMs))
  }
]

var windows = [
  {
    name: 'fast'
    longWindow: '1h'
    shortWindow: '5m'
    burnRate: '14.4'
    severity: 1
    evaluationFrequency: 'PT5M'
    windowSize: 'PT1H'
    minEvents: '10'
  }
  {
    name: 'medium'
    longWindow: '6h'
    shortWindow: '30m'
    burnRate: '6'
    severity: 2
    evaluationFrequency: 'PT15M'
    windowSize: 'PT6H'
    minEvents: '30'
  }
  {
    name: 'slow'
    longWindow: '1d'
    shortWindow: '2h'
    burnRate: '3'
    severity: 3
    evaluationFrequency: 'PT1H'
    windowSize: 'P1D'
    minEvents: '60'
  }
]

// Every (SLO, window) pair: two SLOs times three windows.
var rules = flatten(map(slos, slo => map(windows, window => {
  slo: slo
  window: window
})))

resource availabilityTest 'Microsoft.Insights/webtests@2022-06-15' = {
  name: '${namePrefix}-webtest-bff'
  location: location
  // Application Insights shows a test only when the test carries this hidden link to the component.
  tags: union(tags, {
    'hidden-link:${appInsightsId}': 'Resource'
  })
  kind: 'standard'
  properties: {
    SyntheticMonitorId: '${namePrefix}-webtest-bff'
    Name: 'BFF readiness'
    Description: 'GET ${availabilityTestUrl}: the availability SLO\'s probe (#96).'
    Kind: 'standard'
    Enabled: true
    Frequency: availabilityTestFrequencySeconds
    Timeout: 30
    RetryEnabled: true
    Locations: [for id in availabilityTestLocations: {
      Id: id
    }]
    Request: {
      RequestUrl: availabilityTestUrl
      HttpVerb: 'GET'
      ParseDependentRequests: false
    }
    ValidationRules: {
      ExpectedHttpStatusCode: 200
      SSLCheck: true
      SSLCertRemainingLifetimeCheck: 7
    }
  }
}

resource burnRateAlerts 'Microsoft.Insights/scheduledQueryRules@2023-12-01' = [for rule in rules: {
  name: '${namePrefix}-slo-${rule.slo.name}-${rule.window.name}-burn'
  location: location
  tags: tags
  kind: 'LogAlert'
  properties: {
    displayName: '${rule.slo.title}: ${rule.window.name} burn (${rule.window.burnRate}x over ${rule.window.longWindow} and ${rule.window.shortWindow})'
    description: 'The ${rule.slo.name} SLO\'s error budget burns at least ${rule.window.burnRate} times faster than allowed over the last ${rule.window.longWindow} and the last ${rule.window.shortWindow}, in demo hours (docs/architecture/05-quality-attributes.md).'
    severity: rule.window.severity
    enabled: true
    scopes: [
      workspaceId
    ]
    evaluationFrequency: rule.window.evaluationFrequency
    windowSize: rule.window.windowSize
    criteria: {
      allOf: [
        {
          query: replace(replace(replace(replace(replace(replace(replace(trim(burnRateQueryTemplate),
            '__EVENTS__', rule.slo.events),
            '__TARGET__', rule.slo.target),
            '__BURN_RATE__', rule.window.burnRate),
            '__LONG_WINDOW__', rule.window.longWindow),
            '__SHORT_WINDOW__', rule.window.shortWindow),
            '__MIN_EVENTS__', rule.window.minEvents),
            '__DEMO_HOURS__', demoHoursFilter)
          timeAggregation: 'Count'
          operator: 'GreaterThan'
          threshold: 0
          failingPeriods: {
            numberOfEvaluationPeriods: 1
            minFailingPeriodsToAlert: 1
          }
        }
      ]
    }
    autoMitigate: true
    actions: {
      actionGroups: [
        actionGroupId
      ]
    }
  }
}]

// One time series per topic ('*' takes in topics added later), about $0.10 each a month
// (docs/architecture/05-quality-attributes.md "What the SLOs cost").
resource deadLetterAlert 'Microsoft.Insights/metricAlerts@2018-03-01' = {
  name: '${namePrefix}-servicebus-dead-letters'
  location: 'global'
  tags: tags
  properties: {
    description: 'A Service Bus topic has dead-lettered messages in a subscription\'s dead-letter sub-queue (#278). Find the context, the cause and replay or purge with the runbook docs/runbooks/dead-letter-replay.md.'
    severity: 3
    enabled: true
    scopes: [
      serviceBusNamespaceId
    ]
    evaluationFrequency: 'PT15M'
    windowSize: 'PT15M'
    criteria: {
      'odata.type': 'Microsoft.Azure.Monitor.SingleResourceMultipleMetricCriteria'
      allOf: [
        {
          criterionType: 'StaticThresholdCriterion'
          name: 'dead-lettered-messages'
          metricNamespace: 'Microsoft.ServiceBus/namespaces'
          metricName: 'DeadletteredMessages'
          dimensions: [
            {
              name: 'EntityName'
              operator: 'Include'
              values: [
                '*'
              ]
            }
          ]
          timeAggregation: 'Maximum'
          operator: 'GreaterThan'
          threshold: 0
        }
      ]
    }
    autoMitigate: true
    actions: [
      {
        actionGroupId: actionGroupId
      }
    ]
  }
}

// The rows of each context's wolverine_dead_letters table, as its dead-letter monitor counts them every 30 seconds and
// the Azure Monitor exporter writes the gauge to AppMetrics (Sum is the value, AppRoleName the context). Fires (one row
// per context) while a context's latest count in the window is above 0. The native sub-queues (store "servicebus") are
// left to deadLetterAlert above.
var wolverineDeadLettersQuery = '''
AppMetrics
| where TimeGenerated > ago(15m)
| where Name == "carebridge.messaging.dead_letters"
| where tostring(Properties["carebridge.dead_letter.store"]) == "wolverine"
| summarize arg_max(TimeGenerated, Sum) by AppRoleName
| where Sum > 0
| project Context = AppRoleName, DeadLetters = Sum, LastReported = TimeGenerated
'''

// One rule without dimensions, so one time series ($0.50 a month at a 15-minute frequency); the alert's search results
// name the contexts.
resource wolverineDeadLetterAlert 'Microsoft.Insights/scheduledQueryRules@2023-12-01' = {
  name: '${namePrefix}-wolverine-dead-letters'
  location: location
  tags: tags
  kind: 'LogAlert'
  properties: {
    displayName: 'Dead letters in a context\'s wolverine_dead_letters table'
    description: 'A context reports dead letters in its wolverine_dead_letters table (handler failures, #278). Find the cause and replay or purge with the runbook docs/runbooks/dead-letter-replay.md.'
    severity: 3
    enabled: true
    scopes: [
      workspaceId
    ]
    evaluationFrequency: 'PT15M'
    windowSize: 'PT15M'
    criteria: {
      allOf: [
        {
          query: trim(wolverineDeadLettersQuery)
          timeAggregation: 'Count'
          operator: 'GreaterThan'
          threshold: 0
          failingPeriods: {
            numberOfEvaluationPeriods: 1
            minFailingPeriodsToAlert: 1
          }
        }
      ]
    }
    autoMitigate: true
    actions: {
      actionGroups: [
        actionGroupId
      ]
    }
  }
}

@description('The URL the availability test probes.')
output availabilityTestUrl string = availabilityTestUrl

@description('Names of the burn-rate alert rules.')
output burnRateAlertNames array = [for (rule, i) in rules: burnRateAlerts[i].name]

@description('Name of the Service Bus dead-letter alert rule.')
output deadLetterAlertName string = deadLetterAlert.name

@description('Name of the alert rule on the contexts\' wolverine_dead_letters tables.')
output wolverineDeadLetterAlertName string = wolverineDeadLetterAlert.name
