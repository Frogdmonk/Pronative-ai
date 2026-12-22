// Module 7: Container Apps + Cosmos DB, wired with a managed identity.
// NOT DEPLOYED. Read it, compile it, never deploy it without a cost check first.

targetScope = 'resourceGroup'

@description('Region for every resource. Defaults to the resource group region.')
param location string = resourceGroup().location

@description('Short prefix used in resource names.')
param prefix string = 'support'

@description('Container image for the API. The default is Microsoft\'s public quickstart image.')
param apiImage string = 'mcr.microsoft.com/k8se/quickstart:latest'

var suffix = uniqueString(resourceGroup().id)
var databaseName = 'support'
var containerName = 'messages'

// Built-in Cosmos DB data-plane role "Cosmos DB Built-in Data Contributor".
// It is a Cosmos role, not an Azure RBAC role, so it has its own fixed id.
var cosmosDataContributorRoleId = '00000000-0000-0000-0000-000000000002'

// 1. Logs: Container Apps needs a Log Analytics workspace for its console output.
resource logs 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: '${prefix}-logs-${suffix}'
  location: location
  properties: {
    sku: { name: 'PerGB2018' }
    retentionInDays: 30
  }
}

// 2. Environment: the shared network and log boundary that apps run inside.
resource environment 'Microsoft.App/managedEnvironments@2024-03-01' = {
  name: '${prefix}-env-${suffix}'
  location: location
  properties: {
    appLogsConfiguration: {
      destination: 'log-analytics'
      logAnalyticsConfiguration: {
        customerId: logs.properties.customerId
        sharedKey: logs.listKeys().primarySharedKey
      }
    }
  }
}

// 3. Cosmos DB account. disableLocalAuth turns OFF keys and connection strings,
//    so the only way in is an Entra ID token (the managed identity).
resource cosmos 'Microsoft.DocumentDB/databaseAccounts@2024-05-15' = {
  name: '${prefix}-cosmos-${suffix}'
  location: location
  kind: 'GlobalDocumentDB'
  properties: {
    databaseAccountOfferType: 'Standard'
    enableFreeTier: true // only one free-tier account is allowed per subscription
    disableLocalAuth: true
    consistencyPolicy: { defaultConsistencyLevel: 'Session' }
    locations: [
      { locationName: location, failoverPriority: 0 }
    ]
  }
}

resource database 'Microsoft.DocumentDB/databaseAccounts/sqlDatabases@2024-05-15' = {
  parent: cosmos
  name: databaseName
  properties: {
    resource: { id: databaseName }
  }
}

// 4. Container with the partition key. Every item must carry a sessionId field.
resource messages 'Microsoft.DocumentDB/databaseAccounts/sqlDatabases/containers@2024-05-15' = {
  parent: database
  name: containerName
  properties: {
    resource: {
      id: containerName
      partitionKey: {
        paths: [ '/sessionId' ]
        kind: 'Hash'
      }
    }
    // Throughput is not set, so the service default applies. Check the RU/s and the
    // cost in the portal before any deploy.
  }
}

// 5. The API as a Container App, with a system-assigned managed identity.
//    The identity is created together with the app and deleted with it.
resource api 'Microsoft.App/containerApps@2024-03-01' = {
  name: '${prefix}-api'
  location: location
  identity: { type: 'SystemAssigned' }
  properties: {
    managedEnvironmentId: environment.id
    configuration: {
      ingress: {
        external: true
        targetPort: 8080
      }
    }
    template: {
      containers: [
        {
          name: 'api'
          image: apiImage
          resources: { cpu: json('0.25'), memory: '0.5Gi' }
          env: [
            // An address, not a secret. The app gets a token from Entra ID instead of a key.
            { name: 'COSMOS_ENDPOINT', value: cosmos.properties.documentEndpoint }
          ]
        }
      ]
      scale: { minReplicas: 0, maxReplicas: 1 }
    }
  }
}

// 6. Role assignment: "this identity may read and write data in this Cosmos account".
resource dataAccess 'Microsoft.DocumentDB/databaseAccounts/sqlRoleAssignments@2024-05-15' = {
  parent: cosmos
  name: guid(cosmos.id, api.id, cosmosDataContributorRoleId)
  properties: {
    roleDefinitionId: '${cosmos.id}/sqlRoleDefinitions/${cosmosDataContributorRoleId}'
    principalId: api.identity.principalId
    scope: cosmos.id
  }
}

output apiUrl string = 'https://${api.properties.configuration.ingress.fqdn}'
output cosmosEndpoint string = cosmos.properties.documentEndpoint
