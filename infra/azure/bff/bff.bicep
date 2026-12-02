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

@secure()
param bff_oidc_client_secret_value string

param bff_identity_outputs_clientid string

param aca_outputs_azure_container_registry_endpoint string

param aca_outputs_azure_container_registry_managed_identity_id string

resource bff 'Microsoft.App/containerApps@2025-10-02-preview' = {
  name: 'bff'
  location: location
  properties: {
    configuration: {
      secrets: [
        {
          name: 'bff--clientsecret'
          value: bff_oidc_client_secret_value
        }
      ]
      activeRevisionsMode: 'Single'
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
              value: '${postgres_outputs_connectionstring};Database=bff'
            }
            {
              name: 'ConnectionStrings__bff_db'
              value: '${postgres_outputs_connectionstring};Database=bff'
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
              name: 'Bff__Authority'
              value: bff_oidc_authority_value
            }
            {
              name: 'Bff__ClientId'
              value: 'carebridge-bff'
            }
            {
              name: 'Bff__ClientSecret'
              secretRef: 'bff--clientsecret'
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