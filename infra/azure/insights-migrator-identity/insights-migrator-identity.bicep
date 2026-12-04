@description('The location for the resource(s) to be deployed.')
param location string = resourceGroup().location

resource insights_migrator_identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2024-11-30' = {
  name: 'cb-dev-id-insights-migrator'
  location: location
  tags: {
    app: 'carebridge'
    'cost-center': 'carebridge-portfolio'
    env: 'dev'
    owner: 'artemsemdev'
  }
}

output id string = insights_migrator_identity.id

output clientId string = insights_migrator_identity.properties.clientId

output principalId string = insights_migrator_identity.properties.principalId

output principalName string = insights_migrator_identity.name

output name string = insights_migrator_identity.name