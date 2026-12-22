# .NET Database Design: Schema, Naming, Types & Stored Procedures

**Applies to:** every table, column, index, constraint, migration, and stored procedure the AI agent creates, changes, or reviews.
**Target:** .NET 10, C# 14.
**Read when:** the task creates or changes tables, columns, indexes, constraints, migrations, or stored procedures.

> Rule format, precedence, and conflict handling are defined at the top of `dotnet-architecture.md` and apply here.
> How data is read and written (EF Core, Dapper, stored procedures, Unit of Work) is defined in `dotnet-data-access.md`. Security is in `dotnet-security.md`. Speed and indexes are also covered in `dotnet-performance.md`.
> The project profile names the database engine. The rules below are engine-neutral. Type names in parentheses are SQL Server names, and another engine uses its own equivalent.
> Rules for one table or module belong in its feature spec.

---

## 1. Schema Ownership

**DB-001 [MUST]** The schema is designed in code: entity configurations (ARCH-015) and EF Core migrations (DATA-016). The database is never changed by hand in a live environment.

**DB-002 [MUST]** Tables live in the default schema unless the project profile defines schemas.

---

## 2. Naming

**DB-003 [MUST]** Table names are plural PascalCase nouns (`Orders`, `OrderItems`). Column names are PascalCase and match the entity property names. Names have no prefix (such as `tbl_`), no abbreviations, no reserved words, and no spaces.

**DB-004 [MUST]** Constraints and indexes follow one naming pattern:
- primary key: `PK_<Table>`
- foreign key: `FK_<Child>_<Parent>`
- unique index: `UX_<Table>_<Columns>`
- other index: `IX_<Table>_<Columns>`
- check constraint: `CK_<Table>_<Rule>`

---

## 3. Keys and Relationships

**DB-005 [MUST]** Every table has a primary key named `Id`. The type is set in the project profile: a `Guid` created with `Guid.CreateVersion7()` (STYLE-033), or an integer identity. A composite key is used only for a pure link table.
*Check:* an Infrastructure integration test reads the migrated database's catalog and fails if a table has no primary key.

**DB-006 [MUST]** Relationships are real foreign key constraints. Delete behavior is explicit: restrict by default, and cascade only when the child cannot exist without the parent.

**DB-007 [MUST]** Every foreign key column has an index (PERF-004).
*Check:* the same catalog test fails if a foreign key column has no index.

**DB-008 [MUST]** Business uniqueness (for example one email per user) is enforced by a unique index, not only in code. The code checks first, and a unique violation that still happens is returned as `409` (API-009).

---

## 4. Types and Nullability

**DB-009 [MUST]** Every text column has an explicit maximum length equal to the validator limit (SEC-045). Unlimited text (`nvarchar(max)`) is used only when the spec requires it. Text columns hold Unicode.
*Check:* the catalog test fails if a text column has no explicit length and is not listed in the spec as unlimited.

**DB-010 [MUST]** Money and other exact numbers are `decimal` with explicit precision and scale (for example `decimal(18,2)`), never `float` or `real` (API-032, STYLE-035).
*Check:* the catalog test fails if a column uses a floating-point type.

**DB-011 [MUST]** Points in time are stored in UTC with an offset type (`datetimeoffset`). A date with no time is a `date` (API-030).

**DB-012 [MUST]** Booleans use a boolean type (`bit`), not text flags. Enums are stored as their numeric value, which never changes (STYLE-034).

**DB-013 [MUST]** A column is `NOT NULL` unless the spec says the value can be absent. A nullable column maps to a nullable property (STYLE-013). A sentinel value such as `0` or an empty string never means "none".

**DB-014 [MUST]** Rules that must always hold (required, range, allowed values) also have constraints in the database, not only in validators.

---

## 5. Standard Columns and Deletion

**DB-015 [MUST]** Every table has `CreatedAt`. A table of editable data also has `UpdatedAt` and a row version (DATA-031). The application sets these through `TimeProvider`, not through database defaults, so tests can control them.

**DB-016 [SHOULD]** Where the spec needs an audit trail, the table has `CreatedBy` and `UpdatedBy`, holding the user id and not a name.

**DB-017 [MUST]** The spec states for each entity whether deleting is physical or soft. A soft delete uses `IsDeleted` and `DeletedAt`, an EF Core global query filter, and the same filter in every stored procedure. If the spec does not say, the agent asks. Personal data that must be erased on request needs its own erase process in the spec.

---

## 6. Stored Procedures

**DB-018 [MUST]** A stored procedure starts with `SET NOCOUNT ON`, lists its columns explicitly (no `SELECT *`), uses schema-qualified names, and declares typed parameters with explicit length, precision, and scale. Parameter names match the request field names.

**DB-019 [MUST]** A paged procedure has a deterministic `ORDER BY` that ends with the primary key as a tie-breaker, pages with `OFFSET` and `FETCH`, and returns the page rows and the total count (DATA-027).

**DB-020 [MUST]** A caller-chosen sort key is mapped to a column with a `CASE` expression over the allow-listed keys (DATA-010). A procedure never builds SQL text from its parameters (no dynamic SQL).

**DB-021 [MUST NOT]** A procedure or a trigger contains business rules that belong in Domain, or changes data (DATA-002). Triggers are not used for business logic.

---

## 7. Migrations and Data

**DB-022 [MUST]** A migration makes one logical change and is reviewed like code. A destructive change (dropping a column or table, narrowing a type) is split into steps across releases, and the spec approves it.

**DB-023 [SHOULD]** For a table expected to be large, the agent states in its report how long a migration may lock it.

**DB-024 [MUST]** Reference data the app needs to run (statuses, roles) is seeded through migrations with fixed ids. Test and demo data never go into migrations.

---

## 8. Access and Sensitive Data

**DB-025 [MUST]** The running app connects with a login that can only read and write the app's tables and run its procedures. It cannot change the schema or own the database. Migrations are applied by the deployment step with their own credentials, never by the running app (DATA-017).

**DB-026 [MUST]** Passwords, tokens, and reset secrets are stored as hashes only (SEC-001, SEC-007, SEC-017). Columns that hold personal data are named in the spec.

**DB-027 [SHOULD]** The database collation is set once in the project profile. A column's collation is not changed without a reason.
