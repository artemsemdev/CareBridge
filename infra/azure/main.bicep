targetScope = 'subscription'

param resourceGroupName string

param location string

param principalId string

param postgres_admin_group_object_id string

param postgres_admin_group_name string

param alert_email string = 'none'

param budget_monthly_usd string = '100'

param postgres_auto_stop string = 'false'

resource rg 'Microsoft.Resources/resourceGroups@2023-07-01' = {
  name: resourceGroupName
  location: location
  tags: {
    app: 'carebridge'
    'cost-center': 'carebridge-portfolio'
    env: 'dev'
    owner: 'artemsemdev'
  }
}

module postgres 'postgres/postgres.bicep' = {
  name: 'postgres'
  scope: rg
  params: {
    location: location
    operatorsGroupObjectId: postgres_admin_group_object_id
    operatorsGroupName: postgres_admin_group_name
  }
}

module messaging 'messaging/messaging.bicep' = {
  name: 'messaging'
  scope: rg
  params: {
    location: location
  }
}

module keyvault 'keyvault/keyvault.bicep' = {
  name: 'keyvault'
  scope: rg
  params: {
    location: location
  }
}

module bff_dataprotection_key 'bff-dataprotection-key/bff-dataprotection-key.bicep' = {
  name: 'bff-dataprotection-key'
  scope: rg
  params: {
    location: location
    keyVaultName: keyvault.outputs.name
  }
}

module notifications_identity 'notifications-identity/notifications-identity.bicep' = {
  name: 'notifications-identity'
  scope: rg
  params: {
    location: location
  }
}

module notifications_email 'notifications-email/notifications-email.bicep' = {
  name: 'notifications-email'
  scope: rg
  params: {
    location: location
    namePrefix: 'cb-dev'
    principalId: notifications_identity.outputs.principalId
    tagsJson: '{"app":"carebridge","cost-center":"carebridge-portfolio","env":"dev","owner":"artemsemdev"}'
  }
}

module logs 'logs/logs.bicep' = {
  name: 'logs'
  scope: rg
  params: {
    location: location
  }
}

module appinsights 'appinsights/appinsights.bicep' = {
  name: 'appinsights'
  scope: rg
  params: {
    location: location
    logs_outputs_loganalyticsworkspaceid: logs.outputs.logAnalyticsWorkspaceId
  }
}

module aca_acr 'aca-acr/aca-acr.bicep' = {
  name: 'aca-acr'
  scope: rg
  params: {
    location: location
  }
}

module aca 'aca/aca.bicep' = {
  name: 'aca'
  scope: rg
  params: {
    location: location
    aca_acr_outputs_name: aca_acr.outputs.name
    logs_outputs_name: logs.outputs.name
    userPrincipalId: principalId
  }
}

module alert_routing 'alert-routing/alert-routing.bicep' = {
  name: 'alert-routing'
  scope: rg
  params: {
    location: location
    namePrefix: 'cb-dev'
    alertEmail: alert_email
    tagsJson: '{"app":"carebridge","cost-center":"carebridge-portfolio","env":"dev","owner":"artemsemdev"}'
  }
}

module slo_alerts 'slo-alerts/slo-alerts.bicep' = {
  name: 'slo-alerts'
  scope: rg
  params: {
    location: location
    namePrefix: 'cb-dev'
    appInsightsId: appinsights.outputs.id
    workspaceId: logs.outputs.logAnalyticsWorkspaceId
    actionGroupId: alert_routing.outputs.id
    containerAppsDefaultDomain: aca.outputs.AZURE_CONTAINER_APPS_ENVIRONMENT_DEFAULT_DOMAIN
    serviceBusNamespaceId: messaging.outputs.id
    demoHoursStartUtc: '8'
    demoHoursEndUtc: '20'
    demoWeekdaysOnly: 'true'
    tagsJson: '{"app":"carebridge","cost-center":"carebridge-portfolio","env":"dev","owner":"artemsemdev"}'
  }
}

module workbook 'workbook/workbook.bicep' = {
  name: 'workbook'
  scope: rg
  params: {
    location: location
    namePrefix: 'cb-dev'
    workspaceId: logs.outputs.logAnalyticsWorkspaceId
    demoHoursStartUtc: '8'
    demoHoursEndUtc: '20'
    demoWeekdaysOnly: 'true'
    tagsJson: '{"app":"carebridge","cost-center":"carebridge-portfolio","env":"dev","owner":"artemsemdev"}'
  }
}

module budget 'budget/budget.bicep' = {
  name: 'budget'
  scope: rg
  params: {
    location: location
    budgetName: 'cb-dev-budget'
    monthlyBudgetUsd: budget_monthly_usd
    actionGroupId: alert_routing.outputs.id
  }
}

module postgres_schedule 'postgres-schedule/postgres-schedule.bicep' = {
  name: 'postgres-schedule'
  scope: rg
  params: {
    location: location
    namePrefix: 'cb-dev'
    postgresServerName: postgres.outputs.name
    autoStop: postgres_auto_stop
    demoHoursStartUtc: '8'
    demoHoursEndUtc: '20'
    demoWeekdaysOnly: 'true'
    tagsJson: '{"app":"carebridge","cost-center":"carebridge-portfolio","env":"dev","owner":"artemsemdev"}'
  }
}

module bff_migrator_identity 'bff-migrator-identity/bff-migrator-identity.bicep' = {
  name: 'bff-migrator-identity'
  scope: rg
  params: {
    location: location
  }
}

module bff_migrator_roles_postgres 'bff-migrator-roles-postgres/bff-migrator-roles-postgres.bicep' = {
  name: 'bff-migrator-roles-postgres'
  scope: rg
  params: {
    location: location
    postgres_outputs_name: postgres.outputs.name
    principalId: bff_migrator_identity.outputs.principalId
    principalName: bff_migrator_identity.outputs.principalName
  }
}

module bff_identity 'bff-identity/bff-identity.bicep' = {
  name: 'bff-identity'
  scope: rg
  params: {
    location: location
  }
}

module bff_roles_keyvault 'bff-roles-keyvault/bff-roles-keyvault.bicep' = {
  name: 'bff-roles-keyvault'
  scope: rg
  params: {
    location: location
    keyvault_outputs_name: keyvault.outputs.name
    principalId: bff_identity.outputs.principalId
  }
}

module bff_roles_messaging 'bff-roles-messaging/bff-roles-messaging.bicep' = {
  name: 'bff-roles-messaging'
  scope: rg
  params: {
    location: location
    messaging_outputs_name: messaging.outputs.name
    principalId: bff_identity.outputs.principalId
  }
}

module bff_roles_postgres 'bff-roles-postgres/bff-roles-postgres.bicep' = {
  name: 'bff-roles-postgres'
  scope: rg
  params: {
    location: location
    postgres_outputs_name: postgres.outputs.name
    principalId: bff_identity.outputs.principalId
    principalName: bff_identity.outputs.principalName
  }
}

module care_management_migrator_identity 'care-management-migrator-identity/care-management-migrator-identity.bicep' = {
  name: 'care-management-migrator-identity'
  scope: rg
  params: {
    location: location
  }
}

module care_management_migrator_roles_postgres 'care-management-migrator-roles-postgres/care-management-migrator-roles-postgres.bicep' = {
  name: 'care-management-migrator-roles-postgres'
  scope: rg
  params: {
    location: location
    postgres_outputs_name: postgres.outputs.name
    principalId: care_management_migrator_identity.outputs.principalId
    principalName: care_management_migrator_identity.outputs.principalName
  }
}

module care_management_identity 'care-management-identity/care-management-identity.bicep' = {
  name: 'care-management-identity'
  scope: rg
  params: {
    location: location
  }
}

module care_management_roles_messaging 'care-management-roles-messaging/care-management-roles-messaging.bicep' = {
  name: 'care-management-roles-messaging'
  scope: rg
  params: {
    location: location
    messaging_outputs_name: messaging.outputs.name
    principalId: care_management_identity.outputs.principalId
  }
}

module care_management_roles_postgres 'care-management-roles-postgres/care-management-roles-postgres.bicep' = {
  name: 'care-management-roles-postgres'
  scope: rg
  params: {
    location: location
    postgres_outputs_name: postgres.outputs.name
    principalId: care_management_identity.outputs.principalId
    principalName: care_management_identity.outputs.principalName
  }
}

module monitoring_migrator_identity 'monitoring-migrator-identity/monitoring-migrator-identity.bicep' = {
  name: 'monitoring-migrator-identity'
  scope: rg
  params: {
    location: location
  }
}

module monitoring_migrator_roles_postgres 'monitoring-migrator-roles-postgres/monitoring-migrator-roles-postgres.bicep' = {
  name: 'monitoring-migrator-roles-postgres'
  scope: rg
  params: {
    location: location
    postgres_outputs_name: postgres.outputs.name
    principalId: monitoring_migrator_identity.outputs.principalId
    principalName: monitoring_migrator_identity.outputs.principalName
  }
}

module monitoring_identity 'monitoring-identity/monitoring-identity.bicep' = {
  name: 'monitoring-identity'
  scope: rg
  params: {
    location: location
  }
}

module monitoring_roles_messaging 'monitoring-roles-messaging/monitoring-roles-messaging.bicep' = {
  name: 'monitoring-roles-messaging'
  scope: rg
  params: {
    location: location
    messaging_outputs_name: messaging.outputs.name
    principalId: monitoring_identity.outputs.principalId
  }
}

module monitoring_roles_postgres 'monitoring-roles-postgres/monitoring-roles-postgres.bicep' = {
  name: 'monitoring-roles-postgres'
  scope: rg
  params: {
    location: location
    postgres_outputs_name: postgres.outputs.name
    principalId: monitoring_identity.outputs.principalId
    principalName: monitoring_identity.outputs.principalName
  }
}

module coordination_migrator_identity 'coordination-migrator-identity/coordination-migrator-identity.bicep' = {
  name: 'coordination-migrator-identity'
  scope: rg
  params: {
    location: location
  }
}

module coordination_migrator_roles_postgres 'coordination-migrator-roles-postgres/coordination-migrator-roles-postgres.bicep' = {
  name: 'coordination-migrator-roles-postgres'
  scope: rg
  params: {
    location: location
    postgres_outputs_name: postgres.outputs.name
    principalId: coordination_migrator_identity.outputs.principalId
    principalName: coordination_migrator_identity.outputs.principalName
  }
}

module coordination_identity 'coordination-identity/coordination-identity.bicep' = {
  name: 'coordination-identity'
  scope: rg
  params: {
    location: location
  }
}

module coordination_roles_messaging 'coordination-roles-messaging/coordination-roles-messaging.bicep' = {
  name: 'coordination-roles-messaging'
  scope: rg
  params: {
    location: location
    messaging_outputs_name: messaging.outputs.name
    principalId: coordination_identity.outputs.principalId
  }
}

module coordination_roles_postgres 'coordination-roles-postgres/coordination-roles-postgres.bicep' = {
  name: 'coordination-roles-postgres'
  scope: rg
  params: {
    location: location
    postgres_outputs_name: postgres.outputs.name
    principalId: coordination_identity.outputs.principalId
    principalName: coordination_identity.outputs.principalName
  }
}

module notifications_migrator_identity 'notifications-migrator-identity/notifications-migrator-identity.bicep' = {
  name: 'notifications-migrator-identity'
  scope: rg
  params: {
    location: location
  }
}

module notifications_migrator_roles_postgres 'notifications-migrator-roles-postgres/notifications-migrator-roles-postgres.bicep' = {
  name: 'notifications-migrator-roles-postgres'
  scope: rg
  params: {
    location: location
    postgres_outputs_name: postgres.outputs.name
    principalId: notifications_migrator_identity.outputs.principalId
    principalName: notifications_migrator_identity.outputs.principalName
  }
}

module notifications_roles_messaging 'notifications-roles-messaging/notifications-roles-messaging.bicep' = {
  name: 'notifications-roles-messaging'
  scope: rg
  params: {
    location: location
    messaging_outputs_name: messaging.outputs.name
    principalId: notifications_identity.outputs.principalId
  }
}

module notifications_roles_postgres 'notifications-roles-postgres/notifications-roles-postgres.bicep' = {
  name: 'notifications-roles-postgres'
  scope: rg
  params: {
    location: location
    postgres_outputs_name: postgres.outputs.name
    principalId: notifications_identity.outputs.principalId
    principalName: notifications_identity.outputs.principalName
  }
}

module audit_migrator_identity 'audit-migrator-identity/audit-migrator-identity.bicep' = {
  name: 'audit-migrator-identity'
  scope: rg
  params: {
    location: location
  }
}

module audit_migrator_roles_postgres 'audit-migrator-roles-postgres/audit-migrator-roles-postgres.bicep' = {
  name: 'audit-migrator-roles-postgres'
  scope: rg
  params: {
    location: location
    postgres_outputs_name: postgres.outputs.name
    principalId: audit_migrator_identity.outputs.principalId
    principalName: audit_migrator_identity.outputs.principalName
  }
}

module audit_identity 'audit-identity/audit-identity.bicep' = {
  name: 'audit-identity'
  scope: rg
  params: {
    location: location
  }
}

module audit_roles_messaging 'audit-roles-messaging/audit-roles-messaging.bicep' = {
  name: 'audit-roles-messaging'
  scope: rg
  params: {
    location: location
    messaging_outputs_name: messaging.outputs.name
    principalId: audit_identity.outputs.principalId
  }
}

module audit_roles_postgres 'audit-roles-postgres/audit-roles-postgres.bicep' = {
  name: 'audit-roles-postgres'
  scope: rg
  params: {
    location: location
    postgres_outputs_name: postgres.outputs.name
    principalId: audit_identity.outputs.principalId
    principalName: audit_identity.outputs.principalName
  }
}

module insights_migrator_identity 'insights-migrator-identity/insights-migrator-identity.bicep' = {
  name: 'insights-migrator-identity'
  scope: rg
  params: {
    location: location
  }
}

module insights_migrator_roles_postgres 'insights-migrator-roles-postgres/insights-migrator-roles-postgres.bicep' = {
  name: 'insights-migrator-roles-postgres'
  scope: rg
  params: {
    location: location
    postgres_outputs_name: postgres.outputs.name
    principalId: insights_migrator_identity.outputs.principalId
    principalName: insights_migrator_identity.outputs.principalName
  }
}

module insights_identity 'insights-identity/insights-identity.bicep' = {
  name: 'insights-identity'
  scope: rg
  params: {
    location: location
  }
}

module insights_roles_messaging 'insights-roles-messaging/insights-roles-messaging.bicep' = {
  name: 'insights-roles-messaging'
  scope: rg
  params: {
    location: location
    messaging_outputs_name: messaging.outputs.name
    principalId: insights_identity.outputs.principalId
  }
}

module insights_roles_postgres 'insights-roles-postgres/insights-roles-postgres.bicep' = {
  name: 'insights-roles-postgres'
  scope: rg
  params: {
    location: location
    postgres_outputs_name: postgres.outputs.name
    principalId: insights_identity.outputs.principalId
    principalName: insights_identity.outputs.principalName
  }
}

module demo_reset_identity 'demo-reset-identity/demo-reset-identity.bicep' = {
  name: 'demo-reset-identity'
  scope: rg
  params: {
    location: location
  }
}

module demo_reset_roles_keyvault 'demo-reset-roles-keyvault/demo-reset-roles-keyvault.bicep' = {
  name: 'demo-reset-roles-keyvault'
  scope: rg
  params: {
    location: location
    keyvault_outputs_name: keyvault.outputs.name
    principalId: demo_reset_identity.outputs.principalId
  }
}

module demo_reset_roles_postgres 'demo-reset-roles-postgres/demo-reset-roles-postgres.bicep' = {
  name: 'demo-reset-roles-postgres'
  scope: rg
  params: {
    location: location
    postgres_outputs_name: postgres.outputs.name
    principalId: demo_reset_identity.outputs.principalId
    principalName: demo_reset_identity.outputs.principalName
  }
}

output aca_AZURE_CONTAINER_APPS_ENVIRONMENT_DEFAULT_DOMAIN string = aca.outputs.AZURE_CONTAINER_APPS_ENVIRONMENT_DEFAULT_DOMAIN

output aca_AZURE_CONTAINER_APPS_ENVIRONMENT_ID string = aca.outputs.AZURE_CONTAINER_APPS_ENVIRONMENT_ID

output aca_AZURE_CONTAINER_REGISTRY_ENDPOINT string = aca.outputs.AZURE_CONTAINER_REGISTRY_ENDPOINT

output aca_AZURE_CONTAINER_REGISTRY_MANAGED_IDENTITY_ID string = aca.outputs.AZURE_CONTAINER_REGISTRY_MANAGED_IDENTITY_ID

output bff_migrator_identity_id string = bff_migrator_identity.outputs.id

output postgres_connectionString string = postgres.outputs.connectionString

output postgres_hostName string = postgres.outputs.hostName

output bff_migrator_identity_clientId string = bff_migrator_identity.outputs.clientId

output bff_identity_id string = bff_identity.outputs.id

output keyvault_name string = keyvault.outputs.name

output keyvault_vaultUri string = keyvault.outputs.vaultUri

output bff_dataprotection_key_keyUri string = bff_dataprotection_key.outputs.keyUri

output messaging_serviceBusEndpoint string = messaging.outputs.serviceBusEndpoint

output messaging_serviceBusHostName string = messaging.outputs.serviceBusHostName

output appinsights_appInsightsConnectionString string = appinsights.outputs.appInsightsConnectionString

output bff_identity_clientId string = bff_identity.outputs.clientId

output care_management_migrator_identity_id string = care_management_migrator_identity.outputs.id

output care_management_migrator_identity_clientId string = care_management_migrator_identity.outputs.clientId

output care_management_identity_id string = care_management_identity.outputs.id

output care_management_identity_clientId string = care_management_identity.outputs.clientId

output monitoring_migrator_identity_id string = monitoring_migrator_identity.outputs.id

output monitoring_migrator_identity_clientId string = monitoring_migrator_identity.outputs.clientId

output monitoring_identity_id string = monitoring_identity.outputs.id

output monitoring_identity_clientId string = monitoring_identity.outputs.clientId

output coordination_migrator_identity_id string = coordination_migrator_identity.outputs.id

output coordination_migrator_identity_clientId string = coordination_migrator_identity.outputs.clientId

output coordination_identity_id string = coordination_identity.outputs.id

output coordination_identity_clientId string = coordination_identity.outputs.clientId

output notifications_migrator_identity_id string = notifications_migrator_identity.outputs.id

output notifications_migrator_identity_clientId string = notifications_migrator_identity.outputs.clientId

output notifications_identity_id string = notifications_identity.outputs.id

output notifications_email_endpoint string = notifications_email.outputs.endpoint

output notifications_email_senderAddress string = notifications_email.outputs.senderAddress

output notifications_identity_clientId string = notifications_identity.outputs.clientId

output audit_migrator_identity_id string = audit_migrator_identity.outputs.id

output audit_migrator_identity_clientId string = audit_migrator_identity.outputs.clientId

output audit_identity_id string = audit_identity.outputs.id

output audit_identity_clientId string = audit_identity.outputs.clientId

output insights_migrator_identity_id string = insights_migrator_identity.outputs.id

output insights_migrator_identity_clientId string = insights_migrator_identity.outputs.clientId

output insights_identity_id string = insights_identity.outputs.id

output insights_identity_clientId string = insights_identity.outputs.clientId

output demo_reset_identity_id string = demo_reset_identity.outputs.id

output demo_reset_identity_clientId string = demo_reset_identity.outputs.clientId