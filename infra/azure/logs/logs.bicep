@description('The location for the resource(s) to be deployed.')
param location string = resourceGroup().location

resource logs 'Microsoft.OperationalInsights/workspaces@2025-02-01' = {
  name: 'cb-dev-log'
  location: location
  properties: {
    retentionInDays: 30
    sku: {
      name: 'PerGB2018'
    }
    workspaceCapping: {
      dailyQuotaGb: json('0.5')
    }
  }
  tags: {
    'aspire-resource-name': 'logs'
    app: 'carebridge'
    'cost-center': 'carebridge-portfolio'
    env: 'dev'
    owner: 'artemsemdev'
  }
}

output logAnalyticsWorkspaceId string = logs.id

output name string = logs.name