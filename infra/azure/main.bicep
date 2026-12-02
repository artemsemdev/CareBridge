targetScope = 'subscription'

param resourceGroupName string

param location string

param principalId string

param budget_monthly_usd string = '50'

param budget_alert_email string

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
  }
}

module messaging 'messaging/messaging.bicep' = {
  name: 'messaging'
  scope: rg
  params: {
    location: location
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

module keyvault 'keyvault/keyvault.bicep' = {
  name: 'keyvault'
  scope: rg
  params: {
    location: location
  }
}

module budget 'budget/budget.bicep' = {
  name: 'budget'
  scope: rg
  params: {
    location: location
    budgetName: 'cb-dev-budget'
    monthlyBudgetUsd: budget_monthly_usd
    alertEmail: budget_alert_email
  }
}