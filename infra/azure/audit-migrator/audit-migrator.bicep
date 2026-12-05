@description('The location for the resource(s) to be deployed.')
param location string = resourceGroup().location

param aca_outputs_azure_container_apps_environment_default_domain string

param aca_outputs_azure_container_apps_environment_id string

param audit_migrator_containerimage string

param audit_migrator_identity_outputs_id string

param postgres_outputs_connectionstring string

param postgres_outputs_hostname string

param audit_migrator_identity_outputs_clientid string

param aca_outputs_azure_container_registry_endpoint string

param aca_outputs_azure_container_registry_managed_identity_id string

resource audit_migrator 'Microsoft.App/jobs@2025-07-01' = {
  name: 'audit-migrator'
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
          image: audit_migrator_containerimage
          name: 'audit-migrator'
          env: [
            {
              name: 'OTEL_DOTNET_EXPERIMENTAL_OTLP_RETRY'
              value: 'in_memory'
            }
            {
              name: 'ConnectionStrings__audit-db'
              value: '${postgres_outputs_connectionstring};Database=audit;Maximum Pool Size=5'
            }
            {
              name: 'ConnectionStrings__audit_db'
              value: '${postgres_outputs_connectionstring};Database=audit;Maximum Pool Size=5'
            }
            {
              name: 'AUDIT_DB_HOST'
              value: postgres_outputs_hostname
            }
            {
              name: 'AUDIT_DB_PORT'
              value: '5432'
            }
            {
              name: 'AUDIT_DB_URI'
              value: 'postgresql://${postgres_outputs_hostname}/audit'
            }
            {
              name: 'AUDIT_DB_JDBCCONNECTIONSTRING'
              value: 'jdbc:postgresql://${postgres_outputs_hostname}/audit?sslmode=require&authenticationPluginClassName=com.azure.identity.extensions.jdbc.postgresql.AzurePostgresqlAuthenticationPlugin'
            }
            {
              name: 'AUDIT_DB_DATABASENAME'
              value: 'audit'
            }
            {
              name: 'AZURE_CLIENT_ID'
              value: audit_migrator_identity_outputs_clientid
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
      '${audit_migrator_identity_outputs_id}': { }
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