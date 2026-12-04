// Where the environment's alerts go (#96): one action group that every alert rule of the environment notifies (the SLO
// burn-rate alerts in slo-alerts.bicep and, from #97, the budget).
//
// A hand-written module that the AppHost adds with AddBicepTemplate("alert-routing", "azure/alert-routing.bicep") when it
// is published; aspire publish copies it into infra/azure/alert-routing/. The e-mail address is the Aspire parameter
// alert-email (CAREBRIDGE_ALERT_EMAIL in scripts/azure/deploy.sh), never a value in a tracked file. Without it (its
// default is 'none') the action group has no receiver: the alerts still fire and show in the portal (Monitor > Alerts),
// but nobody is e-mailed.

@description('Name prefix of the environment, cb-<env>.')
param namePrefix string

@description('E-mail address that receives the alerts (Aspire parameter alert-email). \'none\' or any value without @: no receiver.')
param alertEmail string = 'none'

@description('Tags of every resource as a JSON object: app, env, owner, cost-center (the AppHost\'s AzureLandingZoneOptions.Tags).')
param tagsJson string

// Aspire passes the location to every module; action groups are global.
#disable-next-line no-unused-params
param location string = resourceGroup().location

var emailReceivers = !contains(alertEmail, '@')
  ? []
  : [
      {
        name: 'operator-email'
        emailAddress: alertEmail
        useCommonAlertSchema: true
      }
    ]

resource actionGroup 'Microsoft.Insights/actionGroups@2023-01-01' = {
  name: '${namePrefix}-ag-ops'
  location: 'global'
  tags: json(tagsJson)
  properties: {
    // At most 12 characters; shown as the sender of SMS and push notifications (none are configured).
    groupShortName: take(namePrefix, 12)
    enabled: true
    emailReceivers: emailReceivers
  }
}

@description('Resource ID of the action group, for the alert rules and the budget.')
output id string = actionGroup.id
