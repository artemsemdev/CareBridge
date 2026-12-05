@description('The location for the resource(s) to be deployed.')
param location string = resourceGroup().location

param aca_outputs_azure_container_apps_environment_default_domain string

param aca_outputs_azure_container_apps_environment_id string

param insights_migrator_containerimage string

param insights_migrator_identity_outputs_id string

param postgres_outputs_connectionstring string

param postgres_outputs_hostname string

param insights_migrator_identity_outputs_clientid string

param aca_outputs_azure_container_registry_endpoint string

param aca_outputs_azure_container_registry_managed_identity_id string

resource insights_migrator 'Microsoft.App/jobs@2025-07-01' = {
  name: 'insights-migrator'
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
          image: insights_migrator_containerimage
          name: 'insights-migrator'
          env: [
            {
              name: 'OTEL_DOTNET_EXPERIMENTAL_OTLP_RETRY'
              value: 'in_memory'
            }
            {
              name: 'ConnectionStrings__insights-db'
              value: '${postgres_outputs_connectionstring};Database=insights;Maximum Pool Size=5'
            }
            {
              name: 'ConnectionStrings__insights_db'
              value: '${postgres_outputs_connectionstring};Database=insights;Maximum Pool Size=5'
            }
            {
              name: 'INSIGHTS_DB_HOST'
              value: postgres_outputs_hostname
            }
            {
              name: 'INSIGHTS_DB_PORT'
              value: '5432'
            }
            {
              name: 'INSIGHTS_DB_URI'
              value: 'postgresql://${postgres_outputs_hostname}/insights'
            }
            {
              name: 'INSIGHTS_DB_JDBCCONNECTIONSTRING'
              value: 'jdbc:postgresql://${postgres_outputs_hostname}/insights?sslmode=require&authenticationPluginClassName=com.azure.identity.extensions.jdbc.postgresql.AzurePostgresqlAuthenticationPlugin'
            }
            {
              name: 'INSIGHTS_DB_DATABASENAME'
              value: 'insights'
            }
            {
              name: 'AZURE_CLIENT_ID'
              value: insights_migrator_identity_outputs_clientid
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
      '${insights_migrator_identity_outputs_id}': { }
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