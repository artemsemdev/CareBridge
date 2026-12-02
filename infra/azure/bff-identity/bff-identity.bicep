@description('The location for the resource(s) to be deployed.')
param location string = resourceGroup().location

resource bff_identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2024-11-30' = {
  name: 'cb-dev-id-bff'
  location: location
  tags: {
    app: 'carebridge'
    'cost-center': 'carebridge-portfolio'
    env: 'dev'
    owner: 'artemsemdev'
  }
}

output id string = bff_identity.id

output clientId string = bff_identity.properties.clientId

output principalId string = bff_identity.properties.principalId

output principalName string = bff_identity.name

output name string = bff_identity.name