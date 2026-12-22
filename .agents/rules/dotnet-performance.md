# .NET Performance and Scalability: Database Use, Responses, Caching & Background Work

**Applies to:** every endpoint, service, query, and background workflow the AI agent creates, changes, or reviews.
**Target:** .NET 10, C# 14.
**Read when:** the task involves queries on large data, caching, large responses, background work, or scaling.

> Rule format, precedence, and conflict handling are defined at the top of `dotnet-architecture.md` and apply here.
> Data access rules are in `dotnet-data-access.md`, API rules in `dotnet-api-conventions.md`, security in `dotnet-security.md`, and async and code rules in `dotnet-coding-style.md`. This file adds the rules about speed and growth that those files do not cover.
> A feature spec says which data is cached and which work runs in the background. The project profile records anything that depends on how the app is hosted (for example the number of instances).

---

## 1. Performance Defaults

Rules in this file refer to these values. A project profile may override a value only with a stated reason.

| Setting | Default |
| :--- | :--- |
| Page size | Default **20**, maximum **100** (DATA-028) |
| Command timeout | **30 seconds** (DATA-029) |
| Response size | Under **1 MB**. Larger results are streamed or produced by a background export. |
| Slow request warning | **2 seconds** |
| Slow query warning | **500 milliseconds** |
| Cache expiry | Set for each cache entry by a named constant. Never unlimited. |
| Large data check | **100,000** rows for each list stored procedure |

---

## 2. Database Use

**PERF-001 [MUST NOT]** A database call (EF Core, Dapper, or a stored procedure) is made inside a loop. The data the loop needs is loaded first, in one query, with a join, a projection, or a stored procedure.

**PERF-002 [MUST]** Filtering, sorting, and paging happen in the database. Data is never loaded in full and then filtered, sorted, or paged in memory.

**PERF-003 [SHOULD]** A query that loads more than one collection with `Include` uses `AsSplitQuery()` or separate queries, so the result does not multiply.

**PERF-004 [MUST]** Indexes are chosen from the real query patterns, the existing indexes, the data volume, and execution plans where they help. An index is not created for every filter, join, or sort column. Composite indexes are considered for queries that filter or sort on several columns. Index changes go through EF Core migrations (DATA-016), with their cost to writes and storage considered. The agent states each new or changed index and the reason in its report.

**PERF-005 [SHOULD]** A bulk change that has no Domain rules to run uses set-based `ExecuteUpdateAsync` or `ExecuteDeleteAsync`, not a loop over loaded entities. These operations live in Infrastructure repositories and keep the Domain rules, authorization boundaries, tenant isolation, auditing, and concurrency checks the feature needs. They run immediately and bypass change tracking and automatic concurrency checks, so when concurrency protection is needed they use a concurrency condition and check the affected row count (DATA-031). They are not mixed with tracked changes in a way that leaves stale values. Several operations that must succeed together run inside `ExecuteInTransactionAsync` (DATA-020).

**PERF-006 [SHOULD]** Integration tests for a list read and a detail read check the number of database commands they run, so a hidden loop of queries (the N+1 problem) is caught.

---

## 3. Responses and Payloads

**PERF-007 [MUST]** A response is under the size in Performance Defaults. An export or a large download is streamed (`IAsyncEnumerable<T>` or a file stream) or produced by a background export (PERF-016). It is never built fully in memory first.

**PERF-008 [MUST NOT]** Request handling uses synchronous I/O (for example `File.ReadAllText` or a synchronous `Stream.Read`), or buffers a whole request or response body when a stream would work.

**PERF-009 [SHOULD]** Response compression is enabled in production only for suitable response types, after its benefit and security impact are considered. It is not applied to responses that contain passwords, tokens, OTPs, antiforgery tokens, or other secrets, or that mix sensitive data with user-controlled content, unless the mitigation is approved. Compression settings are coordinated across ASP.NET Core, web servers, proxies, and gateways, and content that is already compressed is not compressed again.

---

## 4. Caching

**PERF-010 [MUST]** Caching is added only for data that the feature spec names as read often and changed rarely. It is not added "just in case" (STYLE-026).

**PERF-011 [SHOULD]** New caching uses `HybridCache` or another approved cache, chosen to fit the feature's consistency needs and the deployment topology in the project profile. When several instances share cached data, a distributed cache is configured. `HybridCache` does not automatically invalidate in-memory entries on other instances, so cross-instance invalidation is designed explicitly. Cache technology and configuration stay in Infrastructure.

**PERF-012 [MUST]** Every cache entry has an expiry from a named constant. Cache keys are built in one central key class, and a key includes the user or tenant when the data differs by them.

**PERF-013 [MUST NOT]** Secrets, tokens, passwords, personal data, error results, or authorization decisions are cached, unless the spec explicitly approves it.

**PERF-014 [MUST]** The service that changes data removes the related cache entries only after the database transaction has committed, never before the commit and never inside a retryable transaction delegate (DATA-020, DATA-030). With several instances, invalidation covers both distributed and instance-local caches as the feature's consistency needs require. A failed invalidation is handled without reporting that an already committed change was rolled back. When invalidation must be reliable, a durable mechanism such as a transactional outbox is used.

**PERF-015 [MUST]** Responses that contain tokens or personal data are not cached by HTTP clients (`Cache-Control: no-store`, SEC-042). Public reference data may set `Cache-Control` with a `max-age` only when the spec says so.

---

## 5. Long-Running Work and Scalability

**PERF-016 [MUST]** Work that can take longer than the command timeout, or more than a few seconds, runs as background work through a managed background service, worker, or queue, not inside the request. Fire-and-forget tasks started from controllers or request-scoped services are not used for work that must continue after the request ends. Work that must survive restarts, deployments, or instance failures uses durable job storage or a persistent queue. Background workers create and dispose their own DI scope when they use scoped services, and they support cancellation, bounded concurrency, failure handling, and retry-safe execution. The endpoint returns `202 Accepted` with an operation id and a reference to an authorized status route, which is a `GET` route by id (API-014).

**PERF-017 [MUST]** The API is stateless. Nothing that must outlive a request is kept in process memory or on local disk, so instances can be added or removed. Caches are the exception, because they can be rebuilt. The default rate limiter keeps its counts in each instance, so a project that runs more than one instance records how that affects SEC-013 in its project profile.

**PERF-018 [SHOULD]** The API has liveness and readiness health endpoints (the readiness one checks the database). They return only a status, with no internal detail, and are listed in the API inventory (SEC-044).

**PERF-019 [MUST]** Outgoing HTTP calls use `IHttpClientFactory` clients with bounded timeouts, cancellation, and resilience suited to the dependency. The standard resilience handler is the default (SEC-035). Retries are limited to transient failures and to operations that are safe to repeat. An operation that can cause duplicate side effects is not retried automatically unless its idempotency is established. The retry count is bounded and uses backoff, a circuit breaker is used where it fits, and cancellation and permanent failures are not retried. Client registrations and resilience configuration stay in Infrastructure.

---

## 6. Measuring

**PERF-020 [MUST]** A performance change beyond these rules states the measured problem and the result in the agent's report (a query count, a time, or a benchmark). Code is not optimized on a guess.

**PERF-021 [SHOULD]** A request slower than the slow request warning, and a query slower than the slow query warning, are logged as `Warning` with the `traceId`. The thresholds come from named constants.

**PERF-022 [SHOULD]** Each list stored procedure is checked once against the large data set in Performance Defaults, and finishes within the command timeout.
