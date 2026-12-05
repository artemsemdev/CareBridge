@description('The location for the resource(s) to be deployed.')
param location string = resourceGroup().location

param aca_outputs_azure_container_apps_environment_default_domain string

param aca_outputs_azure_container_apps_environment_id string

param demo_reset_containerimage string

param demo_reset_identity_outputs_id string

param postgres_outputs_connectionstring string

param postgres_outputs_hostname string

param bff_oidc_authority_value string

param synthetic_data_client_id_value string

param keyvault_outputs_name string

param entra_tenant_id_value string

param demo_reset_identity_outputs_clientid string

param aca_outputs_azure_container_registry_endpoint string

param aca_outputs_azure_container_registry_managed_identity_id string

resource keyvault 'Microsoft.KeyVault/vaults@2024-11-01' existing = {
  name: keyvault_outputs_name
}

resource keyvault_synthetic_data_client_secret 'Microsoft.KeyVault/vaults/secrets@2024-11-01' existing = {
  name: 'synthetic-data-client-secret'
  parent: keyvault
}

resource demo_reset 'Microsoft.App/jobs@2025-07-01' = {
  name: 'demo-reset'
  location: location
  properties: {
    configuration: {
      secrets: [
        {
          name: 'carebridge--clientcredentials--clientsecret'
          identity: demo_reset_identity_outputs_id
          keyVaultUrl: keyvault_synthetic_data_client_secret.properties.secretUri
        }
      ]
      triggerType: 'Manual'
      replicaTimeout: 1800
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
          image: demo_reset_containerimage
          name: 'demo-reset'
          env: [
            {
              name: 'OTEL_DOTNET_EXPERIMENTAL_OTLP_RETRY'
              value: 'in_memory'
            }
            {
              name: 'CARE_MANAGEMENT_HTTP'
              value: 'https://care-management.internal.${aca_outputs_azure_container_apps_environment_default_domain}'
            }
            {
              name: 'services__care-management__http__0'
              value: 'https://care-management.internal.${aca_outputs_azure_container_apps_environment_default_domain}'
            }
            {
              name: 'MONITORING_HTTP'
              value: 'https://monitoring.internal.${aca_outputs_azure_container_apps_environment_default_domain}'
            }
            {
              name: 'services__monitoring__http__0'
              value: 'https://monitoring.internal.${aca_outputs_azure_container_apps_environment_default_domain}'
            }
            {
              name: 'COORDINATION_HTTP'
              value: 'https://coordination.internal.${aca_outputs_azure_container_apps_environment_default_domain}'
            }
            {
              name: 'services__coordination__http__0'
              value: 'https://coordination.internal.${aca_outputs_azure_container_apps_environment_default_domain}'
            }
            {
              name: 'ConnectionStrings__care-management-db'
              value: '${postgres_outputs_connectionstring};Database=care_management;Maximum Pool Size=1'
            }
            {
              name: 'ConnectionStrings__care_management_db'
              value: '${postgres_outputs_connectionstring};Database=care_management;Maximum Pool Size=1'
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
              name: 'ConnectionStrings__monitoring-db'
              value: '${postgres_outputs_connectionstring};Database=monitoring;Maximum Pool Size=1'
            }
            {
              name: 'ConnectionStrings__monitoring_db'
              value: '${postgres_outputs_connectionstring};Database=monitoring;Maximum Pool Size=1'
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
              name: 'ConnectionStrings__coordination-db'
              value: '${postgres_outputs_connectionstring};Database=coordination;Maximum Pool Size=1'
            }
            {
              name: 'ConnectionStrings__coordination_db'
              value: '${postgres_outputs_connectionstring};Database=coordination;Maximum Pool Size=1'
            }
            {
              name: 'COORDINATION_DB_HOST'
              value: postgres_outputs_hostname
            }
            {
              name: 'COORDINATION_DB_PORT'
              value: '5432'
            }
            {
              name: 'COORDINATION_DB_URI'
              value: 'postgresql://${postgres_outputs_hostname}/coordination'
            }
            {
              name: 'COORDINATION_DB_JDBCCONNECTIONSTRING'
              value: 'jdbc:postgresql://${postgres_outputs_hostname}/coordination?sslmode=require&authenticationPluginClassName=com.azure.identity.extensions.jdbc.postgresql.AzurePostgresqlAuthenticationPlugin'
            }
            {
              name: 'COORDINATION_DB_DATABASENAME'
              value: 'coordination'
            }
            {
              name: 'ConnectionStrings__notifications-db'
              value: '${postgres_outputs_connectionstring};Database=notifications;Maximum Pool Size=1'
            }
            {
              name: 'ConnectionStrings__notifications_db'
              value: '${postgres_outputs_connectionstring};Database=notifications;Maximum Pool Size=1'
            }
            {
              name: 'NOTIFICATIONS_DB_HOST'
              value: postgres_outputs_hostname
            }
            {
              name: 'NOTIFICATIONS_DB_PORT'
              value: '5432'
            }
            {
              name: 'NOTIFICATIONS_DB_URI'
              value: 'postgresql://${postgres_outputs_hostname}/notifications'
            }
            {
              name: 'NOTIFICATIONS_DB_JDBCCONNECTIONSTRING'
              value: 'jdbc:postgresql://${postgres_outputs_hostname}/notifications?sslmode=require&authenticationPluginClassName=com.azure.identity.extensions.jdbc.postgresql.AzurePostgresqlAuthenticationPlugin'
            }
            {
              name: 'NOTIFICATIONS_DB_DATABASENAME'
              value: 'notifications'
            }
            {
              name: 'ConnectionStrings__audit-db'
              value: '${postgres_outputs_connectionstring};Database=audit;Maximum Pool Size=1'
            }
            {
              name: 'ConnectionStrings__audit_db'
              value: '${postgres_outputs_connectionstring};Database=audit;Maximum Pool Size=1'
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
              name: 'ConnectionStrings__insights-db'
              value: '${postgres_outputs_connectionstring};Database=insights;Maximum Pool Size=1'
            }
            {
              name: 'ConnectionStrings__insights_db'
              value: '${postgres_outputs_connectionstring};Database=insights;Maximum Pool Size=1'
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
              name: 'ConnectionStrings__bff-db'
              value: '${postgres_outputs_connectionstring};Database=bff;Maximum Pool Size=1'
            }
            {
              name: 'ConnectionStrings__bff_db'
              value: '${postgres_outputs_connectionstring};Database=bff;Maximum Pool Size=1'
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
              name: 'CareBridge__ClientCredentials__Authority'
              value: bff_oidc_authority_value
            }
            {
              name: 'CareBridge__ClientCredentials__ClientId'
              value: synthetic_data_client_id_value
            }
            {
              name: 'CareBridge__ClientCredentials__ClientSecret'
              secretRef: 'carebridge--clientcredentials--clientsecret'
            }
            {
              name: 'SyntheticData__CareManagement__Scope'
              value: 'api://${entra_tenant_id_value}/carebridge-care-management/.default'
            }
            {
              name: 'SyntheticData__Monitoring__Scope'
              value: 'api://${entra_tenant_id_value}/carebridge-monitoring/.default'
            }
            {
              name: 'SyntheticData__Coordination__Scope'
              value: 'api://${entra_tenant_id_value}/carebridge-coordination/.default'
            }
            {
              name: 'AZURE_CLIENT_ID'
              value: demo_reset_identity_outputs_clientid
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
      '${demo_reset_identity_outputs_id}': { }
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