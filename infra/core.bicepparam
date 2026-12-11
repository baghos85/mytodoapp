using 'core.bicep'

// Read from the GitHub repo variable SQL_ADMIN_GROUP_OBJECT_ID by deploy.yml. Never hard-code it here.
param sqlAdminGroupObjectId = readEnvironmentVariable('SQL_ADMIN_GROUP_OBJECT_ID')

// GitHub secrets, set by deploy.yml. Never hard-code them here (ADR-032).
param claudeOrganizationName = readEnvironmentVariable('CLAUDE_ORGANIZATION_NAME')
param claudeCountryCode = readEnvironmentVariable('CLAUDE_COUNTRY_CODE')
param claudeIndustry = readEnvironmentVariable('CLAUDE_INDUSTRY')
