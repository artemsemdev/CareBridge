@description('The location for the resource(s) to be deployed.')
param location string = resourceGroup().location

param aca_outputs_azure_container_apps_environment_default_domain string

param aca_outputs_azure_container_apps_environment_id string

param care_management_migrator_containerimage string

param care_management_migrator_identity_outputs_id string

param postgres_outputs_connectionstring string

param postgres_outputs_hostname string

param care_management_migrator_identity_outputs_clientid string

param aca_outputs_azure_container_registry_endpoint string

param aca_outputs_azure_container_registry_managed_identity_id string

resource care_management_migrator 'Microsoft.App/jobs@2025-07-01' = {
  name: 'care-management-migrator'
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
          image: care_management_migrator_containerimage
          name: 'care-management-migrator'
          env: [
            {
              name: 'OTEL_DOTNET_EXPERIMENTAL_OTLP_RETRY'
              value: 'in_memory'
            }
            {
              name: 'ConnectionStrings__care-management-db'
              value: '${postgres_outputs_connectionstring};Database=care_management;Maximum Pool Size=5'
            }
            {
              name: 'ConnectionStrings__care_management_db'
              value: '${postgres_outputs_connectionstring};Database=care_management;Maximum Pool Size=5'
            }
            {
              name: 'CARE_MANAGEMENT_DB_HOST'
              value: postgres_outputs_hostname
            }
            {
              name: 'CARE_MANAGEMENT_DB_PORT'
              value: '5432'
            }
            {
              name: 'CARE_MANAGEMENT_DB_URI'
              value: 'postgresql://${postgres_outputs_hostname}/care_management'
            }
            {
              name: 'CARE_MANAGEMENT_DB_JDBCCONNECTIONSTRING'
              value: 'jdbc:postgresql://${postgres_outputs_hostname}/care_management?sslmode=require&authenticationPluginClassName=com.azure.identity.extensions.jdbc.postgresql.AzurePostgresqlAuthenticationPlugin'
            }
            {
              name: 'CARE_MANAGEMENT_DB_DATABASENAME'
              value: 'care_management'
            }
            {
              name: 'AZURE_CLIENT_ID'
              value: care_management_migrator_identity_outputs_clientid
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
      '${care_management_migrator_identity_outputs_id}': { }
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