@description('The location for the resource(s) to be deployed.')
param location string = resourceGroup().location

resource insights_identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2024-11-30' = {
  name: 'cb-dev-id-insights'
  location: location
  tags: {
    app: 'carebridge'
    'cost-center': 'carebridge-portfolio'
    env: 'dev'
    owner: 'artemsemdev'
  }
}

output id string = insights_identity.id

output clientId string = insights_identity.properties.clientId

output principalId string = insights_identity.properties.principalId

output principalName string = insights_identity.name

output name string = insights_identity.name