# .NET Testing: Test Projects, Edge Cases, Flow Tests & Test Reports

**Applies to:** every test the AI agent creates, changes, or reviews, and every task that adds or changes code.
**Target:** .NET 10, C# 14.
**Read when:** the task writes or changes tests, or adds or changes code that needs tests.

> Rule format, precedence, and conflict handling are defined at the top of `dotnet-architecture.md` and apply here.
> Project and folder layout are in `dotnet-architecture.md`. Data access rules are in `dotnet-data-access.md`. API rules are in `dotnet-api-conventions.md`. Security rules are in `dotnet-security.md`. Code style is in `dotnet-coding-style.md`.
> Rules for one page or module belong in its feature spec. The spec lists the scenarios, and the tests prove them.

---

## 1. Test Projects and Tools

**TEST-001 [MUST]** Each layer's tests live in their own test project (ARCH-016, ARCH-019). A test goes in the lowest project that can prove the behavior. A rule in a Domain method is tested in `Domain.Tests`, not through HTTP.

**TEST-002 [MUST]** Test projects reference only what the table allows:

| Test project | May reference | Needs Docker |
| :--- | :--- | :--- |
| `Domain.Tests` | Domain | No |
| `Application.Tests` | Application, Domain | No |
| `Architecture.Tests` | All source projects, to inspect them | No |
| `Infrastructure.Tests` | Infrastructure, Application, Domain | Yes |
| `Api.Tests` | Api, Application, and Infrastructure (only to seed data and check database state) | Yes |

**TEST-003 [MUST]** The test framework is **xUnit**.

**TEST-004 [MUST]** Only these test libraries are used. Any other library needs an approved entry in the project profile (SEC-052).
- **Shouldly**: assertions, with clear failure messages
- **NSubstitute**: fakes for interfaces
- **`Microsoft.Extensions.TimeProvider.Testing`**: `FakeTimeProvider`
- **`Microsoft.AspNetCore.Mvc.Testing`**: flow tests
- **Testcontainers** and **Respawn**: a real database, reset between tests
- **NetArchTest.Rules**: architecture tests
- **coverlet.collector**: code coverage

**TEST-005 [MUST]** Integration and flow tests run against the same database engine as production, created fresh for each test run with the EF Core migrations applied. The EF in-memory provider and SQLite are never substitutes (DATA-035).

**TEST-006 [MUST]** Tests use `FakeTimeProvider` for the current time (API-030). Tests never wait for real time and never use `Thread.Sleep`.

**TEST-007 [MUST]** Tests are independent. A test does not depend on the order of other tests or on data left by them.

---

## 2. What Must Be Tested

**TEST-008 [MUST]** Every feature has at least the tests below for the code it adds or changes.

| Code written or changed | Minimum tests | Project |
| :--- | :--- | :--- |
| Domain method or value object | The valid case, each broken rule, and the boundary values | `Domain.Tests` |
| Validator | For each rule: valid, invalid, exactly at the limit, one over the limit, and empty, null, or whitespace-only | `Application.Tests` |
| Service method | The success path, and every failure path it can take (not found, forbidden, conflict, rule broken). A write use case saves as DATA-019 and DATA-020 require, and a rejected operation does not persist unintended changes. A read-only operation does not call `SaveChangesAsync`. Security-related state changes that must happen on failure (for example a failed-attempt counter) are verified. The object-level access check works (SEC-021). | `Application.Tests` |
| Security logic (hashing, token rotation, lockout) | Each rule from the security file, tested at the layer that implements it: the lockout threshold, token expiry, atomic token consumption, replay detection, and the revocation scope. Security-critical workflows also have a flow test. | `Application.Tests`, `Infrastructure.Tests`, and `Api.Tests`, as applicable |
| EF Core repository and Unit of Work | Each operation on a real database, the applicable constraint violations, transaction behavior, and the concurrency clash. Infrastructure translates persistence exceptions into Application exceptions (DATA-031), and the HTTP status mapping is tested in `Api.Tests`. | `Infrastructure.Tests` |
| Stored procedure and Dapper read repository | See section 6 | `Infrastructure.Tests` |
| Migrations | They apply to an empty database, and the model has no pending changes | `Infrastructure.Tests` |
| Endpoint | Authorization tests (`401`, `403`, allowed), the main flow, and the key failure paths with the error shape | `Api.Tests` |
| OpenAPI document | It builds, and every operation declares a success response (API-028) | `Api.Tests` |
| Layer rules | Every automatable Check line in the rule files | `Architecture.Tests` |

**TEST-009 [MUST]** Every behavior has at least one **positive** test (it works as intended) and at least one **negative** test (invalid input, denied access, missing data, a broken rule, or a failure). The test report lists the number of each per feature.

**TEST-010 [MUST]** A bug fix comes with a regression test that fails before the fix and passes after it.

**TEST-011 [MUST]** Each Check line in the rule files that a tool can verify has a matching test in `Architecture.Tests` or `Api.Tests`.

**TEST-012 [MUST NOT]** Tests call private methods directly, or test framework code or trivial properties. Tests use public members.

**TEST-013 [SHOULD]** Code coverage is measured and reported. Domain and Application aim for **90%** line coverage and never fall below **80%** without a stated reason. Coverage never replaces the minimum tests above.

---

## 3. Edge Cases

**TEST-014 [MUST]** For each feature, the agent goes through the checklist below. It writes a test for every item that applies, and lists the others as "not applicable" with a reason in its report.

**TEST-015 [MUST]** Feature-specific cases come from the spec's scenarios. The agent adds any checklist item the spec missed and marks it "added" in the report.

**TEST-016 [MUST]** A limit is tested exactly at the limit and one step beyond it.

**TEST-017 [SHOULD]** Many values for the same rule use one data-driven test (`[Theory]` with `[InlineData]`) instead of copied tests.

### Edge Case Checklist

| Group | Items to consider | Test type |
| :--- | :--- | :--- |
| **Input values** | Missing required field. Empty string. Whitespace-only. Exactly at the maximum length, and one over. Zero, negative, and very large numbers. Wrong format (bad id, bad date). Unknown enum value. Special characters (quotes, `<script>`, `' OR 1=1 --`, Unicode, emoji). Extra unknown property (API-033). Empty body. Wrong JSON type. Wrong content type (`415`). | Unit (validators), flow |
| **Lists and paging** | Empty result. One item. First page and last page. A page beyond the last. Page number 0 or negative. Page size 0, the maximum, and one over. A sort key not on the allow-list. Search with no match. Search text containing `%` or `_`, treated as plain text. | Integration, flow |
| **Identity and access** | No token (`401`). Expired token. Wrong signature or audience. Valid token without the right policy (`403`). Another user's record (`404`, SEC-022). Disabled account. | Flow |
| **Data state** | Record not found. Already deleted. Duplicate create. Stale row version (`409`). The same `update` or `delete` sent twice (API-004). A state change that is not allowed (for example cancelling a cancelled order). | Unit, integration, flow |
| **Concurrency** | Two callers updating the same record. A double submit of `create`. | Integration |
| **Time** | Exactly at an expiry. One tick before it, and one tick after it. All with `FakeTimeProvider`. | Unit |
| **Limits and abuse** | The rate limit boundary (request N is allowed, request N+1 gets `429` with `Retry-After`). The lockout threshold. A body over the size limit. | Flow |
| **Failures** | A database or external service failure returns the safe error for its layer. Timeout, cancellation, retry, and rollback behavior is verified. Cancellation before a commit leaves no partial changes, and cancellation after a commit does not undo it. A request cancelled by the client is not treated as an unexpected `500` (API-011). | Unit, integration, flow |
| **Transactions** | A failure halfway through leaves no partial data (rollback in `ExecuteInTransactionAsync`). | Integration |
| **Information leaks** | Error responses have no stack trace, internal detail, password, hash, or secret (SEC-038). Tokens are delivered only through the authentication mechanism in the project profile (SEC-004, SEC-010) and never appear in logs. | Flow, integration |

---

## 4. Flow Tests (Whole Process)

A flow test sends real HTTP requests to the real application and a real database, and checks the response and what happened in the database. Flow tests live in `Api.Tests`.

**TEST-018 [MUST]** Flow tests start the real app with `WebApplicationFactory<Program>`. The Api project declares `public partial class Program;` so the test host can start it. Routing, authorization, rate limiting, controllers, validation, services, repositories, stored procedures, and the global exception handler are all real.

**TEST-019 [MUST]** Only the outside world is faked: email, SMS, external APIs, and the clock (`FakeTimeProvider`). The application's own services and repositories are never faked in a flow test.

**TEST-020 [MUST]** Flow tests use an isolated test database managed by a test fixture. When tests share a database that is reset between tests (Respawn), they run non-parallel or use independently isolated databases, so one test cannot reset or change another test's data. Each test creates its own data, and all work on that data finishes before the reset.

**TEST-021 [MUST]** Only `HttpClient` calls the app. A flow test never calls a service or controller directly. It may seed or read the database through a test helper.

**TEST-022 [MUST]** The main scenario of each feature, and each failure path that applies (`400`, `401`, `403`, `404`, `409`, or `422`), has a flow test. The test checks the status, the response contract, the database state, and any external side effects. A failed call does not leave unintended or inconsistent business changes. Changes that the rules require on failure (a failed-attempt counter, an audit record, a token revocation) are verified and not assumed absent, and a failed transaction is verified to roll back (DATA-020).

**TEST-023 [MUST]** Login-flow tests use the application's real authentication endpoints: credential check, token issue, refresh, and logout. Other authenticated tests use test-only credentials or correctly generated test tokens that fit the project's authentication mechanism, signed with a test-only key. Authentication and authorization tests never bypass the mechanism they are meant to verify, and production keys and secrets are never used. For cookie authentication, tests verify cookie issuance, replacement, deletion, and the HttpOnly, Secure, SameSite, and scope settings (SEC-016), and protected state-changing requests are tested against the approved CSRF mechanism (valid Origin/Referer + X-CSRF-Protection header, missing X-CSRF-Protection, disallowed Origin/Referer, and "null" origin).

**TEST-024 [MUST]** On a failure, the test checks the status code and the body: `application/problem+json` with a `traceId`, `ValidationProblemDetails` with the `errors` dictionary for validation errors, and no stack trace or internal detail (SEC-038). Required headers (`WWW-Authenticate`, `Allow`, `Retry-After`) are verified where they apply. A response that cannot have a body is not expected to contain `ProblemDetails`.

**TEST-025 [MUST]** The test host raises rate limits, except in tests that check the limit itself (SEC-013).

**TEST-026 [MUST]** Flow tests stay few and focused. Edge-case grids belong in unit and integration tests.

### Example

```csharp
[Fact]
public async Task Create_ThenGetById_ReturnsTheCreatedOrder()
{
    var created = await client.PostAsJsonAsync("api/v1/orders/create", validRequest);
    created.StatusCode.ShouldBe(HttpStatusCode.Created, "a valid create should return 201");

    var body = await created.Content.ReadFromJsonAsync<CreateOrderResponse>();
    body.ShouldNotBeNull();

    var fetched = await client.GetAsync($"api/v1/orders/{body.Id}");
    fetched.StatusCode.ShouldBe(HttpStatusCode.OK);
}
```

---

## 5. Naming, Structure, and Test Data

**TEST-027 [MUST]** Test classes are named `<ClassUnderTest>Tests` for unit and integration tests (for example `OrdersServiceTests`) and `<Feature>FlowTests` for flow tests (for example `CreateOrderFlowTests`). There is one test class per class under test, and the file name matches the class name.

**TEST-028 [MUST]** Test methods are named `Method_Condition_ExpectedResult`, for example `CreateAsync_WhenCustomerIsMissing_ThrowsNotFoundException`. Flow tests describe the journey, for example `Create_ThenGetById_ReturnsTheCreatedOrder`.

**TEST-029 [MUST]** Test folders mirror the source folders. A test for `Application/Orders/CreateOrder` lives in `Orders/CreateOrder` in the test project.

**TEST-030 [MUST]** Arrange, act, and assert are separated by blank lines. Tests have no "Arrange" or step comments (this follows `dotnet-coding-style.md`).

**TEST-031 [MUST]** A test proves one behavior. Several assertions are fine when they prove the same behavior. A test has no loops or `if` statements.

**TEST-032 [MUST]** When a feature spec gives its scenarios IDs, each test carries `[Trait("Scenario", "ORD-04")]`, so scenarios with no test can be found.

**TEST-033 [SHOULD]** Shouldly assertions carry a short reason where the check is not obvious, so a failure message explains itself.

**TEST-034 [MUST]** Test data uses realistic sample values. Placeholders such as "John Doe", "foo", and "example.com" are avoided (this follows `dotnet-coding-style.md`).

**TEST-035 [SHOULD]** Each test project has a `Builders/` folder. Objects used in many tests are created by a builder (for example `OrderBuilder`) with sensible defaults, and a test changes only the value it cares about.

**TEST-036 [MUST]** Each test creates its own data. There is no shared mutable static state. Random values use a fixed seed.

**TEST-037 [MUST NOT]** Tests contain real personal data or real secrets. Test passwords and keys are test-only values.

**TEST-038 [MUST]** Unit tests fake only boundaries: repositories, the Unit of Work, and external services. Domain objects and validators are always real.

**TEST-039 [MUST NOT]** Test methods use the `Async` suffix. This is an exemption from ARCH-024. The name follows TEST-028.

**TEST-040 [MUST NOT]** Test classes use `#region`. This is an exemption from ARCH-027.

---

## 6. Integration Tests (Real Database and Stored Procedures)

**TEST-041 [MUST]** Database integration tests manage Testcontainers and database resources through xUnit fixtures. The fixture applies the EF Core migrations, which also deploy the stored procedure scripts (DATA-032), so tests use the same deployment path as production. Each test has isolated database state: tests that share a database reset between tests run non-parallel, or use independently isolated databases. Test collections, assemblies, and simultaneous runs never reset or change another test's database state. Connections, containers, and fixtures are disposed when their lifecycle ends.

**TEST-042 [MUST NOT]** Integration tests connect to a development, staging, or production database. Connection strings and passwords in tests are test-only values.

**TEST-043 [MUST]** Each EF repository operation has a positive test (it works) and the negative tests that apply: not found returns nothing, a duplicate or constraint violation is rejected, and a stale row version gives the concurrency clash without overwriting a committed change. Infrastructure tests verify that persistence exceptions become Application exceptions (DATA-031). HTTP status codes are verified in `Api.Tests`, not in repository tests.

**TEST-044 [MUST]** Stored procedures are tested through the Dapper read repository, not as raw SQL, so the procedure, the mapping to the DTO, and the connection factory are proven together.

**TEST-045 [MUST]** Each stored procedure has these tests:
- positive: a normal result with columns mapped to the DTO, the first page, a middle page, and the last page
- negative: an empty result, a page beyond the last, a search with no match, search text with `%` or `_` treated as plain text, and the maximum page size

Test data holds at least two full pages plus one row, so paging is really tested.

**TEST-046 [MUST]** After a procedure runs, the table data is unchanged (DATA-002).

**TEST-047 [MUST]** Each procedure test carries `[Trait("StoredProcedure", "usp_Orders_GetPagedList")]` with the procedure name. An architecture test compares these traits with the files in `StoredProcedures/` and fails when a procedure has no test (the Check line of DATA-035).

**TEST-048 [MUST]** `ExecuteInTransactionAsync` commits when all steps succeed, and rolls back everything when one step throws. A single `SaveChangesAsync` is atomic. Each has a positive and a negative test.

**TEST-049 [MUST]** Migration tests check that the migrations apply to an empty database, and that the EF model has no pending changes compared with the migrations. The same test class runs the catalog checks listed in `dotnet-database.md` (primary keys, indexed foreign keys, text lengths, no floating-point columns).

---

## 7. Agent Conduct and Test Report

**TEST-050 [MUST]** The agent never says tests pass without running them. The report shows the command it ran and the result.

**TEST-051 [MUST NOT]** The agent deletes, skips (`Skip`, `[Ignore]`, commenting out), or loosens a failing test to make the build pass. It fixes the code, or reports why the test is wrong and which spec line or rule shows that.

**TEST-052 [MUST NOT]** Production code contains a branch or setting that exists only to make a test pass.

**TEST-053 [MUST NOT]** The agent hides a flaky test with retries or sleeps. A flaky test is investigated and reported.

**TEST-054 [MUST]** If tests cannot run (for example Docker is missing), the agent says so, names the test projects that did not run, and marks the task "not fully verified". It never reports that as passed.

**TEST-055 [MUST]** Fast projects run first (Domain, Application, Architecture), then Infrastructure and Api. A failure is fixed before the next group runs.

**TEST-056 [MUST]** Every task that adds or changes code ends with a test report in plain language. It contains:
1. What ran: the commands, and passed, failed, and skipped counts per test project.
2. Scenario coverage: each spec scenario and the test that proves it.
3. Positive and negative test counts per feature.
4. The edge case checklist: each group marked tested, not applicable (with a reason), or added beyond the spec.
5. Rules checked: the rule IDs that applied and the Check lines that ran.
6. Failures: for each one, the test name, what was expected, what happened, the cause in plain words, and the fix made or recommended.
7. What was not tested and why, plus any skipped or flaky test.
8. Coverage for Domain and Application, with a reason for any figure below 80%.

**TEST-057 [MUST]** Every number in the report comes from the actual run.

### Example

```
Test report: Create Order

Ran (dotnet test)
  Domain.Tests          18 passed
  Application.Tests     42 passed
  Architecture.Tests     9 passed
  Infrastructure.Tests  23 passed
  Api.Tests             11 passed

Scenarios: ORD-01 to ORD-05 covered. Positive 14, negative 21.
Edge cases: input, paging, access, data state, time tested.
  Concurrency tested (double submit). File upload not applicable (no upload).
  Added beyond the spec: ORD-E1 duplicate create, ORD-E2 stale row version.
Rules checked: ARCH-001 to ARCH-015, DATA-009, SEC-020, API-024.
Failures: none.
Not tested: payment gateway timeout (the gateway is not part of this task).
Coverage: Domain 94%, Application 88%.
```
