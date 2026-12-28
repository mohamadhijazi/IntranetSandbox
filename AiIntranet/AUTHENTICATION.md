# Authentication provider configuration

External providers are disabled by default. Enable only providers that are configured in the identity provider and store their client secrets in `ISecretProvider`; application configuration contains secret references only.

## Microsoft Entra ID

Set `Authentication:Microsoft:Enabled`, `TenantId`, `ClientId`, and `ClientSecretSecretRef`. The default authority is the tenant's HTTPS Entra v2 endpoint. Set `AutoProvision` to permit first-login account creation. `RequireVerifiedEmail` controls whether an asserted email can be used to link an existing local account.

## Google

Set `Authentication:Google:Enabled`, `ClientId`, and `ClientSecretSecretRef`. Google uses `https://accounts.google.com` as its OIDC authority. First-login provisioning is controlled by `AutoProvision`; email linking requires `email_verified`.

## Generic OIDC single sign-on

Add named entries under `Authentication:OpenIdConnect:Providers`. Each enabled entry needs `DisplayName`, HTTPS `Authority`, `ClientId`, and `ClientSecretSecretRef`. Optional values are `CallbackPath`, `AutoProvision`, `RequireVerifiedEmail`, `EmailClaim`, and `SubjectClaim`. The handler uses authorization code flow with PKCE.

Example configuration keys:

```text
Authentication__OpenIdConnect__Providers__Corporate__Enabled=true
Authentication__OpenIdConnect__Providers__Corporate__DisplayName=Corporate SSO
Authentication__OpenIdConnect__Providers__Corporate__Authority=https://identity.example.com
Authentication__OpenIdConnect__Providers__Corporate__ClientId=intranet
Authentication__OpenIdConnect__Providers__Corporate__ClientSecretSecretRef=auth/corporate/client-secret
Authentication__OpenIdConnect__Providers__Corporate__AutoProvision=true
```

## LDAP and Active Directory

Set `Authentication:Ldap:Enabled`, `Host`, `TlsMode`, `UserDnTemplate`, and `AutoProvision`. `TlsMode` must be `Ldaps` (port 636) or `StartTls` (typically port 389); clear-text LDAP binds are rejected. The template must contain `{0}` and the submitted username is restricted to safe DN characters before substitution.

## SAML 2.0

Set `Authentication:Saml:Enabled`, `ServiceProviderEntityId`, `IdentityProviderEntityId`, and HTTPS `MetadataLocation`. The IdP metadata supplies its signing keys. Set `AutoProvision` to permit first-login account creation and `TrustEmailClaim` only when the configured IdP is trusted to assert email ownership.

All identity provider callbacks map the provider subject to a stable external-login record on the intranet user. Newly provisioned users receive no administrative roles. Disabled users are rejected by the normal cookie validation path.
