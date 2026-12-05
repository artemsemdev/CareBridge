@description('The location for the resource(s) to be deployed.')
param location string = resourceGroup().location

param aca_outputs_azure_container_apps_environment_default_domain string

param aca_outputs_azure_container_apps_environment_id string

param notifications_containerimage string

param notifications_identity_outputs_id string

param notifications_containerport string

param postgres_outputs_connectionstring string

param postgres_outputs_hostname string

param messaging_outputs_servicebusendpoint string

param messaging_outputs_servicebushostname string

param bff_oidc_authority_value string

param entra_tenant_id_value string

param notifications_api_client_id_value string

param bff_oidc_client_id_value string

param notifications_email_outputs_endpoint string

param notifications_email_outputs_senderaddress string

param appinsights_outputs_appinsightsconnectionstring string

param notifications_identity_outputs_clientid string

param aca_outputs_azure_container_registry_endpoint string

param aca_outputs_azure_container_registry_managed_identity_id string

resource notifications 'Microsoft.App/containerApps@2025-10-02-preview' = {
  name: 'notifications'
  location: location
  properties: {
    configuration: {
      activeRevisionsMode: 'Multiple'
      ingress: {
        external: false
        targetPort: int(notifications_containerport)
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
          image: notifications_containerimage
          name: 'notifications'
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
              value: notifications_containerport
            }
            {
              name: 'ConnectionStrings__notifications-db'
              value: '${postgres_outputs_connectionstring};Database=notifications;Maximum Pool Size=7'
            }
            {
              name: 'ConnectionStrings__notifications_db'
              value: '${postgres_outputs_connectionstring};Database=notifications;Maximum Pool Size=7'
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
              value: notifications_api_client_id_value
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
              name: 'Notifications__Email__Provider'
              value: 'AzureCommunicationServices'
            }
            {
              name: 'Notifications__Email__AzureCommunicationServices__Endpoint'
              value: notifications_email_outputs_endpoint
            }
            {
              name: 'Notifications__Email__SenderAddress'
              value: notifications_email_outputs_senderaddress
            }
            {
              name: 'Notifications__Links__SpaBaseUrl'
              value: 'https://bff.${aca_outputs_azure_container_apps_environment_default_domain}'
            }
            {
              name: 'APPLICATIONINSIGHTS_CONNECTION_STRING'
              value: appinsights_outputs_appinsightsconnectionstring
            }
            {
              name: 'AZURE_CLIENT_ID'
              value: notifications_identity_outputs_clientid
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
      '${notifications_identity_outputs_id}': { }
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