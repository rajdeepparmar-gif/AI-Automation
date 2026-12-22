# .NET Coding Style: C# 14 / .NET 10

**Applies to:** every C# file the AI agent creates, changes, or reviews.
**Read when:** the task writes or changes C# code.

New projects must target **C# 14 / .NET 10 (LTS)** with `<LangVersion>14</LangVersion>` and `<TargetFramework>net10.0</TargetFramework>`. In existing solutions, match the existing target framework unless asked to upgrade, and use the latest C# idioms supported by that SDK. Always use the most modern idiomatic construct available; never fall back to an older pattern when a C# 14 equivalent exists.

> Rule format, precedence, and conflict handling are defined at the top of `dotnet-architecture.md` and apply here.
> Layer boundaries, naming conventions, and `#region` organization are defined in `dotnet-architecture.md`.
> Data access is defined in `dotnet-data-access.md`, API rules in `dotnet-api-conventions.md`, tests in `dotnet-testing.md`, and security controls in `dotnet-security.md`.
> This file covers only language standards, code quality, and writing style.

---

## 1. C# 14 Language Rules

**STYLE-001 [MUST]** Use file-scoped namespace declarations. Block-scoped `namespace { }` is never used.

**STYLE-002 [MUST]** Use primary constructors for all service classes and DI. Only declare a private backing field when you need to guard or transform the injected value.

**STYLE-003 [MUST]** Use the `field` keyword to add logic to an auto-property. Never declare a manual private backing field just to validate or transform a property value.

**STYLE-004 [MUST]** Use the new `extension` block syntax for extension properties, operators, and static members on existing types. Do not write new extension code as old-style standalone static methods.

**STYLE-005 [MUST]** Use `?.` assignment (`obj?.Property = value`) for single-member assignments on a potentially null object instead of wrapping in an `if (x is not null)` block. Keep a standard `if (obj is not null)` block when assigning multiple properties together.

**STYLE-006 [MUST]** Use `[]` for all collection and array initialization. Never use `new List<T>()`, `new T[] { }`, or `Array.Empty<T>()`.

**STYLE-007 [MUST]** Define every Request and Response contract as a `sealed record`. Never use a mutable class for a DTO.

**STYLE-008 [MUST]** Use `is not null`, property patterns, list patterns, and switch expressions. Never use nested `if/else` chains or `as`-then-null-check for type dispatch.

**STYLE-009 [MUST]** Use `nameof(List<>)` without type arguments. Do not supply a placeholder type just to satisfy the compiler.

**STYLE-010 [MUST]** Apply `ref`, `out`, `in`, or `scoped` to lambda parameters by modifier alone; do not repeat the type when it can be inferred.

**STYLE-011 [MUST]** Use partial constructors and partial events only in source-generated scenarios (MVVM, DI generators, interceptors). Keep the generated declaration and hand-written implementation in clearly named separate partial files.

**STYLE-012 [MUST]** Use `Span<T>` and `ReadOnlySpan<T>` for allocation-free processing of arrays and strings. Rely on the C# 14 implicit conversions, and add an explicit cast only when correctness or overload resolution needs it. Span values are never kept across `await` or `yield`. When data must survive async work, use `Memory<T>`, arrays, or strings.

**STYLE-013 [MUST]** Enable `<Nullable>enable</Nullable>` in every project file. Handle nulls explicitly. Never suppress a nullable warning with `!` unless an invariant provably guarantees non-null, with a comment that explains why.

**STYLE-014 [MUST]** Use `=>` for single-line properties, mappings, and simple returns. Use a block body the moment there is branching, more than one statement, or any side effect beyond a return.

**STYLE-015 [MUST]** Every method that performs I/O, database access, or any network call accepts `CancellationToken cancellationToken = default` as its last parameter and passes it to every internal async call. The request cancellation token flows from the Api through Application to Infrastructure without being replaced or dropped. `Task` or `Task<T>` is the default return type. `ValueTask`, `ValueTask<T>`, or `IAsyncEnumerable<T>` are used when a framework contract, async streaming, or a justified performance need requires it. `async void` is used only for framework-required event handlers. (Follow `dotnet-architecture.md` for the `Async` naming suffix.)

---

## 2. Code Quality

**STYLE-016 [MUST]** Place static error messages, validation messages, policy names, route constants, and configuration keys in centralized constant classes. Never hardcode literal strings directly in business logic, controllers, or service implementations. Use framework `StatusCodes` / `HttpStatusCode` for HTTP status codes rather than custom status constants, and keep Domain constants inside the Domain layer so Domain maintains zero external dependencies.

**STYLE-017 [MUST]** Add `<summary>` only where the name and signature do not already explain the member. Write 1 to 2 sentences explaining what and why, not what the name already says. Only add `<param>` or `<returns>` when the meaning is not obvious from the signature. Never add AI-style watermarks, marketing words, boilerplate filler, or emojis in any comment or doc tag.

**STYLE-018 [MUST]** Remove all unused `using` directives. Do not leave IDE-inserted defaults that serve no purpose. Place project-wide common namespaces in `GlobalUsings.cs`.

---

## 3. Code and Comment Style

**STYLE-019 [MUST]** Write code as an experienced team developer would. Never reference AI, code generation, or tools in code, comments, or any commit text.

**STYLE-020 [MUST]** Read nearby files before writing new code to learn the folder layout and local conventions. Follow `.editorconfig` when present. These rules take priority over any existing code that violates them: write new code to this standard, and note the inconsistency instead of silently copying the violation or rewriting unrelated existing code.

**STYLE-021 [MUST]** Make the smallest change that solves the request. Do not refactor, rename, or reformat code outside the scope of the task.

**STYLE-022 [MUST]** Write a comment only to explain *why*, or to record a non-obvious constraint, workaround, or business rule. Never describe what the code plainly does. No decorative comment banners, step numbers, separator lines, or emojis (standardized `#region` blocks defined in `dotnet-architecture.md` are allowed). Use short, plain developer language and avoid filler words such as "robust", "seamless", "comprehensive", "leverage", "utilize", and "ensure that". Do not write commented-out code in new or changed files, and do not delete unrelated existing commented-out code unless asked (mention it in the reply if relevant). No placeholder TODOs: finish the work, or state what remains in the reply. A TODO is acceptable only when the user explicitly asks for one or it records a specific real follow-up with context.

**STYLE-023 [MUST]** Use guard clauses and early returns instead of deep nesting. Do not add defensive null checks or `try/catch` where the type system or framework already guarantees safety. Catch exceptions only where they can be handled meaningfully; never swallow them silently.

**STYLE-024 [MUST]** Log only meaningful events: failures, important state changes, and security-relevant actions. Do not log on method entry and exit.

**STYLE-025 [MUST]** Choose the cleanest solution that meets the requirement without over-engineering: avoid unnecessary wrappers, factories, base classes, or tiny helper methods that serve no clear purpose, while keeping required layer contracts from `dotnet-architecture.md`.

**STYLE-026 [MUST]** Do not add features, parameters, options, or configuration that were not requested. Required items (layer contracts, validation, authorization, error handling, cancellation tokens, and security controls) are never optional and are always included.

**STYLE-027 [MUST]** Keep methods short and focused without splitting them into tiny fragments just for appearance. Use realistic sample values outside tests; avoid placeholders like "John Doe", "example.com", and "foo/bar". Do not create extra files such as README or notes unless asked.

---

## 4. Errors and Exceptions

**STYLE-028 [MUST]** Services signal a failure the caller must handle with a typed exception, not with `null`, an error code, or a boolean result. Domain exceptions (a broken business rule) live in Domain. Not-found, forbidden, conflict, and validation exceptions live in Application. One global handler turns them into responses (API-011). A repository may return `null` for "not found", and the service turns it into the exception.

**STYLE-029 [MUST]** Throw specific built-in or application-owned exception types, never `Exception`, `ApplicationException`, or `SystemException` as a generic failure. Catch the most specific type for a known failure. Catching `Exception` is limited to justified boundaries: global exception handling, background worker supervision, transaction cleanup, and resource cleanup. A general handler never swallows an exception silently, exposes internal detail, or treats cancellation as an unexpected failure (API-011, DATA-031, SEC-038).

**STYLE-030 [MUST]** Exception messages come from the central constants (STYLE-016). An exception is rethrown with `throw;`, never `throw ex;`.

**STYLE-031 [SHOULD]** Public methods guard their arguments with the built-in helpers (`ArgumentNullException.ThrowIfNull`, `ArgumentException.ThrowIfNullOrWhiteSpace`) where a validator has not already checked them. Exceptions are not used for normal, frequent control flow: use a `Try...` method or an explicit check.

---

## 5. Time, Identifiers, and Values

**STYLE-032 [MUST]** The current time comes from an injected `TimeProvider`. `DateTime.Now`, `DateTime.UtcNow`, `DateTimeOffset.Now`, and `DateTimeOffset.UtcNow` are not used (API-030). Points in time are `DateTimeOffset` in UTC.

**STYLE-033 [MUST]** New `Guid` identifiers use `Guid.CreateVersion7()`, not `Guid.NewGuid()`. When the project profile fixes another identifier type, that type's own rules apply.

**STYLE-034 [MUST]** Enums that are stored or sent in a contract have explicit values. Values are never reordered or reused. An enum value from input is validated at the boundary.

**STYLE-035 [MUST]** Money and other exact numbers use `decimal` (API-032). A number with a business meaning (a limit, a size, a count) is a named constant, not a literal in the code.

---

## 6. Mapping

**STYLE-036 [MUST]** Mapping between Domain entities and DTOs is written by hand, as a small static method or an `extension` member in the feature folder in Application (for example `order.ToResponse()`). Reflection-based or convention-based mapping libraries are not used unless the project profile approves one, such as a source generator.

**STYLE-037 [MUST]** Mapping code has no side effects, no data access, and no business logic, and never changes its source.

**STYLE-038 [MUST NOT]** A request DTO is copied onto an existing entity by matching all properties. The entity's business method receives only the values it needs (SEC-024, ARCH-003).

---

## 7. Async and Concurrency

**STYLE-039 [MUST NOT]** Code blocks on async work: no `.Result`, `.Wait()`, or `.GetAwaiter().GetResult()`.

**STYLE-040 [MUST NOT]** `Task.Run` wraps I/O or is used in request handling. `Task.Run` is only for real CPU-bound work.

**STYLE-041 [MUST NOT]** A task is started and not awaited (fire-and-forget). Background work goes through a hosted service or a queue.

**STYLE-042 [MUST]** Independent async calls are started together and awaited with `Task.WhenAll` when they share no non-thread-safe resource and concurrency is bounded (SEC-030). Operations never run concurrently on the same `DbContext`, database connection, or active transaction: calls that use the same `DbContext` or Unit of Work are awaited in order. Independent parallel database work uses separate `DbContext` instances or DI scopes, and is justified.

**STYLE-043 [MUST NOT]** A `lock` surrounds an `await`. Use `SemaphoreSlim`. Static mutable state is not used (STYLE-045).

**STYLE-044 [MUST NOT]** `ConfigureAwait(false)` is added in ASP.NET Core application code.

---

## 8. Dependency Injection, Configuration, and HTTP Clients

**STYLE-045 [MUST]** Dependencies come through constructor injection. A service locator (`IServiceProvider.GetService`) is not used in Domain, Application services, or controllers. Direct resolution is limited to composition roots, framework integration points, approved factories, and the explicit scopes that background services need. Services do not create their injected dependencies with `new`, and static mutable state is not used. Lifetimes follow STYLE-046 and DATA-038.

**STYLE-046 [MUST]** `AppDbContext`, repositories, the Unit of Work, and the services that use them are scoped. A singleton never holds a scoped service and must be thread-safe. Stateless helpers may be singletons. A background service that needs scoped services creates and disposes an explicit scope.

**STYLE-047 [MUST]** Settings use the options pattern: one typed options class per section, read through `IOptions<T>` or `IOptionsMonitor<T>`, and validated at startup (`ValidateOnStart`). Services do not read `IConfiguration` directly. Configuration keys are constants (STYLE-016).

**STYLE-048 [MUST]** HTTP calls use `IHttpClientFactory` (typed or named clients) with timeouts (SEC-035). `new HttpClient()` is not used.

**STYLE-049 [MUST]** `IDisposable` and `IAsyncDisposable` values that the code owns are wrapped in `using` or `await using`. Objects owned by the DI container (such as `AppDbContext`) are not disposed by consuming code, and an object whose ownership was handed to another component is not disposed early. Database connections, commands, readers, transactions, and streams follow their ownership rules (DATA-038).

---

## 9. Logging

**STYLE-050 [MUST]** Logging uses `ILogger<T>` with message templates and named placeholders (`"Order {OrderId} cancelled"`). String interpolation and concatenation are not used in the log message.

**STYLE-051 [MUST]** Log levels are used consistently: `Error` for failures the system could not handle, `Warning` for handled abnormal situations, `Information` for important state changes, and `Debug` for developer detail (off in production).

**STYLE-052 [MUST NOT]** Logs contain passwords, tokens, secrets, personal data, or whole request bodies (SEC-048).

---

## 10. Types, Members, and Files

**STYLE-053 [MUST]** Classes are `sealed` unless they are designed for inheritance. Members use the narrowest access that works. A type is `public` only when another project needs it.

**STYLE-054 [MUST]** There is one top-level type per file, and the file name matches the type name.

**STYLE-055 [SHOULD]** A method has at most 4 parameters (constructors with injected dependencies are excluded). More than that uses a request object (a `sealed record`). A method does not take a boolean flag that switches its behavior: split it into two methods.

**STYLE-056 [MUST]** Boolean names start with `Is`, `Has`, `Can`, or `Should`.

**STYLE-057 [MUST]** `var` is used only when the type is obvious from the right-hand side (`new`, a cast, or a clearly typed method name). Otherwise the type is written.

**STYLE-058 [MUST NOT]** `out` and `ref` parameters are used, except in the `Try...` pattern and the lambda modifiers in STYLE-010.

**STYLE-059 [MUST]** A method that returns a collection returns `IReadOnlyList<T>` or `IReadOnlyCollection<T>`, never `null`, and never exposes a mutable collection field.

---

## 11. Strings and Collections

**STYLE-060 [MUST]** In-memory string comparisons use an explicit `StringComparison`: `Ordinal` or `OrdinalIgnoreCase` for technical identifiers and keys, and culture-sensitive comparison only when localization requires it. In EF Core queries, use the comparisons the provider translates and let the database collation decide case sensitivity. `StringComparison` overloads are not used in queries when the provider cannot translate them, and `ToLower()` or `ToUpper()` are not used to force case-insensitive matching, because they can stop index use. Values parsed or formatted for storage or contracts use `CultureInfo.InvariantCulture`.

**STYLE-061 [SHOULD]** String interpolation is preferred over concatenation, and `StringBuilder` is used when a string is built in a loop.

**STYLE-062 [MUST]** Existence checks use the operation that fits: `Count`, `Length`, or `IsEmpty` on in-memory collections that have them, `Any()` on deferred sequences, and `AnyAsync` for database existence (`CountAsync` only when the count itself is needed). A sequence is not enumerated more than once, and it is materialized only when needed, keeping filtering and paging in the database (PERF-002).

**STYLE-063 [SHOULD]** Dictionary lookups use `TryGetValue`, with no double lookup.
