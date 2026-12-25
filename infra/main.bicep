targetScope = 'resourceGroup'

@minLength(3)
@maxLength(12)
param name string = 'seatlock'

param location string = resourceGroup().location

@description('Public image, no registry credentials.')
param apiImage string

param migratorImage string

@description('Entra user or group that becomes SQL admin and runs grant-access.sql.')
param sqlAdminLogin string

param sqlAdminObjectId string

@allowed(['User', 'Group'])
param sqlAdminPrincipalType string = 'User'

@description('Your IP, to run grant-access.sql from your machine.')
param adminIpAddress string = ''

@description('One per subscription. Pauses instead of billing when used up.')
param useSqlFreeOffer bool = true

var databaseName = 'seatlock'

resource logs 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: 'log-${name}'
  location: location
  properties: {
    sku: { name: 'PerGB2018' }
    retentionInDays: 30
  }
}

resource environment 'Microsoft.App/managedEnvironments@2024-03-01' = {
  name: 'cae-${name}'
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

// Separate identities so the API can't change the schema.
resource apiIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'id-${name}-api'
  location: location
}

resource migratorIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'id-${name}-migrator'
  location: location
}

resource sqlServer 'Microsoft.Sql/servers@2023-08-01-preview' = {
  name: 'sql-${name}-${uniqueString(resourceGroup().id)}'
  location: location
  properties: {
    minimalTlsVersion: '1.2'
    publicNetworkAccess: 'Enabled'
    administrators: {
      administratorType: 'ActiveDirectory'
      azureADOnlyAuthentication: true
      login: sqlAdminLogin
      sid: sqlAdminObjectId
      principalType: sqlAdminPrincipalType
      tenantId: subscription().tenantId
    }
  }
}

// 0.0.0.0 means "Azure services". Broad, but login is Entra-only.
resource allowAzureServices 'Microsoft.Sql/servers/firewallRules@2023-08-01-preview' = {
  parent: sqlServer
  name: 'AllowAllWindowsAzureIps'
  properties: {
    startIpAddress: '0.0.0.0'
    endIpAddress: '0.0.0.0'
  }
}

resource allowAdmin 'Microsoft.Sql/servers/firewallRules@2023-08-01-preview' = if (!empty(adminIpAddress)) {
  parent: sqlServer
  name: 'admin'
  properties: {
    startIpAddress: adminIpAddress
    endIpAddress: adminIpAddress
  }
}

resource database 'Microsoft.Sql/servers/databases@2023-08-01-preview' = {
  parent: sqlServer
  name: databaseName
  location: location
  sku: {
    name: 'GP_S_Gen5'
    tier: 'GeneralPurpose'
    family: 'Gen5'
    capacity: 1
  }
  properties: {
    autoPauseDelay: 60
    minCapacity: json('0.5')
    useFreeLimit: useSqlFreeOffer
    freeLimitExhaustionBehavior: useSqlFreeOffer ? 'AutoPause' : null
  }
}

resource serviceBus 'Microsoft.ServiceBus/namespaces@2024-01-01' = {
  name: 'sb-${name}-${uniqueString(resourceGroup().id)}'
  location: location
  sku: {
    name: 'Basic'
    tier: 'Basic'
  }
  properties: {
    disableLocalAuth: true
    minimumTlsVersion: '1.2'
  }
}

// The name is also in HoldExpiryQueue.cs.
resource holdExpiryQueue 'Microsoft.ServiceBus/namespaces/queues@2024-01-01' = {
  parent: serviceBus
  name: 'hold-expiry'
  properties: {
    lockDuration: 'PT1M'
    maxDeliveryCount: 10
  }
}

// Owner instead of Sender + Receiver: the scale rule reads the queue length, which needs manage rights.
var serviceBusDataOwner = subscriptionResourceId(
  'Microsoft.Authorization/roleDefinitions',
  '090c5cfd-751d-490a-894a-3ce6f1109419'
)

resource apiOwnsQueue 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: holdExpiryQueue
  name: guid(holdExpiryQueue.id, apiIdentity.id, serviceBusDataOwner)
  properties: {
    roleDefinitionId: serviceBusDataOwner
    principalId: apiIdentity.properties.principalId
    principalType: 'ServicePrincipal'
  }
}

func connectionString(server string, identityClientId string) string =>
  'Server=tcp:${server},1433;Database=seatlock;Authentication=Active Directory Managed Identity;User Id=${identityClientId};Encrypt=True'

resource api 'Microsoft.App/containerApps@2025-01-01' = {
  name: 'ca-${name}-api'
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: { '${apiIdentity.id}': {} }
  }
  properties: {
    environmentId: environment.id
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: {
        external: true
        targetPort: 8080
        transport: 'auto'
        allowInsecure: false
      }
    }
    template: {
      containers: [
        {
          name: 'api'
          image: apiImage
          resources: {
            cpu: json('0.25')
            memory: '0.5Gi'
          }
          env: [
            {
              name: 'ConnectionStrings__Seatlock'
              value: connectionString(sqlServer.properties.fullyQualifiedDomainName, apiIdentity.properties.clientId)
            }
            {
              name: 'ServiceBus__fullyQualifiedNamespace'
              value: '${serviceBus.name}.servicebus.windows.net'
            }
            {
              name: 'ServiceBus__credential'
              value: 'managedidentity'
            }
            {
              name: 'ServiceBus__clientId'
              value: apiIdentity.properties.clientId
            }
          ]
          probes: [
            {
              type: 'Liveness'
              httpGet: { path: '/health/live', port: 8080 }
              periodSeconds: 10
              failureThreshold: 3
            }
            {
              type: 'Readiness'
              httpGet: { path: '/health/ready', port: 8080 }
              periodSeconds: 5
              failureThreshold: 3
            }
          ]
        }
      ]
      scale: {
        minReplicas: 0
        maxReplicas: 3
        rules: [
          // Adding any rule drops the default HTTP one.
          {
            name: 'http'
            http: {
              metadata: { concurrentRequests: '10' }
            }
          }
          // Wakes the API from zero when a hold has expired.
          {
            name: 'hold-expiry'
            custom: {
              type: 'azure-servicebus'
              identity: apiIdentity.id
              metadata: {
                namespace: serviceBus.name
                queueName: holdExpiryQueue.name
                messageCount: '50'
              }
            }
          }
        ]
      }
    }
  }
}

// No job-level retries: EF already retries transient errors.
resource migrator 'Microsoft.App/jobs@2024-03-01' = {
  name: 'caj-${name}-migrate'
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: { '${migratorIdentity.id}': {} }
  }
  properties: {
    environmentId: environment.id
    configuration: {
      triggerType: 'Manual'
      replicaTimeout: 600
      replicaRetryLimit: 0
      manualTriggerConfig: {
        parallelism: 1
        replicaCompletionCount: 1
      }
    }
    template: {
      containers: [
        {
          name: 'migrate'
          image: migratorImage
          resources: {
            cpu: json('0.25')
            memory: '0.5Gi'
          }
          env: [
            {
              name: 'ConnectionStrings__Seatlock'
              value: connectionString(sqlServer.properties.fullyQualifiedDomainName, migratorIdentity.properties.clientId)
            }
          ]
        }
      ]
    }
  }
}

output apiUrl string = 'https://${api.properties.configuration.ingress.fqdn}'
output serviceBus string = serviceBus.name
output sqlServer string = sqlServer.properties.fullyQualifiedDomainName
output database string = database.name
output apiIdentityName string = apiIdentity.name
output migratorIdentityName string = migratorIdentity.name
output migratorJobName string = migrator.name
