# Local administrator bootstrap

The first administrator is created only when both `AdminBootstrap:Email` and `AdminBootstrap:Password` are supplied in the Development configuration. No default password is committed and public registration is not available.

Use Visual Studio User Secrets for the Store project, or equivalent protected Development configuration. The password must satisfy the Identity policy: at least 12 characters and a non-alphanumeric character.

On startup, the application creates the `Administrator` role and the configured user only when that email does not already exist. Existing users are never overwritten. Remove or rotate the bootstrap secret after the first administrator has been created.

Role creation and assignment are checked. If bootstrap reports that an existing
account has no Administrator role, stop and inspect the account through an
authorized maintenance process. Do not edit password hashes or automatically
promote existing users. Remove bootstrap configuration after successful creation.
