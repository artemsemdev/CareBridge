@description('The location for the resource(s) to be deployed.')
param location string = resourceGroup().location

resource audit_migrator_identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2024-11-30' = {
  name: 'cb-dev-id-audit-migrator'
  location: location
  tags: {
    app: 'carebridge'
    'cost-center': 'carebridge-portfolio'
    env: 'dev'
    owner: 'artemsemdev'
  }
}

output id string = audit_migrator_identity.id

output clientId string = audit_migrator_identity.properties.clientId

output principalId string = audit_migrator_identity.properties.principalId

output principalName string = audit_migrator_identity.name

output name string = audit_migrator_identity.name