@description('The location for the resource(s) to be deployed.')
param location string = resourceGroup().location

resource coordination_identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2024-11-30' = {
  name: 'cb-dev-id-coordination'
  location: location
  tags: {
    app: 'carebridge'
    'cost-center': 'carebridge-portfolio'
    env: 'dev'
    owner: 'artemsemdev'
  }
}

output id string = coordination_identity.id

output clientId string = coordination_identity.properties.clientId

output principalId string = coordination_identity.properties.principalId

output principalName string = coordination_identity.name

output name string = coordination_identity.name