// The Key Vault key that wraps the BFF's Data Protection key ring (#60, docs/architecture/identity.md).
//
// A hand-written module that the AppHost adds with AddBicepTemplate("bff-dataprotection-key", ...); aspire publish copies
// it into infra/azure/bff-dataprotection-key/. Azure.Provisioning has no type for Key Vault keys, hence the template.
//
// The key ring itself stays in the BFF's PostgreSQL database; every key in it is encrypted with this key
// (ProtectKeysWithAzureKeyVault), so a copy of the database alone decrypts no session cookie. The BFF's managed
// identity uses the key with Key Vault Crypto Service Encryption User (wrap and unwrap only, no export).
//
// Creating a key through ARM only ever creates it: when the key exists, ARM returns it and writes nothing, so every
// deployment keeps the same key and its versions. Rotate it in Key Vault (a new version); keys wrapped with older
// versions still unwrap, because the wrapped blob names the version it used.

@description('Name of the environment\'s Key Vault (output of the keyvault module).')
param keyVaultName string

@description('Name of the key.')
param keyName string = 'bff-dataprotection'

// Aspire passes the location to every module; a key has its vault's.
#disable-next-line no-unused-params
param location string = resourceGroup().location

resource vault 'Microsoft.KeyVault/vaults@2024-11-01' existing = {
  name: keyVaultName
}

resource key 'Microsoft.KeyVault/vaults/keys@2024-11-01' = {
  parent: vault
  name: keyName
  properties: {
    kty: 'RSA'
    keySize: 3072
    keyOps: [
      'wrapKey'
      'unwrapKey'
    ]
    attributes: {
      enabled: true
      exportable: false
    }
  }
}

@description('The versionless key identifier, https://<vault>.vault.azure.net/keys/<name>; the BFF always wraps with the current version.')
output keyUri string = key.properties.keyUri
