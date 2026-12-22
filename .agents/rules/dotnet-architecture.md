# .NET Clean Architecture: Layer Boundaries, Naming & Code Organization

**Applies to:** every file the AI agent creates, changes, or reviews in this solution.
**Target:** .NET 10, C# 14.
**Read when:** every task (always read).
**Placeholder:** `{SolutionName}` stands for the real solution name.

> Language idioms and code style are defined in `dotnet-coding-style.md`.
> Security controls are defined in `dotnet-security.md`.
> Data access rules (EF Core, Dapper, Unit of Work) are defined in `dotnet-data-access.md`.
> Performance and scalability rules are defined in `dotnet-performance.md`.
> Database design rules (naming, keys, types, stored procedure standards) are defined in `dotnet-database.md`.

---

## Rule Format

Each rule has an ID, a strength word, and an optional Check line.

- **MUST / MUST NOT:** always required. A violation is a defect.
- **SHOULD:** the default. Deviate only with a reason stated in the reply.
- **Check:** a way to verify the rule mechanically. Rules without a Check line are verified by review.

IDs are stable. A reworded rule keeps its ID. A retired rule is marked "removed" and its ID is never reused.

## Precedence (highest first)

Files that are not present in the project are skipped.

1. `dotnet-security.md`
2. `dotnet-architecture.md`
3. `dotnet-data-access.md`
4. `dotnet-database.md`
5. `dotnet-api-conventions.md`
6. `dotnet-performance.md`
7. `dotnet-testing.md`
8. `dotnet-coding-style.md`

## Conflict Handling

- If two rules conflict, the file higher in the list wins.
- If a feature spec or task conflicts with a MUST or MUST NOT rule, the agent stops, reports the conflict (rule ID and the spec line), and asks. It never silently breaks a rule to satisfy a spec.
- If a spec is ambiguous or incomplete, the agent asks before guessing.

---

## 1. Layer Boundaries

Dependencies point inward toward the Domain core. Presentation (Api) and Infrastructure depend on Application independently. Infrastructure is never a pass-through between Api and Application.

```
Api ───────────► Application ──► Domain
Infrastructure ► Application
Infrastructure ► Domain
```

**ARCH-001 [MUST]** Dependencies point inward: Application → Domain, Infrastructure → Application and Domain, and Api → Application. The Api also references Infrastructure, but only for dependency-injection composition in `Program.cs` (ARCH-005). Domain references no other solution layer (it may use the .NET base class libraries). These limits apply to real compile-time type dependencies as well as project references: a missing `using` line does not prove that a dependency is absent.
*Check:* project references match the rule. Architecture tests verify that Domain types depend on no other layer, Application types depend only on Domain, and Api types outside the composition root do not depend on Infrastructure. They inspect real type dependencies, so fully qualified names are caught too.

**ARCH-002 [MUST NOT]** The Domain layer references Entity Framework Core, ASP.NET Core, HTTP libraries, or persistence attributes (`[Table]`, `[Column]`).
*Check:* `Domain.csproj` has no `PackageReference` to `Microsoft.EntityFrameworkCore*` or `Microsoft.AspNetCore*`.

**ARCH-003 [MUST]** Domain entities guard their invariants through explicit business methods. Entities do not expose public setters for business state. Private setters and a private parameterless constructor may be used so that EF Core can load the entity.

### Layer Roles

| Layer | Holds |
| :--- | :--- |
| **Domain** | Entities, Value Objects, Enums, Domain Events, Domain Exceptions, Domain constants. |
| **Application** | Services and their contracts (`IService`), repository and Unit of Work abstractions, Request/Response DTOs, validators. Depends only on Domain. |
| **Infrastructure** | Implementations of Domain and Application contracts: EF Core context, Dapper repositories, external HTTP clients, caches, file storage, messaging. All technology-specific configuration and third-party SDKs. |
| **Api** | Controllers, middleware, filters, routing. |

---

## 2. Api Boundary and Composition Root

**ARCH-004 [MUST NOT]** Controllers, filters, middleware, and Api DTOs reference Infrastructure types.
*Check:* an architecture test checks real type dependencies, so fully qualified names are caught as well as `using` lines.

**ARCH-005 [MUST]** The Api project references the Infrastructure project only to compose the application. `Program.cs` calls `AddInfrastructure(configuration)` and no other Infrastructure member.
*Check:* an architecture test fails if any Api type other than the startup class depends on Infrastructure.

**ARCH-006 [MUST]** Application and Infrastructure each expose one clear DI registration entry point: `AddApplication()` and `AddInfrastructure(configuration)`. A layer may split its registrations into focused methods internally (persistence, caching, external clients), but `Program.cs` calls only the entry point, and the registration details stay owned by the layer.

**ARCH-007 [MUST]** The Api project uses Controllers. Minimal APIs are not used.

**ARCH-008 [MUST NOT]** An endpoint accepts or returns a Domain entity. Endpoints accept a Request DTO when they take a request body, and return a Response DTO, a status code (such as `204 No Content`), or a standardized error response.

---

## 3. Application Services

**ARCH-009 [MUST]** There is one service per controller. The service contract (`I<Area>Service`) and its implementation both live in the Application layer, in the area folder. The controller depends on the contract only.
Example: `OrdersController` uses `IOrdersService`.

**ARCH-010 [MUST NOT]** Handlers, mediator libraries, or one-class-per-use-case patterns are used. Use cases are methods on the area service.

---

## 4. Data Access Placement

Application defines what is needed (interfaces). Infrastructure holds how it is done. Behavior rules for EF Core, Dapper, and the Unit of Work are in `dotnet-data-access.md`. This section only says where things live.

| Piece | Project |
| :--- | :--- |
| `IUnitOfWork`, `IRepository<T>` (EF Core) | Application |
| Read repository interfaces, for example `IUsersReadRepository` (Dapper, complex queries) | Application |
| Response and read DTOs | Application |
| `AppDbContext`, `UnitOfWork`, `Repository<T>`, entity configurations, EF Core migrations | Infrastructure |
| Dapper read repositories, `IDbConnectionFactory`, stored procedure name constants, stored procedure `.sql` scripts | Infrastructure |

**ARCH-011 [MUST]** Repository and Unit of Work interfaces live in Application. Their implementations live in Infrastructure.

**ARCH-012 [MUST NOT]** EF Core types (`AppDbContext`, `DbSet`) and Dapper types (`IDbConnection`) appear outside Infrastructure.
*Check:* `Application.csproj` and `Api.csproj` have no `PackageReference` to EF Core or Dapper.

**ARCH-013 [MUST]** Dapper read repositories return Application DTOs, never Domain entities.

**ARCH-014 [MUST NOT]** Services use a `DbContext` or `IDbConnection` directly. They use repository and Unit of Work interfaces only.
Application depends on Application-owned contracts for anything that Infrastructure implements, and never on concrete Infrastructure types, persistence-specific types, or technology-specific SDKs. Extra interfaces or wrappers are not added without a clear benefit in architecture, testability, or isolation.

**ARCH-015 [MUST]** EF entity mapping uses `IEntityTypeConfiguration<T>` (Fluent API). Mapping attributes are not used.

---

## 5. Solution and Project Structure

```
{SolutionName}.sln
src/
  {SolutionName}.Domain/
    Entities/  ValueObjects/  Enums/  Events/  Exceptions/  Constants/
  {SolutionName}.Application/
    Abstractions/              (IUnitOfWork, IRepository<T>, read repository interfaces)
    <Area>/                    (for example Orders)
      I<Area>Service.cs
      <Area>Service.cs
      <Feature>/               (for example CreateOrder: request, response, validator)
    DependencyInjection.cs
  {SolutionName}.Infrastructure/
    Persistence/
      EfCore/                  (AppDbContext, Configurations, Repositories, UnitOfWork, Migrations)
      Dapper/                  (connection factory, Dapper repositories, stored procedure name constants)
      StoredProcedures/        (one .sql script per procedure)
    DependencyInjection.cs
  {SolutionName}.Api/
    Controllers/               (<Area>Controller, for example OrdersController)
    Middleware/
    Filters/
    Program.cs
tests/
  {SolutionName}.Domain.Tests
  {SolutionName}.Application.Tests
  {SolutionName}.Infrastructure.Tests
  {SolutionName}.Api.Tests
  {SolutionName}.Architecture.Tests
```

**ARCH-016 [MUST]** Source projects live under `src/` and test projects under `tests/`, named `{SolutionName}.{Layer}` and `{SolutionName}.{Layer}.Tests`.

**ARCH-017 [MUST]** Application is organized by area and feature: `<Area>/<Feature>/` (for example `Orders/CreateOrder`). A feature folder holds that feature's request, response, and validator. The area service sits in the area folder. Area folder names are plural nouns (for example `Orders`, `Users`). A folder is never named after a Domain entity (use `Users`, not `User`) to avoid namespace clashes.

**ARCH-018 [MUST]** Contracts shared across areas (such as `IUnitOfWork` and repository interfaces) live in `Application/Abstractions/`.

**ARCH-019 [MUST]** Each layer has its own test project, plus one `Architecture.Tests` project that enforces the Check lines of the layer rules.

**ARCH-020 [MUST]** Controllers are named after the area they serve (`OrdersController`).

---

## 6. Naming Conventions

**ARCH-021 [MUST]** Names are meaningful, self-explanatory, and follow standard C# conventions:

| Element | Convention | Rule and example |
| :--- | :--- | :--- |
| **Classes & Records** | `PascalCase` | Meaningful noun or noun phrase: `OrderProcessor`, `CustomerRepository`, `InvoiceValidator`. |
| **Interfaces** | `IPascalCase` | Prefixed with `I`, describing capability or role: `IOrderService`, `IRepository<T>`. |
| **Methods** | `PascalCase` | Verb or verb phrase: `CalculateTotal`, `FindByIdAsync`. |
| **Properties** | `PascalCase` | Noun or adjective: `CreatedAt`, `TotalAmount`, `IsActive`. |
| **Method Parameters** | `camelCase` | Self-explanatory: `customerId`, `cancellationToken`. |
| **Local Variables** | `camelCase` | Meaningful. Single-letter names only for loop counters (`i`) or LINQ expressions (`x => x.Id`). |
| **Private Fields** | `_camelCase` | Private fields use an underscore prefix, including explicitly declared fields that store injected dependencies: `_items`, `_syncLock`, `_orderRepository`. Primary constructor parameters use `camelCase`. |
| **Constants & Enums** | `PascalCase` | Enum type names and values: `PaymentStatus.Completed`, `DefaultTimeoutSeconds`. |
| **Contracts & DTOs** | `PascalCase` | Feature noun plus intent suffix: `CreateOrderRequest`, `OrderDetailsResponse`. |

**ARCH-022 [MUST NOT]** Ambiguous abbreviations are used (`cust`, `txn`, `req`). Standard abbreviations such as `id`, `dto`, `url`, and `api` are allowed, written in normal .NET casing: `UserId`, `customerId`, `CreateUserDto`, `ApiResponse`, `requestUrl`. All-capital forms such as `APIResponse`, `UserDTO`, or `requestURL` are not used unless an external contract requires them.

**ARCH-023 [MUST NOT]** Vague names such as `Helper`, `Manager`, `Utils`, `Data`, and `Info` are used on their own, and names do not repeat their namespace or class context. These words may appear inside a specific name that states the responsibility (for example `PaymentRetryManager`).

**ARCH-024 [MUST]** Every async method ends with `Async`.
**ARCH-025 [MUST NOT]** Controller actions use the `Async` suffix. ASP.NET Core removes it from action names, and keeping it breaks `CreatedAtAction` name lookups.

---

## 7. Class Member Ordering and `#region`

`#region` groups methods and properties so a class reads easily.

**ARCH-026 [MUST]** Members are ordered the same way in every class:
1. Constants and private fields
2. Constructors and static factory methods (such as `Create`)
3. Properties
4. Public endpoints or public methods (including interface implementations)
5. Private helper methods

### When to Use `#region`

**ARCH-027 [MUST]** A class with 2 or more non-empty member groups (for example properties plus public methods, or public methods plus private helpers), or with several substantial methods, uses `#region`.
- Empty regions are omitted. An empty `#region` block is never added.
- A C# 14 primary constructor or `field`-backed property is never replaced with manual fields and constructors just to create `#region Fields & Constructors`.
- When a class uses regions, every non-empty member group is inside its region, so no member sits orphaned outside an `#endregion`.

### When NOT to Use `#region`

**ARCH-028 [MUST NOT]** `#region` is used in:
- `record` types, DTOs, `enum`s, interfaces, and centralized constant or extension-only classes
- small single-purpose classes (one member group, or about 30 lines or less)
- nested form (a region inside another region) or inside a method body
- custom, per-feature, per-step, or decorative names (such as `#region Order Validation` or `#region Step 1`)

### Standardized Region Names by Role

**ARCH-029 [MUST]** Only these region names are used, in this order, omitting empty groups:

| Component role | Allowed `#region` blocks (in order) |
| :--- | :--- |
| **API Controllers** | `Fields & Constructors`, `Public API Endpoints`, `Private Helpers` |
| **Application Services** | `Fields & Constructors`, `Properties`, `Public Methods`, `Private Helpers` |
| **Domain Entities & Value Objects** | `Fields & Constructors`, `Properties`, `Public Methods`, `Private Helpers` |
| **Repositories & Infrastructure Adapters** | `Fields & Constructors`, `Public Methods`, `Private Helpers` |
| **Validators, Middleware & Filters** | `Fields & Constructors`, `Public Methods`, `Private Helpers` |
| **AppDbContext & Entity Configurations** | `Fields & Constructors`, `Properties`, `Public Methods`, `Private Helpers` |

The "small class" rule in ARCH-028 still applies to every role in this table. A short validator or entity configuration has no regions.

---

## 8. Approved Packages

**ARCH-030 [MUST]** Production projects use only the packages below for these purposes. A package for any other purpose, or a different package for the same purpose, needs a named entry in the project profile.

| Purpose | Package |
| :--- | :--- |
| EF Core | `Microsoft.EntityFrameworkCore`, the provider package for the project's database (named in the project profile), and `Microsoft.EntityFrameworkCore.Design` for migrations |
| Dapper | `Dapper`, and the ADO.NET provider for the project's database |
| Validation | `FluentValidation` |
| API versioning | `Asp.Versioning.Mvc` and `Asp.Versioning.Mvc.ApiExplorer` |
| OpenAPI document and Swagger UI | `Microsoft.AspNetCore.OpenApi` and `Swashbuckle.AspNetCore.SwaggerUI` |
| JWT bearer authentication | `Microsoft.AspNetCore.Authentication.JwtBearer` |
| Password hashing | `Microsoft.Extensions.Identity.Core` |
| Caching | `Microsoft.Extensions.Caching.Hybrid` |
| Outgoing call resilience | `Microsoft.Extensions.Http.Resilience` |
| Test libraries | Those listed in TEST-004 |

**ARCH-031 [MUST]** Before a package is added, its version is checked for .NET 10 compatibility and for known vulnerabilities (SEC-052). Preview versions are not used unless the project profile approves them.

---

## 9. Domain and Feature Boundaries

**ARCH-032 [MUST]** Business rules and invariants are implemented in Domain (entities, value objects, domain services). Application coordinates use cases and workflows and does not own business rules. Infrastructure and Api do not implement or duplicate Domain rules.

**ARCH-033 [MUST]** A feature does not depend on another feature's internal types. Features work together through public contracts or explicitly designed application-level integrations. Circular dependencies between areas are avoided, and feature-specific contracts are not moved into shared abstractions only to get around these boundaries.
