@description('The location for the resource(s) to be deployed.')
param location string = resourceGroup().location

param aca_outputs_azure_container_apps_environment_default_domain string

param aca_outputs_azure_container_apps_environment_id string

param bff_migrator_containerimage string

param bff_migrator_identity_outputs_id string

param postgres_outputs_connectionstring string

param postgres_outputs_hostname string

param bff_migrator_identity_outputs_clientid string

param aca_outputs_azure_container_registry_endpoint string

param aca_outputs_azure_container_registry_managed_identity_id string

resource bff_migrator 'Microsoft.App/jobs@2025-07-01' = {
  name: 'bff-migrator'
  location: location
  properties: {
    configuration: {
      triggerType: 'Manual'
      replicaTimeout: 900
      replicaRetryLimit: 0
      manualTriggerConfig: {
        replicaCompletionCount: 1
        parallelism: 1
      }
      registries: [
        {
          server: aca_outputs_azure_container_registry_endpoint
          identity: aca_outputs_azure_container_registry_managed_identity_id
        }
      ]
    }
    environmentId: aca_outputs_azure_container_apps_environment_id
    template: {
      containers: [
        {
          image: bff_migrator_containerimage
          name: 'bff-migrator'
          env: [
            {
              name: 'OTEL_DOTNET_EXPERIMENTAL_OTLP_RETRY'
              value: 'in_memory'
            }
            {
              name: 'ConnectionStrings__bff-db'
              value: '${postgres_outputs_connectionstring};Database=bff;Maximum Pool Size=5'
            }
            {
              name: 'ConnectionStrings__bff_db'
              value: '${postgres_outputs_connectionstring};Database=bff;Maximum Pool Size=5'
            }
            {
              name: 'BFF_DB_HOST'
              value: postgres_outputs_hostname
            }
            {
              name: 'BFF_DB_PORT'
              value: '5432'
            }
            {
              name: 'BFF_DB_URI'
              value: 'postgresql://${postgres_outputs_hostname}/bff'
            }
            {
              name: 'BFF_DB_JDBCCONNECTIONSTRING'
              value: 'jdbc:postgresql://${postgres_outputs_hostname}/bff?sslmode=require&authenticationPluginClassName=com.azure.identity.extensions.jdbc.postgresql.AzurePostgresqlAuthenticationPlugin'
            }
            {
              name: 'BFF_DB_DATABASENAME'
              value: 'bff'
            }
            {
              name: 'AZURE_CLIENT_ID'
              value: bff_migrator_identity_outputs_clientid
            }
            {
              name: 'AZURE_TOKEN_CREDENTIALS'
              value: 'ManagedIdentityCredential'
            }
          ]
        }
      ]
    }
  }
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${bff_migrator_identity_outputs_id}': { }
      '${aca_outputs_azure_container_registry_managed_identity_id}': { }
    }
  }
  tags: {
    app: 'carebridge'
    'cost-center': 'carebridge-portfolio'
    env: 'dev'
    owner: 'artemsemdev'
  }
}