// E-mail for the Notifications context in Azure (#80): Azure Communication Services Email with an Azure-managed sender
// domain, and the notifications API's permission to send.
//
// A hand-written module that the AppHost adds with AddBicepTemplate("notifications-email", ...) when it is published;
// aspire publish copies it into infra/azure/notifications-email/. Aspire 17 has no stable Communication Services
// integration (ADR-015 takes stable packages only), hence the template. With aspire run the API sends to Mailpit instead.
//
// The API signs in with its user-assigned managed identity (DefaultAzureCredential): no connection string, no access
// key. Communication and Email Service Owner is the built-in role that Communication Services documents for sending
// e-mail with Microsoft Entra ID; it is assigned on this one resource only.
//
// The Azure-managed domain (<guid>.azurecomm.net) needs no DNS and sends from DoNotReply@ that domain, with Azure's
// low sending limits: enough for the demo, which never sends to real people (the recipients are the synthetic demo
// personas, docs/deployment/azure.md).

@description('Name prefix of the environment, cb-<env>.')
param namePrefix string

@description('Principal ID of the notifications API\'s user-assigned managed identity (output of notifications-identity).')
param principalId string

@description('Where Communication Services stores the e-mail data at rest.')
param dataLocation string = 'United States'

@description('Tags of every resource as a JSON object: app, env, owner, cost-center (the AppHost\'s AzureLandingZoneOptions.Tags).')
param tagsJson string

// Aspire passes the location to every module; Communication Services resources are global.
#disable-next-line no-unused-params
param location string = resourceGroup().location

// take(uniqueString(resourceGroup().id), 6), as the AppHost's naming convention: Communication Services names are global.
var token = take(uniqueString(resourceGroup().id), 6)

var tags = json(tagsJson)

// Communication and Email Service Owner.
var emailSenderRoleId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '09976791-48a7-449e-bb21-39d1a415f350')

resource emailService 'Microsoft.Communication/emailServices@2023-04-01' = {
  name: '${namePrefix}-ecs-${token}'
  location: 'global'
  tags: tags
  properties: {
    dataLocation: dataLocation
  }
}

resource managedDomain 'Microsoft.Communication/emailServices/domains@2023-04-01' = {
  parent: emailService
  name: 'AzureManagedDomain'
  location: 'global'
  tags: tags
  properties: {
    domainManagement: 'AzureManaged'
    // No tracking links or pixels in the messages.
    userEngagementTracking: 'Disabled'
  }
}

resource communication 'Microsoft.Communication/communicationServices@2023-04-01' = {
  name: '${namePrefix}-acs-${token}'
  location: 'global'
  tags: tags
  properties: {
    dataLocation: dataLocation
    linkedDomains: [
      managedDomain.id
    ]
  }
}

resource emailSender 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(communication.id, principalId, emailSenderRoleId)
  scope: communication
  properties: {
    principalId: principalId
    roleDefinitionId: emailSenderRoleId
    principalType: 'ServicePrincipal'
  }
}

@description('The endpoint the API sends to (Notifications__Email__AzureCommunicationServices__Endpoint).')
output endpoint string = 'https://${communication.properties.hostName}'

@description('The sender address of the Azure-managed domain (Notifications__Email__SenderAddress).')
output senderAddress string = 'DoNotReply@${managedDomain.properties.mailFromSenderDomain}'
