@description('The location for the resource(s) to be deployed.')
param location string = resourceGroup().location

resource care_management_migrator_identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2024-11-30' = {
  name: 'cb-dev-id-care-management-migrator'
  location: location
  tags: {
    app: 'carebridge'
    'cost-center': 'carebridge-portfolio'
    env: 'dev'
    owner: 'artemsemdev'
  }
}

output id string = care_management_migrator_identity.id

output clientId string = care_management_migrator_identity.properties.clientId

output principalId string = care_management_migrator_identity.properties.principalId

output principalName string = care_management_migrator_identity.name

output name string = care_management_migrator_identity.name