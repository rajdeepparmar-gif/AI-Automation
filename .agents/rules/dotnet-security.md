# .NET API Security: OWASP API Security Top 10 (2023)

**Applies to:** every endpoint, background workflow, integration, and configuration the AI agent creates, changes, or reviews.
**Target:** .NET 10, C# 14.
**Read when:** every task (always read).

> Rule format, precedence, and conflict handling are defined at the top of `dotnet-architecture.md` and apply here.
> This file sets the project-wide security rules. Which authentication method a project uses, and any approved override of a default below, is recorded in that project's profile. Rules for one page or module belong in its feature spec.
> The OWASP API Security Top 10 is a risk-awareness baseline, not an exhaustive list. Use official OWASP guidance and the application's threat model when more controls are needed.
> Official reference: https://owasp.org/www-project-api-security/

---

## 1. Security Defaults

Rules in this file refer to these values. A project profile may override a value only with a stated reason.

| Setting | Default |
| :--- | :--- |
| Password hashing | PBKDF2 through the ASP.NET Core `PasswordHasher`, iteration count at the current OWASP minimum, verified when the hasher is set up. Argon2id with a vetted library is an allowed alternative. Always behind `IPasswordHasher`. |
| Password length | Minimum **12**, maximum **128** characters. No composition rules. |
| Access token (JWT bearer) | **15 minutes**, HS256, signing key of at least 256 bits from a secret store. RS256 when several services validate the token. |
| Refresh token | **7 days**, single use with rotation, stored hashed |
| Clock skew | 1 minute at most |
| Lockout | **5** failed attempts, locked for **15 minutes** |
| Rate limit policy `auth` | 10 requests per minute per IP |
| Rate limit policy `refresh` | 20 requests per minute per IP |
| Rate limit policy `sensitive-action` | 3 requests per 15 minutes per IP |
| Rate limit policy `default` | 100 requests per minute per client (user when authenticated, otherwise IP) |
| Message cooldown | **60 seconds** between messages to the same recipient (email, SMS, OTP, recovery), unless the feature spec sets another value |
| One-time token (reset, activation) | At least 256 bits of randomness, stored hashed, single use. Lifetime set by the feature spec, never more than **60 minutes**. |
| OTP | Cryptographically generated, single use, short-lived (at most **10 minutes**), with a bounded number of verification attempts and protected storage as SEC-017 says. |
| Request body limit | **1 MB**. A spec may raise it for an endpoint that needs uploads. |
| Page size | Default **20**, maximum **100** (same as DATA-028) |

---

## 2. Authentication (API2)

### Passwords

**SEC-001 [MUST]** Passwords are hashed only through `IPasswordHasher`, which is defined in Application and implemented in Infrastructure. The algorithm and settings come from Security Defaults.
**[MUST NOT]** Custom cryptography, reversible encryption, or fast hashes (MD5, SHA-1, SHA-256 on their own) are used for passwords.

**SEC-002 [MUST]** After a successful credential check, if the hasher reports that the stored hash uses outdated settings, the password is hashed again and saved in the same Unit of Work save.

**SEC-003 [MUST]** The password policy in Security Defaults is checked by a validator in Application on every flow that sets a password (change, reset, registration). A credential check (sign-in) does not apply it.

**SEC-004 [MUST NOT]** Passwords and password hashes appear in response DTOs. Passwords, tokens, and other credentials appear in logs, telemetry, or exception details. Credentials are accepted only through designated request contracts or approved authentication mechanisms. Access and refresh tokens are delivered only through the authorized authentication response or secure cookies, as the project profile says. Reset and activation tokens are delivered only through approved recovery or activation flows.
*Check:* a code search finds no `Password` or `PasswordHash` property on any response DTO, and token delivery follows the project profile.

### JWT bearer authentication

These rules apply when the project profile says the project uses JWT bearer authentication.

**SEC-005 [MUST]** Authentication uses the built-in ASP.NET Core JWT bearer handler (`AddJwtBearer`). It validates the signature, issuer, audience, and lifetime, with the clock skew from Security Defaults. The signing algorithm is fixed in configuration and never read from the token header.
**[MUST NOT]** Custom token formats or hand-written token validation are used.

**SEC-006 [MUST]** Access tokens contain the registered JWT claims needed for validation (issuer, audience, expiration, subject) and only the minimum extra claims needed for authorization, such as a token id, roles, or a tenant id. Personal data and secrets are not included.

**SEC-007 [MUST]** A refresh token is a random opaque value (at least 256 bits from `RandomNumberGenerator`), not a JWT. It is stored only as a hash, uses the lifetime from Security Defaults, and works once. Consuming the old token and saving its replacement happen atomically through the Unit of Work with concurrency control (DATA-019, DATA-020, DATA-031), so only one request can consume a given token, and the replacement is not returned before the transaction commits.

**SEC-008 [MUST]** If a refresh token that was already used is presented again, all refresh tokens of that user are revoked, or only the affected token family or session when the project profile's security policy says so. Consumed token records are kept for the replay-detection window, and concurrent refresh requests cannot bypass single-use enforcement or replay detection.

**SEC-009 [MUST]** Logout, password change, and password reset revoke all refresh tokens of that user. Access tokens already issued stay valid until they expire. This is accepted.

**SEC-010 [MUST NOT]** Access and refresh tokens appear in URLs, query strings, or logs. Reset and activation tokens appear in a URL only in the controlled HTTPS link that an approved flow requires, and such flows prevent leakage through logs, telemetry, analytics, referrer headers, and third-party resources.

### Protecting credential checks

These rules apply to every endpoint that checks credentials or starts account recovery.

**SEC-011 [MUST]** After the lockout limit of consecutive failed credential checks, the account is locked for the lockout time in Security Defaults. The failure counter and lock time are stored on the user record and updated atomically and safely under concurrency, within the Unit of Work of the attempt, so concurrent requests cannot lose, overwrite, or wrongly reset the count. A successful check resets the counter. A locked account receives no credentials until the lock expires or an authorized unlock succeeds. The generic failure behavior in SEC-012 is kept.

**SEC-012 [MUST]** A failed credential check always looks the same to the caller: the same status (`401`), the same message, and similar response time. This applies to an unknown user, a wrong password, a locked account, and a disabled account. When the user is not found, the service still verifies the password against a dummy hash. Account recovery responses are also identical whether or not the account exists.

**SEC-013 [MUST]** Rate limits use the built-in ASP.NET Core rate limiter with the named policies in Security Defaults. Every endpoint belongs to a policy (`default` when no other is assigned). Credential checks use `auth`, token refresh uses `refresh`, and account recovery and password changes use `sensitive-action`. A request over the limit gets `429 Too Many Requests` with a `Retry-After` header.

**SEC-014 [MUST]** The client IP used for rate limiting comes from forwarded headers only when they come from configured trusted proxies.

**SEC-015 [MUST]** Failed credential checks, lockouts, and rate limit hits are logged as security events with the time, the IP, and the user id (when known). The submitted password and tokens are never logged.

### Other authentication rules

**SEC-016 [MUST]** When the project uses cookie authentication, or carries JWT access or refresh tokens in cookies, the cookies are HttpOnly, Secure, and have an explicit SameSite setting, with domain, path, expiration, issuance, replacement, and deletion configured explicitly. Cookie scope and lifetime do not go beyond what the application and the credential need. Every browser-facing state-changing request (including login, logout, and refresh) is protected against CSRF whenever browsers attach cookies automatically, using centralized Origin/Referer allowlist validation (current request origin and configured trusted CORS origins, rejecting "null" and unlisted origins) plus a mandatory non-empty X-CSRF-Protection custom header (or ASP.NET Core IAntiforgery when specified in the project profile). SameSite and client-side checks alone never replace server-side CSRF validation.

**SEC-017 [MUST]** Password reset and activation tokens follow Security Defaults and are stored only as hashes. OTPs are generated cryptographically, expire promptly, and have a bounded number of verification attempts. A stored low-entropy OTP is protected against offline guessing with a keyed hash and a protected server-side secret, or an equivalent approved mechanism. All one-time credentials are bound to their account and purpose. Consuming one is atomic and single use, and issuing a replacement invalidates earlier ones for the same purpose.

**SEC-018 [MUST]** Privileged administrative access requires multi-factor authentication by default, unless a documented, reviewed security policy in the project profile approves an exception. Other sensitive access uses multi-factor authentication when the project's risk model requires it. Required multi-factor authentication is never bypassed.

**SEC-019 [MUST]** Established ASP.NET Core authentication handlers or a trusted identity provider are used. Application-specific security mechanisms use vetted cryptographic APIs and established protocols, and are justified and reviewed in the project profile. Custom cryptographic algorithms and hand-written JWT validation are never implemented, and no application-specific mechanism overrides SEC-001, SEC-005, or SEC-050.

---

## 3. Authorization (API1, API3, API5)

**SEC-020 [MUST]** Every endpoint declares its access: an authorization policy, or an explicit `[AllowAnonymous]`. The fallback authorization policy denies an endpoint that has neither, and verification rejects unclassified endpoints before deployment.
*Check:* endpoint tests verify explicit access metadata for every endpoint and confirm that an unclassified endpoint denies even authenticated callers.

**SEC-021 [MUST]** Every operation on a resource identified by client-supplied data verifies that the caller may perform that action on that specific object (owner, tenant, role). The check is made in the Application service, where it cannot be bypassed by another endpoint. An object ID is never trusted because it is hard to guess.

**SEC-022 [MUST]** When a resource is missing or the caller is not allowed to see it, the response is the same (`404 Not Found`), so callers cannot discover which objects exist. A function the caller may not use at all (for example an admin endpoint) returns `403 Forbidden`.

**SEC-023 [MUST]** The caller's identity (user id, tenant id, roles) comes from the validated token or session, never from the request body, query string, or headers chosen by the client.

**SEC-024 [MUST NOT]** Request DTOs accept client-controlled values for roles, permissions, ownership, tenant ids, approval status, prices, or security flags, unless the spec explicitly authorizes and validates that field. Request DTOs hold only the fields the caller may set.

**SEC-025 [MUST]** Response DTOs return only the fields the caller and the use case need. Secrets, internal fields, and personal data are excluded unless there is a documented need and authorization. When different callers may see or change different fields of the same object, property-level authorization is applied.

**SEC-026 [MUST]** Read queries select only the needed fields: EF Core uses `AsNoTracking()` and `Select` into the DTO, and Dapper procedures return only the needed columns.

**SEC-027 [MUST]** Authorization is enforced on the server with policies, roles, claims, or resource-based checks, with least privilege. Hiding a route or button in the front end is never the control. Administrative operations use their own policies, and every HTTP method on a route is covered.

**SEC-028 [MUST]** Each protected endpoint has tests for authorized access, unauthenticated access (`401`), and denied access (`403`, or `404` for concealed records as SEC-022 says). Tests for resources confirm that unauthorized callers cannot discover concealed objects.

---

## 4. Resource Consumption and Business Flows (API4, API6)

**SEC-029 [MUST]** Request body size uses the limit in Security Defaults. List endpoints use bounded paging (DATA-027, DATA-028). No endpoint returns an unbounded collection.

**SEC-030 [MUST]** Database, HTTP, and other I/O calls have timeouts, and the `CancellationToken` is passed to every call. Concurrency and in-memory buffering are bounded.

**SEC-031 [MUST]** Expensive or paid operations (SMS, email, biometric checks, external API calls) are limited per user and per IP. Messages sent to the same recipient (email, SMS, OTP, recovery) respect the cooldown in Security Defaults. Where a repeated request would cause a duplicate side effect, the request carries an idempotency id in the JSON body (API-017), and a repeat with the same id is ignored.

**SEC-032 [MUST]** The feature spec identifies sensitive business flows (registrations, recovery, OTP requests, payments, messaging, allocation of limited items). Each such flow has abuse controls beyond the general rate limit, such as a cooldown, a quota, or duplicate detection. The server enforces the workflow order and never trusts a status or step sent by the client.

---

## 5. Server-Side Request Forgery and External APIs (API7, API10)

**SEC-033 [MUST]** User-controlled URLs, hostnames, redirects, and webhook targets are untrusted. Destinations and schemes are allow-listed. Unexpected schemes, credentials in URLs, and destinations the feature does not need are rejected. Every destination, including each redirect, is validated before connecting. DNS resolution and the actual connection destination are controlled to prevent DNS rebinding and access to loopback, private, link-local, multicast, and cloud metadata addresses. Approved internal integrations use separately configured trusted destinations and network controls, and untrusted input never bypasses these restrictions. Untrusted input is never passed straight to an HTTP client or file handler. Each project lists its allowed hosts in the project profile.

**SEC-034 [MUST NOT]** TLS certificate validation is disabled.

**SEC-035 [MUST]** Responses from third-party APIs and webhooks are untrusted. Schema, types, lengths, ranges, and business invariants are validated before use. Calls have timeouts and response size limits. Retries are limited to transient failures and to operations that are safe to repeat (idempotent operations, or provider idempotency keys), use backoff and a maximum count, and come with a circuit breaker for repeated failures. Provider error details and secrets are never forwarded to API clients.

**SEC-036 [MUST]** Integration credentials are least-privilege and kept in the secret store. External values are handled safely before they reach SQL parameters, HTML, file paths, logs, or other interpreters.

---

## 6. Configuration and Inventory (API8, API9)

**SEC-037 [MUST]** Production exposes no developer exception pages, stack traces, debug endpoints, sample routes, or detailed internal errors. The Swagger UI and OpenAPI document are available only in Development, unless the project profile says otherwise and the endpoints require authentication.

**SEC-038 [MUST]** Unhandled exceptions are processed by one global exception handler that returns a safe `ProblemDetails` body. Framework-generated errors (validation, authentication, authorization, and rate limiting) follow the same safe error contract while keeping their status codes and protocol headers. `ConcurrencyConflictException` maps to `409` (DATA-031). Diagnostic details are logged on the server and never returned to clients.

**SEC-039 [MUST]** Production uses HTTPS only, with HTTPS redirection and HSTS.

**SEC-040 [MUST]** CORS lists explicit trusted origins, methods, and headers. A wildcard origin is never combined with credentials. CORS is never treated as authorization.

**SEC-041 [MUST NOT]** Secrets, connection strings with passwords, and signing keys are in source code or committed configuration files. Development uses user secrets. Other environments use a secret store or protected deployment configuration. An exposed secret is rotated.
*Check:* a secret scan of the repository finds no keys, passwords, or tokens.

**SEC-042 [MUST]** Responses set `X-Content-Type-Options: nosniff`, and responses that contain tokens or personal data set `Cache-Control: no-store`. Accepted request content types are validated, and unexpected methods and malformed requests are handled safely.

**SEC-043 [MUST]** Default accounts and passwords, sample credentials, unused services, unused HTTP methods, and verbose server banners are removed or disabled.

**SEC-044 [MUST]** The API inventory (hosts, routes, versions, authentication requirements, owners, external integrations) matches the deployed behavior. The inventory is the OpenAPI document, which matches the endpoints (API-028), plus the project profile, which lists hosts and external integrations. Deprecated endpoints are documented with a removal plan. Debug, undocumented, and obsolete endpoints are not exposed. Test and staging environments never use production data or weaker controls.

---

## 7. Cross-Cutting Controls

**SEC-045 [MUST]** Untrusted input is validated at the boundary with explicit types, length and range limits, and allow-lists where possible. Validation does not replace parameterized queries or output encoding.

**SEC-046 [MUST]** Untrusted data is never concatenated into SQL, shell commands, LDAP queries, file paths, or other interpreter input. Data access follows `dotnet-data-access.md` (no inline SQL, stored procedures with parameters, LINQ for EF Core). Dynamic identifiers, such as a sort column, come from a strict allow-list.

**SEC-047 [MUST]** Output is encoded for its context, with safe serializers and explicit content types. HTML is sanitized only where HTML is intentionally supported.

**SEC-048 [MUST]** Sensitive data is minimized in collection, processing, transmission, and retention. Secrets and unnecessary personal data are never placed in responses, URLs, exceptions, telemetry, or logs, except for the explicitly authorized credential delivery that SEC-004 and SEC-010 define.

**SEC-049 [MUST]** Security events (authentication failures, authorization denials, abuse controls, privileged actions) are logged without passwords, tokens, OTPs, or secrets, and logs are protected from unauthorized access and tampering.

**SEC-050 [MUST]** Cryptography uses vetted platform APIs and current protocols. Algorithms are never invented and secrets are never hardcoded.

**SEC-051 [MUST]** Where files are uploaded or downloaded, the feature enforces allow-listed file types, size limits, generated file names, isolated storage, and an authorization check on access. Client-provided paths and MIME types are not trusted.

**SEC-052 [MUST]** Supported .NET runtimes and patched NuGet packages are used. Package sources and known vulnerabilities are reviewed.
*Check:* `dotnet list package --vulnerable --include-transitive` reports no high or critical findings.

**SEC-053 [MUST]** Defaults deny access, use least privilege, and fail safely. A security control is never weakened because a spec asks for it. The agent raises the conflict instead (see Conflict Handling in `dotnet-architecture.md`).

---

## 8. Per-Endpoint Checklist

The agent confirms each item before it reports an endpoint as done, and lists any item it could not meet.

- Access declared: a policy or an explicit `[AllowAnonymous]` (SEC-020)
- Object-level check in the service for any resource id (SEC-021, SEC-022)
- Identity taken from the token, not the request (SEC-023)
- Request DTO has only allowed fields, with a validator and length limits (SEC-024, SEC-045)
- Response DTO has only needed fields (SEC-025)
- Rate limit policy assigned (SEC-013)
- Paging bounded for lists (SEC-029)
- No inline SQL, parameters only (SEC-046)
- Unhandled exceptions go through the global handler, and framework errors use the safe error contract (SEC-038)
- No credential leakage in logs or responses; authorized credential delivery follows SEC-004, SEC-010, and SEC-048
- Tests for allowed, unauthenticated (`401`), and denied (`403` or concealed `404`) calls (SEC-028)
- OpenAPI document shows the authentication requirement and the possible responses (SEC-044)

---

## 9. Verification

- Do not claim an endpoint is OWASP-compliant because a checklist exists. Inspect the actual implementation, configuration, dependencies, and data flows.
- For each applicable category, name the code or configuration evidence, the gaps, and the fixes. If a control does not apply, say why instead of skipping it.
- Prefer automated checks where they fit (static analysis, dependency scanning, architecture tests, API tests, authorized dynamic testing). Automated tools support threat modeling and manual review but do not replace them.
- This file covers the OWASP API Security Top 10 (2023) plus cross-cutting controls. Consult other OWASP cheat sheets and standards that fit the technology and threat model.
