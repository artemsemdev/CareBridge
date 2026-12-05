@description('The location for the resource(s) to be deployed.')
param location string = resourceGroup().location

param aca_outputs_azure_container_apps_environment_default_domain string

param aca_outputs_azure_container_apps_environment_id string

param monitoring_containerimage string

param monitoring_identity_outputs_id string

param monitoring_containerport string

param postgres_outputs_connectionstring string

param postgres_outputs_hostname string

param messaging_outputs_servicebusendpoint string

param messaging_outputs_servicebushostname string

param bff_oidc_authority_value string

param entra_tenant_id_value string

param monitoring_api_client_id_value string

param bff_oidc_client_id_value string

param synthetic_data_client_id_value string

param appinsights_outputs_appinsightsconnectionstring string

param monitoring_identity_outputs_clientid string

param aca_outputs_azure_container_registry_endpoint string

param aca_outputs_azure_container_registry_managed_identity_id string

resource monitoring 'Microsoft.App/containerApps@2025-10-02-preview' = {
  name: 'monitoring'
  location: location
  properties: {
    configuration: {
      activeRevisionsMode: 'Multiple'
      ingress: {
        external: false
        targetPort: int(monitoring_containerport)
        transport: 'http'
      }
      registries: [
        {
          server: aca_outputs_azure_container_registry_endpoint
          identity: aca_outputs_azure_container_registry_managed_identity_id
        }
      ]
      runtime: {
        dotnet: {
          autoConfigureDataProtection: true
        }
      }
    }
    environmentId: aca_outputs_azure_container_apps_environment_id
    template: {
      containers: [
        {
          image: monitoring_containerimage
          name: 'monitoring'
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
              value: monitoring_containerport
            }
            {
              name: 'ConnectionStrings__monitoring-db'
              value: '${postgres_outputs_connectionstring};Database=monitoring;Maximum Pool Size=7'
            }
            {
              name: 'ConnectionStrings__monitoring_db'
              value: '${postgres_outputs_connectionstring};Database=monitoring;Maximum Pool Size=7'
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
              name: 'CareBridge__Security__Authority'
              value: bff_oidc_authority_value
            }
            {
              name: 'CareBridge__Security__Issuer'
              value: 'https://${entra_tenant_id_value}.ciamlogin.com/${entra_tenant_id_value}/v2.0'
            }
            {
              name: 'CareBridge__Security__Audience'
              value: monitoring_api_client_id_value
            }
            {
              name: 'CareBridge__Security__AuthorizedParty'
              value: bff_oidc_client_id_value
            }
            {
              name: 'CareBridge__Security__AllowHttpMetadata'
              value: 'false'
            }
            {
              name: 'CareBridge__Security__MachineClients__0'
              value: synthetic_data_client_id_value
            }
            {
              name: 'APPLICATIONINSIGHTS_CONNECTION_STRING'
              value: appinsights_outputs_appinsightsconnectionstring
            }
            {
              name: 'AZURE_CLIENT_ID'
              value: monitoring_identity_outputs_clientid
            }
            {
              name: 'AZURE_TOKEN_CREDENTIALS'
              value: 'ManagedIdentityCredential'
            }
          ]
        }
      ]
      scale: {
        minReplicas: 0
        maxReplicas: 2
        rules: [
          {
            name: 'http'
            http: {
              metadata: {
                concurrentRequests: '10'
              }
            }
          }
        ]
      }
    }
  }
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${monitoring_identity_outputs_id}': { }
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