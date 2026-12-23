# MyCompany — Project Profile & Approved Defaults

- **Solution**: `MyCompany`
- **Target Framework**: `.NET 10` (`net10.0`), `C# 14`
- **Architecture**: Clean Architecture (`Domain`, `Application`, `Infrastructure`, `Api`) with controller-based APIs, EF Core + SQL Server (schema/migrations/writes) and Dapper (targeted queries/atomic updates).
- **Database**: SQL Server (local development & integration tests via `(localdb)\MSSQLLocalDB`).

## Approved Authentication & Security Configuration (AUTH-001)

| Setting | Approved Value | Notes |
|---|---|---|
| User ID type | `Guid` | Primary key for `Users`, `AuthSessions`, `RefreshTokens`, `AuthAuditLogs` |
| Identifier policy | Username `3–50` chars (`[A-Za-z0-9_.-]`), case-insensitive; Email conventional ASCII `<= 254` chars | `@` classifies as email candidate; leading/trailing whitespace trimmed before validation; uniqueness enforced on `NormalizedUsername` and `NormalizedEmail` |
| Password policy (login) | Nonempty, `<= 128` Unicode code points | Preserved verbatim (no trim/normalize/truncate); no minimum creation complexity enforced at login |
| Password hashing | PBKDF2-HMAC-SHA256 (`KeyDerivation.Pbkdf2`, 310,000 iterations, 128-bit salt, 256-bit subkey; versioned format `v1$...`) | Supports full Unicode passwords without 72-byte truncation; constant-time comparison (`CryptographicOperations.FixedTimeEquals`) and dummy hash verification for timing resistance |
| Access JWT lifetime | `15 minutes` (capped by remaining session `MaxExpiresAtUtc`) | `HS256` (`ValidAlgorithms = [HS256]`), `ClockSkew = TimeSpan.Zero`, claims: `sub`, `sid`, `jti`, `sv` (security version), `iss`, `aud`, `iat`, `nbf`, `exp` |
| Standard max session | `8 hours` (`rememberMe = false` or omitted) | Non-persistent access and refresh cookies |
| Remember Me max session | `30 days` (`rememberMe = true`) | Non-persistent access cookie; persistent refresh cookie (`Expires` capped at session `MaxExpiresAtUtc`) |
| Remember Me default | `false` | Must be boolean if provided (`null`, string, number rejected with `400`) |
| Lockout policy | `5` failed attempts within `15-minute` sliding observation window → `15-minute` lockout | Shared counter across username & email; atomic SQL update; lockout does not extend during lock; resets on window expiry or successful login |
| Refresh rotation | Single-use opaque CSPRNG token (32 bytes); SHA-256 verifier persisted | Atomic consumption; strict reuse detection revokes the entire session family and all its refresh tokens; invalid/expired/revoked refresh returns `401` and clears cookies |
| Server-side revocation | Checked on refresh and on authenticated API requests (`OnTokenValidated`) | Rejects revoked sessions, disabled/deleted accounts, and mismatched `SecurityVersion` |
| Cookies | `HttpOnly = true`, `Secure = true`, `SameSite = Strict`; access cookie `Path = "/"`, refresh cookie `Path = "/api/v1/auth"` | Cookie names: `MyCompany.AccessToken`, `MyCompany.RefreshToken`; `Cache-Control: no-store` on auth responses |
| CSRF & Strict CORS | Mandatory non-empty `X-CSRF-Protection` header + allowlisted `Origin` or `Referer` (`Cors:AllowedOrigins`) on `/api/v1/auth/refresh` | Missing/invalid CSRF or `"null"`/disallowed origin returns `403` on `/refresh`. **Approved Exception (Issue #68)**: `POST /api/v1/auth/login` does not require `X-CSRF-Protection` or `Origin`/`Referer` headers so API/Swagger clients can log in directly with `identifier`, `password`, and `rememberMe` |
| Rate limiting | Partitioned fixed-window rate limiter by client IP on `/api/v1/auth/login` and `/api/v1/auth/refresh` | Configurable limits; returns `429` with `Retry-After` header |
| Request limits & media | Max request body `16,384` bytes (`413`), `application/json` required for `/login` (`415`) | API envelope: `{ "message": "...", "data": ... }` / `{ "message": "Validation failed.", "errors": { ... } }` |
| Base path | `/api/v1/auth` | `POST /api/v1/auth/login`, `POST /api/v1/auth/refresh`; OpenAPI at `/openapi/v1.json` |
