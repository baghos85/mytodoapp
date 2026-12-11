@description('Foundry account name (globally unique; also the endpoint subdomain).')
param name string

@description('Azure region of the Foundry resource (Sweden Central, ADR-032).')
param location string

@description('Tags for every resource.')
param tags object

@description('API identity (name, same resource group) that may call the model.')
param apiIdentityName string

@description('Model deployment name; the API sends it as the model (Assistant:Model).')
param deploymentName string

@description('Organization name for the Marketplace terms (GitHub secret).')
@secure()
param organizationName string

@description('Two-letter country code for the Marketplace terms (GitHub secret).')
@secure()
@minLength(2)
@maxLength(2)
param countryCode string

@description('Industry for the Marketplace terms, lowercase (GitHub secret).')
@secure()
@allowed([
  'technology'
  'finance'
  'healthcare'
  'education'
  'retail'
  'manufacturing'
  'government'
  'media'
  'other'
])
param industry string

@description('Deployment capacity (counts against the subscription quota).')
param capacity int

// Built-in role "Cognitive Services User": call the model, nothing else to manage (ADR-033).
var cognitiveServicesUserRoleId = subscriptionResourceId(
  'Microsoft.Authorization/roleDefinitions',
  'a97b65f3-24c7-4388-baec-2e87135dc908'
)

resource account 'Microsoft.CognitiveServices/accounts@2025-10-01-preview' = {
  name: name
  location: location
  tags: tags
  kind: 'AIServices'
  sku: {
    name: 'S0'
  }
  properties: {
    customSubDomainName: name
    publicNetworkAccess: 'Enabled'
    // No API keys: only Entra tokens (the API's managed identity) are accepted (ADR-032).
    disableLocalAuth: true
  }
}

resource claude 'Microsoft.CognitiveServices/accounts/deployments@2025-10-01-preview' = {
  parent: account
  name: deploymentName
  sku: {
    name: 'GlobalStandard'
    capacity: capacity
  }
  properties: {
    model: {
      format: 'Anthropic'
      name: 'claude-haiku-5-5'
      version: '2'
    }
    // Bicep's type definitions don't list modelProviderData yet; Azure requires it for Claude (Marketplace terms).
    #disable-next-line BCP037
    modelProviderData: {
      organizationName: organizationName
      countryCode: countryCode
      industry: industry
    }
    versionUpgradeOption: 'NoAutoUpgrade'
  }
}

resource apiIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' existing = {
  name: apiIdentityName
}

resource apiCanCallModel 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(account.id, apiIdentity.id, cognitiveServicesUserRoleId)
  scope: account
  properties: {
    roleDefinitionId: cognitiveServicesUserRoleId
    principalId: apiIdentity.properties.principalId
    principalType: 'ServicePrincipal'
  }
}

output name string = account.name
