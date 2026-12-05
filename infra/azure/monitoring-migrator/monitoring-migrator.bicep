@description('The location for the resource(s) to be deployed.')
param location string = resourceGroup().location

param aca_outputs_azure_container_apps_environment_default_domain string

param aca_outputs_azure_container_apps_environment_id string

param monitoring_migrator_containerimage string

param monitoring_migrator_identity_outputs_id string

param postgres_outputs_connectionstring string

param postgres_outputs_hostname string

param monitoring_migrator_identity_outputs_clientid string

param aca_outputs_azure_container_registry_endpoint string

param aca_outputs_azure_container_registry_managed_identity_id string

resource monitoring_migrator 'Microsoft.App/jobs@2025-07-01' = {
  name: 'monitoring-migrator'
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
          image: monitoring_migrator_containerimage
          name: 'monitoring-migrator'
          env: [
            {
              name: 'OTEL_DOTNET_EXPERIMENTAL_OTLP_RETRY'
              value: 'in_memory'
            }
            {
              name: 'ConnectionStrings__monitoring-db'
              value: '${postgres_outputs_connectionstring};Database=monitoring;Maximum Pool Size=5'
            }
            {
              name: 'ConnectionStrings__monitoring_db'
              value: '${postgres_outputs_connectionstring};Database=monitoring;Maximum Pool Size=5'
            }
            {
              name: 'MONITORING_DB_HOST'
              value: postgres_outputs_hostname
            }
            {
              name: 'MONITORING_DB_PORT'
              value: '5432'
            }
            {
              name: 'MONITORING_DB_URI'
              value: 'postgresql://${postgres_outputs_hostname}/monitoring'
            }
            {
              name: 'MONITORING_DB_JDBCCONNECTIONSTRING'
              value: 'jdbc:postgresql://${postgres_outputs_hostname}/monitoring?sslmode=require&authenticationPluginClassName=com.azure.identity.extensions.jdbc.postgresql.AzurePostgresqlAuthenticationPlugin'
            }
            {
              name: 'MONITORING_DB_DATABASENAME'
              value: 'monitoring'
            }
            {
              name: 'AZURE_CLIENT_ID'
              value: monitoring_migrator_identity_outputs_clientid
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
      '${monitoring_migrator_identity_outputs_id}': { }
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