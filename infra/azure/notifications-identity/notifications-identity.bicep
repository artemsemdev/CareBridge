@description('The location for the resource(s) to be deployed.')
param location string = resourceGroup().location

resource notifications_identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2024-11-30' = {
  name: 'cb-dev-id-notifications'
  location: location
  tags: {
    app: 'carebridge'
    'cost-center': 'carebridge-portfolio'
    env: 'dev'
    owner: 'artemsemdev'
  }
}

output id string = notifications_identity.id

output clientId string = notifications_identity.properties.clientId

output principalId string = notifications_identity.properties.principalId

output principalName string = notifications_identity.name

output name string = notifications_identity.name