@description('The location for the resource(s) to be deployed.')
param location string = resourceGroup().location

param applicationType string = 'web'

param kind string = 'web'

param logs_outputs_loganalyticsworkspaceid string

resource appinsights 'Microsoft.Insights/components@2020-02-02' = {
  name: 'cb-dev-appi'
  kind: kind
  location: location
  properties: {
    Application_Type: applicationType
    WorkspaceResourceId: logs_outputs_loganalyticsworkspaceid
  }
  tags: {
    'aspire-resource-name': 'appinsights'
    app: 'carebridge'
    'cost-center': 'carebridge-portfolio'
    env: 'dev'
    owner: 'artemsemdev'
  }
}

output appInsightsConnectionString string = appinsights.properties.ConnectionString

output name string = appinsights.name

output id string = appinsights.id