@description('The location for the resource(s) to be deployed.')
param location string = resourceGroup().location

resource keyvault 'Microsoft.KeyVault/vaults@2024-11-01' = {
  name: 'cb-dev-kv-${take(uniqueString(resourceGroup().id), 6)}'
  location: location
  properties: {
    tenantId: tenant().tenantId
    sku: {
      family: 'A'
      name: 'standard'
    }
    softDeleteRetentionInDays: 7
    enableRbacAuthorization: true
  }
  tags: {
    'aspire-resource-name': 'keyvault'
    app: 'carebridge'
    'cost-center': 'carebridge-portfolio'
    env: 'dev'
    owner: 'artemsemdev'
  }
}

output vaultUri string = keyvault.properties.vaultUri

output name string = keyvault.name

output id string = keyvault.id