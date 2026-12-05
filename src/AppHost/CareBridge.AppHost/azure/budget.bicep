// Monthly cost budget of one CareBridge environment (#57, ADR-017 "Cost guardrails").
//
// A hand-written module that the AppHost adds with AddBicepTemplate("budget", "azure/budget.bicep"); aspire publish
// copies it into infra/azure/budget/. It is deployed into the environment's resource group, so the budget covers
// exactly that resource group. Budgets send e-mails; they never stop or delete resources.
//
// Notifications (#97) go to the environment's action group (alert-routing.bicep), whose e-mail receiver is the Aspire
// parameter alert-email (CAREBRIDGE_ALERT_EMAIL), the same address as the SLO alerts, and to the resource group's
// Owners, so a budget alert reaches someone even when no alert e-mail is set.

@description('Budget name, cb-<env>-budget.')
param budgetName string

@description('Monthly budget in whole US dollars (Aspire parameter budget-monthly-usd).')
param monthlyBudgetUsd string

@description('Resource ID of the action group the notifications go to (alert-routing module output id).')
param actionGroupId string

@description('First day of the current month (UTC), where the budget period starts.')
param startDate string = '${utcNow('yyyy-MM')}-01'

// Aspire passes the location to every module; a budget has none.
#disable-next-line no-unused-params
param location string = resourceGroup().location

var contactGroups = [
  actionGroupId
]

var contactRoles = [
  'Owner'
]

resource budget 'Microsoft.Consumption/budgets@2023-11-01' = {
  name: budgetName
  properties: {
    category: 'Cost'
    amount: int(monthlyBudgetUsd)
    timeGrain: 'Monthly'
    timePeriod: {
      startDate: startDate
    }
    notifications: {
      actual50: {
        enabled: true
        operator: 'GreaterThanOrEqualTo'
        threshold: 50
        thresholdType: 'Actual'
        // The address is the action group's receiver, so it is not repeated here (it would get every alert twice).
        contactEmails: []
        contactGroups: contactGroups
        contactRoles: contactRoles
      }
      actual80: {
        enabled: true
        operator: 'GreaterThanOrEqualTo'
        threshold: 80
        thresholdType: 'Actual'
        // The address is the action group's receiver, so it is not repeated here (it would get every alert twice).
        contactEmails: []
        contactGroups: contactGroups
        contactRoles: contactRoles
      }
      actual100: {
        enabled: true
        operator: 'GreaterThanOrEqualTo'
        threshold: 100
        thresholdType: 'Actual'
        // The address is the action group's receiver, so it is not repeated here (it would get every alert twice).
        contactEmails: []
        contactGroups: contactGroups
        contactRoles: contactRoles
      }
      forecast100: {
        enabled: true
        operator: 'GreaterThanOrEqualTo'
        threshold: 100
        thresholdType: 'Forecasted'
        // The address is the action group's receiver, so it is not repeated here (it would get every alert twice).
        contactEmails: []
        contactGroups: contactGroups
        contactRoles: contactRoles
      }
    }
  }
}

output name string = budget.name
