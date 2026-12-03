@description('The location for the resource(s) to be deployed.')
param location string = resourceGroup().location

resource monitoring_migrator_identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2024-11-30' = {
  name: 'cb-dev-id-monitoring-migrator'
  location: location
  tags: {
    app: 'carebridge'
    'cost-center': 'carebridge-portfolio'
    env: 'dev'
    owner: 'artemsemdev'
  }
}

output id string = monitoring_migrator_identity.id

output clientId string = monitoring_migrator_identity.properties.clientId

output principalId string = monitoring_migrator_identity.properties.principalId

output principalName string = monitoring_migrator_identity.name

output name string = monitoring_migrator_identity.name