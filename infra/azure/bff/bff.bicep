@description('The location for the resource(s) to be deployed.')
param location string = resourceGroup().location

param aca_outputs_azure_container_apps_environment_default_domain string

param aca_outputs_azure_container_apps_environment_id string

param bff_containerimage string

param bff_identity_outputs_id string

param bff_containerport string

param postgres_outputs_connectionstring string

param postgres_outputs_hostname string

param bff_oidc_authority_value string

param bff_oidc_client_id_value string

param keyvault_outputs_name string

param entra_tenant_id_value string

param bff_dataprotection_key_outputs_keyuri string

param messaging_outputs_servicebusendpoint string

param messaging_outputs_servicebushostname string

param appinsights_outputs_appinsightsconnectionstring string

param bff_identity_outputs_clientid string

param aca_outputs_azure_container_registry_endpoint string

param aca_outputs_azure_container_registry_managed_identity_id string

resource keyvault 'Microsoft.KeyVault/vaults@2024-11-01' existing = {
  name: keyvault_outputs_name
}

resource keyvault_bff_oidc_client_secret 'Microsoft.KeyVault/vaults/secrets@2024-11-01' existing = {
  name: 'bff-oidc-client-secret'
  parent: keyvault
}

resource bff 'Microsoft.App/containerApps@2025-10-02-preview' = {
  name: 'bff'
  location: location
  properties: {
    configuration: {
      secrets: [
        {
          name: 'bff--clientsecret'
          identity: bff_identity_outputs_id
          keyVaultUrl: keyvault_bff_oidc_client_secret.properties.secretUri
        }
      ]
      activeRevisionsMode: 'Multiple'
      ingress: {
        external: true
        targetPort: int(bff_containerport)
        transport: 'http'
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
          image: bff_containerimage
          name: 'bff'
          env: [
            {
              name: 'OTEL_DOTNET_EXPERIMENTAL_OTLP_RETRY'
              value: 'in_memory'
            }
            {
              name: 'ASPNETCORE_FORWARDEDHEADERS_ENABLED'
              value: 'true'
            }
            {
              name: 'HTTP_PORTS'
              value: bff_containerport
            }
            {
              name: 'ConnectionStrings__bff-db'
              value: '${postgres_outputs_connectionstring};Database=bff;Maximum Pool Size=20'
            }
            {
              name: 'ConnectionStrings__bff_db'
              value: '${postgres_outputs_connectionstring};Database=bff;Maximum Pool Size=20'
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
              name: 'Bff__IdentityProvider'
              value: 'EntraExternalId'
            }
            {
              name: 'Bff__Authority'
              value: bff_oidc_authority_value
            }
            {
              name: 'Bff__ClientId'
              value: bff_oidc_client_id_value
            }
            {
              name: 'Bff__ClientSecret'
              secretRef: 'bff--clientsecret'
            }
            {
              name: 'Bff__ApiScopeTemplate'
              value: 'api://${entra_tenant_id_value}/{audience}/access_as_user'
            }
            {
              name: 'Bff__DataProtection__KeyVaultKeyUri'
              value: bff_dataprotection_key_outputs_keyuri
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
              name: 'Bff__Contexts__care-management__Audience'
              value: 'carebridge-care-management'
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
              name: 'Bff__Contexts__monitoring__Audience'
              value: 'carebridge-monitoring'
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
              name: 'Bff__Contexts__coordination__Audience'
              value: 'carebridge-coordination'
            }
            {
              name: 'NOTIFICATIONS_HTTP'
              value: 'https://notifications.internal.${aca_outputs_azure_container_apps_environment_default_domain}'
            }
            {
              name: 'services__notifications__http__0'
              value: 'https://notifications.internal.${aca_outputs_azure_container_apps_environment_default_domain}'
            }
            {
              name: 'Bff__Contexts__notifications__Audience'
              value: 'carebridge-notifications'
            }
            {
              name: 'AUDIT_HTTP'
              value: 'https://audit.internal.${aca_outputs_azure_container_apps_environment_default_domain}'
            }
            {
              name: 'services__audit__http__0'
              value: 'https://audit.internal.${aca_outputs_azure_container_apps_environment_default_domain}'
            }
            {
              name: 'Bff__Contexts__audit__Audience'
              value: 'carebridge-audit'
            }
            {
              name: 'INSIGHTS_HTTP'
              value: 'https://insights.internal.${aca_outputs_azure_container_apps_environment_default_domain}'
            }
            {
              name: 'services__insights__http__0'
              value: 'https://insights.internal.${aca_outputs_azure_container_apps_environment_default_domain}'
            }
            {
              name: 'Bff__Contexts__insights__Audience'
              value: 'carebridge-insights'
            }
            {
              name: 'ConnectionStrings__messaging'
              value: messaging_outputs_servicebusendpoint
            }
            {
              name: 'MESSAGING_HOST'
              value: messaging_outputs_servicebushostname
            }
            {
              name: 'MESSAGING_URI'
              value: messaging_outputs_servicebusendpoint
            }
            {
              name: 'APPLICATIONINSIGHTS_CONNECTION_STRING'
              value: appinsights_outputs_appinsightsconnectionstring
            }
            {
              name: 'AZURE_CLIENT_ID'
              value: bff_identity_outputs_clientid
            }
            {
              name: 'AZURE_TOKEN_CREDENTIALS'
              value: 'ManagedIdentityCredential'
            }
          ]
        }
      ]
      scale: {
        minReplicas: 1
        maxReplicas: 1
      }
    }
  }
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${bff_identity_outputs_id}': { }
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