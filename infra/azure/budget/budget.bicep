// Monthly cost budget of one CareBridge environment (#57, ADR-017 "Cost guardrails").
//
// A hand-written module that the AppHost adds with AddBicepTemplate("budget", "azure/budget.bicep"); aspire publish
// copies it into infra/azure/budget/. It is deployed into the environment's resource group, so the budget covers
// exactly that resource group. Budgets send e-mails; they never stop or delete resources.

@description('Budget name, cb-<env>-budget.')
param budgetName string

@description('Monthly budget in whole US dollars (Aspire parameter budget-monthly-usd).')
param monthlyBudgetUsd string

@description('E-mail address that receives the alerts (Aspire parameter budget-alert-email).')
param alertEmail string

@description('First day of the current month (UTC), where the budget period starts.')
param startDate string = '${utcNow('yyyy-MM')}-01'

// Aspire passes the location to every module; a budget has none.
#disable-next-line no-unused-params
param location string = resourceGroup().location

var contactEmails = [
  alertEmail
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
        contactEmails: contactEmails
      }
      actual80: {
        enabled: true
        operator: 'GreaterThanOrEqualTo'
        threshold: 80
        thresholdType: 'Actual'
        contactEmails: contactEmails
      }
      actual100: {
        enabled: true
        operator: 'GreaterThanOrEqualTo'
        threshold: 100
        thresholdType: 'Actual'
        contactEmails: contactEmails
      }
      forecast100: {
        enabled: true
        operator: 'GreaterThanOrEqualTo'
        threshold: 100
        thresholdType: 'Forecasted'
        contactEmails: contactEmails
      }
    }
  }
}

output name string = budget.name
