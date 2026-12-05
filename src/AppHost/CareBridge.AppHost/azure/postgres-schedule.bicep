// Stop schedule of the environment's PostgreSQL Flexible Server (#97, ADR-017 cost guardrail 3): two Logic Apps
// (Consumption) stop the server when demo hours end and start it again shortly before they begin, so the server's
// compute is billed only around demo hours (storage is billed either way). It runs in Azure, not in GitHub Actions: no
// scheduled workflow, no credentials outside Azure.
//
//   cb-<env>-logic-pg-stop    at the end of demo hours           POST <server>/stop
//   cb-<env>-logic-pg-start   15 minutes before demo hours begin  POST <server>/start
//
// Off by default (parameter postgres-auto-stop, CAREBRIDGE_POSTGRES_AUTO_STOP in scripts/azure/deploy.sh): both Logic
// Apps are deployed in the Disabled state, which costs nothing. Turned on, the demo is down outside demo hours (every
// request that needs the database fails) and so is a deployment, until the server is started again
// (scripts/azure/postgres-power.sh start; spin-up.sh does it first). Azure starts a server that has been stopped for
// seven days on its own; the weekday schedule never leaves it stopped that long.
//
// Each Logic App calls Azure Resource Manager with its system-assigned identity, which has Contributor on this server
// only: there is no narrower built-in role that can start and stop a flexible server, and a custom role would outlive
// the resource group (teardown deletes the group, not role definitions). Calling stop on a stopped server, or start on
// a running one, fails that run and changes nothing.
//
// A hand-written module that the AppHost adds with AddBicepTemplate("postgres-schedule", "azure/postgres-schedule.bicep")
// when it is published; aspire publish copies it into infra/azure/postgres-schedule/.

@description('Name prefix of the environment, cb-<env>.')
param namePrefix string

@description('Name of the PostgreSQL Flexible Server in this resource group (postgres module output name).')
param postgresServerName string

@description('true: the schedule runs; anything else: both Logic Apps are deployed disabled (Aspire parameter postgres-auto-stop).')
param autoStop string = 'false'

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

var enabled = toLower(autoStop) == 'true'
var tags = json(tagsJson)
var startHour = int(demoHoursStartUtc)
var endHour = int(demoHoursEndUtc)
var weekdaysOnly = toLower(demoWeekdaysOnly) == 'true'

// The server takes a few minutes to start, so it starts at hh:45 of the hour before demo hours (at 00:00 when they
// begin at midnight). Demo hours that end at 24 stop the server at 00:00 of the next day.
var startAtHour = startHour == 0 ? 0 : startHour - 1
var startAtMinute = startHour == 0 ? 0 : 45
var stopAtHour = endHour % 24
var weekdays = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday']
var dayAfterWeekdays = ['Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday']

// Contributor: start and stop the server (Microsoft.DBforPostgreSQL/flexibleServers/start/action, .../stop/action).
var contributorRoleId = 'b24988ac-6180-42a0-ab88-20f3382dd24c'

resource server 'Microsoft.DBforPostgreSQL/flexibleServers@2024-08-01' existing = {
  name: postgresServerName
}

var serverUrl = '${environment().resourceManager}${skip(server.id, 1)}'

var schedules = [
  {
    name: 'stop'
    hour: stopAtHour
    minute: 0
    days: endHour == 24 ? dayAfterWeekdays : weekdays
  }
  {
    name: 'start'
    hour: startAtHour
    minute: startAtMinute
    days: weekdays
  }
]

resource workflows 'Microsoft.Logic/workflows@2019-05-01' = [
  for schedule in schedules: {
    name: '${namePrefix}-logic-pg-${schedule.name}'
    location: location
    tags: tags
    identity: {
      type: 'SystemAssigned'
    }
    properties: {
      state: enabled ? 'Enabled' : 'Disabled'
      definition: {
        '$schema': 'https://schema.management.azure.com/providers/Microsoft.Logic/schemas/2016-06-01/workflowdefinition.json#'
        contentVersion: '1.0.0.0'
        triggers: {
          schedule: {
            type: 'Recurrence'
            recurrence: weekdaysOnly
              ? {
                  frequency: 'Week'
                  interval: 1
                  timeZone: 'UTC'
                  schedule: {
                    weekDays: schedule.days
                    hours: [schedule.hour]
                    minutes: [schedule.minute]
                  }
                }
              : {
                  frequency: 'Day'
                  interval: 1
                  timeZone: 'UTC'
                  schedule: {
                    hours: [schedule.hour]
                    minutes: [schedule.minute]
                  }
                }
          }
        }
        actions: {
          '${schedule.name}_server': {
            type: 'Http'
            runAfter: {}
            inputs: {
              method: 'POST'
              uri: '${serverUrl}/${schedule.name}?api-version=2024-08-01'
              authentication: {
                type: 'ManagedServiceIdentity'
                audience: environment().resourceManager
              }
            }
          }
        }
      }
    }
  }
]

resource roles 'Microsoft.Authorization/roleAssignments@2022-04-01' = [
  for (schedule, i) in schedules: {
    name: guid(server.id, workflows[i].id, contributorRoleId)
    scope: server
    properties: {
      principalId: workflows[i].identity.principalId
      principalType: 'ServicePrincipal'
      roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', contributorRoleId)
    }
  }
]

@description('Whether the schedule runs.')
output enabled bool = enabled
