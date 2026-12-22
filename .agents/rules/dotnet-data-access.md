# .NET Data Access: EF Core, Dapper, Stored Procedures & Unit of Work

**Applies to:** every file the AI agent creates, changes, or reviews that reads or writes data.
**Target:** .NET 10, C# 14.
**Read when:** the task reads or writes data, or touches repositories, queries, transactions, or stored procedures.

> Rule format, precedence, and conflict handling are defined at the top of `dotnet-architecture.md` and apply here.
> Where each class lives (project and folder) is defined in `dotnet-architecture.md` sections 4 and 5. This file defines how data access behaves.
> Security controls are defined in `dotnet-security.md`.
> Database design (naming, keys, types, stored procedure standards) is defined in `dotnet-database.md`.

---

## 1. Roles and Decision Rule

- **EF Core** handles all writes (insert, update, delete) and all simple queries.
- **Dapper** handles complex and lengthy queries by calling stored procedures. ADO.NET is the read-only fallback where Dapper cannot do the job.
- All of them use the same connection string.

**DATA-001 [MUST]** All inserts, updates, and deletes go through EF Core and the Unit of Work.

**DATA-002 [MUST NOT]** Dapper, ADO.NET, or the stored procedures they call change data. Procedures used for reading are `SELECT`-only. Temp tables and table variables are allowed.
*Check:* a script scan of `StoredProcedures/*.sql` flags `INSERT`, `UPDATE`, `DELETE`, `MERGE`, `TRUNCATE`. Each hit is reviewed.

**DATA-003 [MUST]** Simple queries use the generic EF Core repository methods (for example `GetByIdAsync`, or a single-record lookup with a filter). Data loaded to change it is tracked. Data that is only returned uses `AsNoTracking()` and projects to an Application DTO with `Select`.

**DATA-004 [MUST]** Complex read-only queries (DATA-007) call a stored procedure through a Dapper read repository (`CommandType.StoredProcedure`) and return Application DTOs. A query that is needed to run or validate a write always uses EF Core, however complex it is (DATA-005, DATA-022).

**DATA-005 [MUST NOT]** A write operation uses Dapper or ADO.NET to make a business decision. It loads what it needs through EF Core, because a Dapper query on another connection cannot see unsaved changes.

**DATA-006 [MUST]** EF Core, Dapper, and ADO.NET all use the same connection string key (`ConnectionStrings:Default`). No second connection string is added.

**DATA-007 [MUST]** The agent decides whether a query is simple or complex, without asking, using the checklist below. It states its choice and the reason in its reply.

**DATA-008 [MUST]** ADO.NET (`DbCommand`, `DbDataReader`) is used only inside Infrastructure read repositories, only where Dapper cannot do the job, and only to call stored procedures with parameters.

### Complexity Checklist (DATA-007)

A query is **complex** if **any one** of these is true. If none is true, it is **simple**.

- joins across 2 or more tables
- paging
- search or filter criteria chosen by the caller
- sorting chosen by the caller
- aggregation, a report, or grouping
- needs CTEs, window functions, or several subqueries, or is lengthy and hard to read as LINQ

### Examples

| Operation | Tool |
| :--- | :--- |
| Load a record, change it, save it (for example, update an order's status) | EF Core, tracked |
| Get one record by id to display (for example, an order's details) | EF Core, `AsNoTracking()`, projected to a DTO |
| List page with search, sort, paging, or joins | Dapper with a stored procedure |
| Any insert, update, delete | EF Core |

---

## 2. Stored Procedures

**DATA-009 [MUST NOT]** SQL text is written inline anywhere in C#: no SQL strings with Dapper or ADO.NET, and no `FromSqlRaw`, `FromSqlInterpolated`, `ExecuteSqlRaw`, or `SqlQuery` with EF Core. The only string allowed is a stored procedure name constant.
*Check:* a code search finds none of those APIs, and no SQL keywords inside string literals except in migration code that loads `.sql` files.

**DATA-010 [MUST]** Stored procedure names live as constants, one class per read repository (for example `UsersReadProcedures`). Procedure inputs are always passed as parameters. A caller-chosen sort column is mapped to an allow-list, and the procedure never builds SQL from raw caller text.

**DATA-011 [MUST]** Stored procedure scripts live in `Infrastructure/Persistence/StoredProcedures/`, one `.sql` file per procedure. They are named `usp_<Area>_<Action>` (for example `usp_Users_GetPagedList`) and never start with `sp_`. They are deployed through EF Core migrations, so the schema and the procedures ship together.

---

## 3. EF Core

**DATA-012 [MUST]** There is one `AppDbContext` in `Infrastructure/Persistence/EfCore/`, registered as scoped. A thin `UnitOfWork` class implements `IUnitOfWork` over the same `AppDbContext` instance that the repositories use.

**DATA-013 [MUST]** The generic repository `IRepository<T>` offers only these operations: get by id, find one by filter, check existence, add, update, and remove. Query methods that only return data accept a projection to an Application DTO.

**DATA-014 [MUST NOT]** The repository returns `IQueryable<T>`, `DbSet<T>`, or any other persistence-specific type to Application. This would leak EF Core into the services.
**[MUST NOT]** The repository has a method that returns a whole table. Lists go through Dapper.
When the generic repository is not enough for a write-related query, a feature-specific EF Core repository method is added, without exposing persistence details to Application.

**DATA-015 [MUST]** Repositories never call `SaveChanges`. `IUnitOfWork.SaveChangesAsync` does, and a service calls it once per use case. A read-only use case never calls `SaveChangesAsync`.

**DATA-016 [MUST]** Schema changes are made only through EF Core migrations, in `Infrastructure/Persistence/EfCore/Migrations/`. An applied migration is never edited. Migration names describe the change (for example `AddOrderStatusColumn`).

**DATA-017 [MUST NOT]** `Database.Migrate()` runs at startup outside the Development environment. In other environments, migrations run as a deployment step.
*Check:* a code search finds `Migrate()` only inside a Development-only block.

---

## 4. Unit of Work

**DATA-018 [MUST]** `IUnitOfWork` lives in Application and has only two members: `SaveChangesAsync` and `ExecuteInTransactionAsync`. It exposes no repositories and no EF Core types.

**DATA-019 [MUST]** The default is one `SaveChangesAsync` call per use case. EF Core saves it as a single atomic transaction, so no explicit transaction is needed.

**DATA-020 [MUST]** `ExecuteInTransactionAsync` is used only when a use case needs two or more saves that must succeed or fail together. It commits at the end and rolls back on any exception. Services never open, commit, or roll back transactions themselves.

**DATA-021 [MUST NOT]** Controllers use `IUnitOfWork`. Only services do.

**DATA-022 [MUST NOT]** Dapper or ADO.NET read repositories take part in a transaction. They are read-only and use their own connection.
A read that depends on changes that are saved but not yet committed in the current transaction uses an EF Core repository on the same scoped `AppDbContext`. Changes that exist only in the change tracker are not visible to database queries. Parallel database operations never run against the same `AppDbContext` instance.

### Example: Update a Record

```
OrdersService.CancelOrderAsync
  1. load the order through the EF Core repository (tracked)
  2. call order.Cancel(...), which checks the business rules
  3. await unitOfWork.SaveChangesAsync(cancellationToken)
```

---

## 5. Dapper Read Side

**DATA-023 [MUST]** `IDbConnectionFactory` in Infrastructure creates connections from `ConnectionStrings:Default`. Each call creates its own connection and disposes it when done (`await using`). Connections are never shared with EF Core or kept in fields.

**DATA-024 [MUST]** There is one read repository per area (for example `IOrdersReadRepository` in Application, `OrdersReadRepository` in `Infrastructure/Persistence/Dapper/`). Methods are async, take a `CancellationToken`, and return Application DTOs.

**DATA-025 [MUST]** Every call uses `CommandType.StoredProcedure` through `CommandDefinition`, with the cancellation token and the command timeout constant (DATA-029).

**DATA-026 [MUST]** Column names returned by a procedure match the DTO property names, so Dapper maps them without manual code.

**DATA-027 [MUST]** Every paged list uses the shared contracts in `Application/Abstractions/`:
- `PagedRequest`: page number, page size, search text, sort key, sort direction
- `PagedResult<T>`: items, total count, page number, page size

The list procedure returns the page of rows and the total count.

**DATA-028 [MUST]** Page size has a default of **20** and a maximum of **100**, both set as constants. The page number is at least 1, the page size is at least 1 and at most the maximum, and the sort direction is `asc` or `desc`. A validator rejects anything else. The sort key must be on an allow-list of keys defined for that list. Invalid values are rejected before any database call, and a raw sort expression from the caller is never passed into SQL.

---

## 6. Cross-Cutting Rules

### Timeouts and Failures

**DATA-029 [MUST]** EF Core and Dapper use the same command timeout, defined in one constant (**30 seconds**). Every data access method takes a `CancellationToken` and passes it down.

**DATA-030 [MUST]** EF Core connection resiliency (`EnableRetryOnFailure`) is on. `ExecuteInTransactionAsync` runs through the EF execution strategy, so the whole transaction is retried as a unit after a transient failure. The code inside a retryable transaction contains only retry-safe database work: no emails, HTTP calls, or published messages. External actions run after the commit. When database changes and message publishing must stay in step, a transactional outbox is used.

### Concurrency

**DATA-031 [MUST]** Entities that more than one caller can edit (such as `Order`) have a row version (concurrency token), configured in their `IEntityTypeConfiguration<T>`. When a use case must protect against stale client updates or deletes, the read response exposes the current version and the modification request carries the expected version. The expected version is checked, and the save keeps the database concurrency check, so a change made in between is never overwritten.
Infrastructure catches EF Core's `DbUpdateConcurrencyException` and translates it into an Application-owned `ConcurrencyConflictException`. EF Core exceptions never leak into Application or Api contracts. The global exception handler turns the conflict into `409 Conflict` (API-011). A concurrency conflict is never retried silently.

### Schema and Procedure Changes

**DATA-032 [MUST]** Tables change only through EF Core migrations. Stored procedure scripts are written to be re-runnable (`CREATE OR ALTER`, or the database engine's equivalent) and are applied by a new migration whenever a script changes. A changed procedure never exists only in the database.

### Safe Logging

**DATA-033 [MUST NOT]** `EnableSensitiveDataLogging` or detailed EF errors are turned on outside the Development environment. Procedure parameters that hold secrets (passwords, tokens) are never logged.

### Testing Hooks

**DATA-034 [MUST]** Services depend on repository and Unit of Work interfaces, so Application tests use fakes or mocks. No database is needed for service tests.

**DATA-035 [MUST]** Every EF repository and every stored procedure has an integration test against a real database engine. The EF in-memory provider is not used, because it behaves differently from the real database.
*Check:* each file in `StoredProcedures/` has a matching integration test.

### Provider, Loading, and Lifetimes

**DATA-036 [MUST]** The project profile names the one database engine and version. SQL syntax, stored procedures, migrations, and concurrency tokens are compatible with it, and integration tests run on the same engine and a compatible version.

**DATA-037 [MUST NOT]** Lazy loading is enabled for API data access, unless an explicitly justified use case requires it.

**DATA-038 [MUST]** `AppDbContext`, EF Core repositories, and `UnitOfWork` are scoped. Dapper read repositories are scoped or transient. A connection factory may be a singleton only when it is stateless, thread-safe, and holds no scoped service or open connection. A data-access component that depends on a scoped service is never registered as a singleton (STYLE-046).
