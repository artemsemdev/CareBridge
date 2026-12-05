@description('The location for the resource(s) to be deployed.')
param location string = resourceGroup().location

resource demo_reset_identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2024-11-30' = {
  name: 'cb-dev-id-demo-reset'
  location: location
  tags: {
    app: 'carebridge'
    'cost-center': 'carebridge-portfolio'
    env: 'dev'
    owner: 'artemsemdev'
  }
}

output id string = demo_reset_identity.id

output clientId string = demo_reset_identity.properties.clientId

output principalId string = demo_reset_identity.properties.principalId

output principalName string = demo_reset_identity.name

output name string = demo_reset_identity.name