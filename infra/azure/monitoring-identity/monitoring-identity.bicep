@description('The location for the resource(s) to be deployed.')
param location string = resourceGroup().location

resource monitoring_identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2024-11-30' = {
  name: 'cb-dev-id-monitoring'
  location: location
  tags: {
    app: 'carebridge'
    'cost-center': 'carebridge-portfolio'
    env: 'dev'
    owner: 'artemsemdev'
  }
}

output id string = monitoring_identity.id

output clientId string = monitoring_identity.properties.clientId

output principalId string = monitoring_identity.properties.principalId

output principalName string = monitoring_identity.name

output name string = monitoring_identity.name