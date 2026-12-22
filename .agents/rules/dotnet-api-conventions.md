# .NET API Conventions: Routes, Errors, Controllers, Swagger & JSON

**Applies to:** every controller, endpoint, request, and response the AI agent creates, changes, or reviews.
**Target:** .NET 10, C# 14.
**Read when:** the task creates or changes controllers, endpoints, routes, requests, responses, errors, or Swagger.

> Rule format, precedence, and conflict handling are defined at the top of `dotnet-architecture.md` and apply here.
> Layer and folder rules are in `dotnet-architecture.md`. Data access is in `dotnet-data-access.md`. Security is in `dotnet-security.md`. Code style is in `dotnet-coding-style.md`.
> Rules for one page or module belong in its feature spec. The project profile records choices such as the authentication method.

---

## 1. Routes, HTTP Methods, and Versioning

**API-001 [MUST]** Every route starts with `api/v{version}/` and uses URL segment versioning (for example `api/v1/orders`). A new API starts at `v1`. Versioning uses the official `Asp.Versioning` package.

**API-002 [MUST]** Routes name resources with plural nouns in lowercase kebab-case (`orders`, `order-items`). Every route that changes data ends with an action name: `create`, `update`, `delete`, or a business action such as `cancel`.

**API-003 [MUST]** Only `GET` and `POST` are used. `PUT`, `PATCH`, and `DELETE` are never used. `GET` reads and never changes state. A `GET` route has no query string and no body. Its only inputs are route parameters (for example `{id:guid}`).
*Check:* a code search finds no `[HttpPut]`, `[HttpPatch]`, or `[HttpDelete]`, and no `[FromQuery]`.

**API-004 [MUST]** A repeated `update` or `delete` call does not cause a second side effect (see SEC-031). The service defines what a repeat returns.

**API-005 [MUST]** A read that needs criteria (paging, search, filters, sorting) is a `POST` to a route named `list` or `search`, with the criteria in a JSON body (`PagedRequest`, DATA-027). Such a route never changes state.

**API-006 [MUST]** Route templates are constants in a central class (this follows the "no magic strings" rule in `dotnet-coding-style.md`). Controllers never contain a literal route string.

**API-007 [MUST]** Route parameters use strongly typed action parameters (for example `Guid id`). Route constraints (for example `{id:guid}`) are used only when needed for route matching, not as input validation. An invalid route parameter value on a matched endpoint returns `400 Bad Request` in the standard error format, and an unmatched route returns `404 Not Found`. An invalid value never reaches the service.

**API-008 [MUST]** A retired version is marked deprecated in code and documented with a removal plan (SEC-044). A breaking change means a new version.

### Example

```
GET   api/v1/orders/{id}            one order (route parameter only)
POST  api/v1/orders/list            paged list (JSON body)
POST  api/v1/orders/create          create
POST  api/v1/orders/{id}/update     update
POST  api/v1/orders/{id}/delete     delete
POST  api/v1/orders/{id}/cancel     business action
```

---

## 2. Status Codes and Errors

| Situation | Code |
| :--- | :--- |
| Read succeeded, or an action succeeded with a body | `200 OK` |
| `create` succeeded | `201 Created`, with the new id in the body |
| `update`, `delete`, or an action succeeded with nothing to return | `204 No Content` |
| Work was queued to run in the background (PERF-016) | `202 Accepted`, with an id to read the status |
| Bad input or failed validation | `400 Bad Request` |
| Not authenticated, or a failed credential check (SEC-012) | `401 Unauthorized` |
| Authenticated, but not allowed to use this function | `403 Forbidden` |
| Record missing, or the caller may not see it (SEC-022) | `404 Not Found` |
| The HTTP method is not allowed for the route | `405 Method Not Allowed` |
| The requested response format cannot be provided (when content negotiation is enforced) | `406 Not Acceptable` |
| The request body is over the size limit (SEC-029) | `413 Content Too Large` |
| The request body type is not supported (API-035) | `415 Unsupported Media Type` |
| Concurrency clash (DATA-031) or a state conflict such as a duplicate | `409 Conflict` |
| A business rule is broken | `422 Unprocessable Entity` |
| Rate limit exceeded (SEC-013) | `429 Too Many Requests` with `Retry-After` |
| Unexpected failure | `500 Internal Server Error` |
| The service is temporarily unavailable | `503 Service Unavailable` |

**API-009 [MUST]** Responses use the status codes in the table above. When the HTTP protocol or ASP.NET Core middleware requires another standard status code, it keeps its standard meaning and is documented in OpenAPI. Custom or invented status codes are not used.

**API-010 [MUST]** Every error that has a body uses `ProblemDetails` (`application/problem+json`) with `type`, `title`, `status`, `detail`, and a `traceId`. Validation errors use `ValidationProblemDetails` with an `errors` dictionary that maps each field name to an array of messages. Framework-generated errors use the same format wherever a body can be written, keeping their original status code and required headers. Successful responses are not wrapped: the DTO itself is the body.

**API-011 [MUST]** One global exception handler (`IExceptionHandler`) turns exceptions into the standard error response. The mapping from exception type to status code lives only there, in the Api layer:
- validation failure: `400`
- not found: `404`
- forbidden: `403`
- conflict or concurrency clash: `409`
- Domain rule broken: `422`
- anything else: `500`

Framework-generated errors (model binding and invalid JSON, authentication and authorization failures, unmatched routes, unsupported methods or media types, and rate limiting) are handled through ASP.NET Core configuration or middleware, use the standard error format wherever a body can be written, and keep their original status code and required headers. A request that is cancelled because the client disconnected is not treated as an unexpected `500`.

Controllers contain no `try/catch` that maps exceptions to responses. Services throw typed exceptions. Domain exceptions live in Domain. Not-found, forbidden, conflict, and validation exceptions live in Application. Infrastructure exceptions are translated into Application exceptions before they reach the Api (DATA-031). Domain and Application do not depend on HTTP status codes, `ProblemDetails`, or Api types.

**API-012 [MUST]** Every `ProblemDetails` and `ValidationProblemDetails` `detail` (and `title`) across `IExceptionHandler`, `UseStatusCodePages`, middleware, filters, and authentication or rate-limiter handlers comes from central message constants (such as `ApiErrorMessages` or feature message constants), never from inline literals or raw exception messages. A `500` always returns a generic message and logs the real error on the server (SEC-038).

**API-013 [MUST]** The `traceId` in an error response is the same id written to the server log.

**API-014 [MUST]** A successful `create` returns `201` with the new id in the body, and a `Location` header when the created resource has a retrieval endpoint. A successful `update`, `delete`, or business action returns `204`, or `200` when the spec requires a body. Work accepted for background processing returns `202 Accepted` with a reference to its status (PERF-016). A `204` response has no body.

---

## 3. Controllers

**API-015 [MUST]** Every controller inherits `ControllerBase` and has `[ApiController]` and a route constant (API-006). Every endpoint has an effective authorization policy, or is explicitly marked `[AllowAnonymous]` when the spec requires anonymous access (SEC-020). A controller that has both protected and anonymous endpoints does not use controller-level `[AllowAnonymous]`: anonymous access is declared on the specific actions. Every endpoint has a rate limit policy (SEC-013), set on the controller, the action, or globally.
*Check:* an architecture test fails if a controller lacks `[ApiController]`. Authorization and rate limiting tests confirm that protected endpoints are not anonymous by accident and that the intended policies apply.

**API-016 [MUST]** A controller action calls one service method and returns its result. Controllers contain no business logic, no data access, no mapping beyond passing DTOs, no `try/catch` (API-011), and no `IUnitOfWork` (DATA-021).
*Check:* an architecture test fails if an Api controller depends on a repository, `IUnitOfWork`, or an Infrastructure type.

**API-017 [MUST]** Action inputs are typed route parameters and at most one request DTO from the JSON body (`[FromBody]`). `[FromQuery]` is not used, and business data is not read from headers. Authorization, CSRF, and correlation headers are handled as the security rules and the spec define. `[FromForm]` and `multipart/form-data` are used only for file uploads or form requests the spec requires. Any other non-JSON request format must be required by the spec and documented in OpenAPI.

**API-018 [MUST]** Every request DTO has a validator in its feature folder in Application. The service runs the validator before any other work and throws a `ValidationException`, which the global handler turns into a `400` with the `errors` list. Controllers never validate. The validator library is **FluentValidation**.

**API-019 [MUST]** Every action takes a `CancellationToken` and passes it to the service.

**API-020 [MUST]** An action that returns a DTO returns `ActionResult<TResponse>`. An action with no response body returns `IActionResult` or another suitable result type, and `NoContent()` for `204`. An action that returns a file or another specialized response uses the result type for it. Action names match the route: `GetById`, `List`, `Search`, `Create`, `Update`, `Delete`, or the business action name (for example `Cancel`). They have no `Async` suffix (ARCH-025).

**API-021 [MUST]** A malformed body (invalid JSON or wrong types) returns `400` in the same `ProblemDetails` shape, with a `traceId`.

### Example

```csharp
[ApiController]
[Authorize(Policy = Policies.OrdersManage)]
[EnableRateLimiting(RateLimitPolicies.Default)]
[Route(Routes.Orders)]
public sealed class OrdersController(IOrdersService ordersService) : ControllerBase
{
    [HttpPost(Routes.Create)]
    public async Task<ActionResult<CreateOrderResponse>> Create(
        CreateOrderRequest request, CancellationToken cancellationToken)
        => StatusCode(StatusCodes.Status201Created,
            await ordersService.CreateAsync(request, cancellationToken));
}
```

---

## 4. Swagger and OpenAPI

**API-022 [MUST]** Every API project generates an OpenAPI document and serves Swagger UI. They are available in Development only (SEC-037). If a project needs them elsewhere, the project profile says so and the endpoints require authentication. When the packages are set up, their versions are checked for .NET 10 compatibility (SEC-052).

**API-023 [MUST]** There is one OpenAPI document per API version (API-001), with a title, the version number, and a description taken from the project profile. A deprecated version is marked deprecated.

**API-024 [MUST]** Every action declares its success response (with its DTO when a body is returned) and any action-specific business or auth error statuses (such as 401, 404, 409, or 422) using [ProducesResponseType] or equivalent OpenAPI metadata. Cross-cutting error responses (400 ValidationProblemDetails for [FromBody], 401/403 for [Authorize], 403 for CSRF, 413, 415, 429, and 500) are added centrally through an IOpenApiOperationTransformer and MUST NOT be repeated on individual controller actions. Validation errors are documented as ValidationProblemDetails, and other errors as ProblemDetails with application/problem+json. JSON bodies declare application/json. File uploads, downloads, and other approved formats declare their real media type. A 204 response declares no body.

**API-025 [MUST]** When the project uses JWT bearer authentication, Swagger UI has a Bearer security scheme, so the "Authorize" button works. Endpoints marked `[AllowAnonymous]` show no lock.

**API-026 [MUST]** The XML documentation file is enabled in the Api project, so existing `<summary>` text appears in Swagger. Summaries are written only where the name and signature do not already explain the action (this follows `dotnet-coding-style.md`). No extra comments are added just for Swagger.

**API-027 [MUST NOT]** Swagger examples or default values contain real secrets, real personal data, or placeholders such as "string". Examples use realistic sample values.

**API-028 [MUST]** The OpenAPI document always matches the real endpoints (SEC-044).
*Check:* an API test generates the document and fails if it cannot be built, or if any operation has no success response declared.

---

## 5. Request and Response Conventions

**API-029 [MUST]** JSON uses `System.Text.Json` only, with `camelCase` property names and enums written as strings (for example `"status": "Shipped"`). The settings are configured in one place.

**API-030 [MUST]** Dates and times are `DateTimeOffset` in UTC, written in ISO 8601 (`2026-12-14T10:30:00Z`). A date with no time uses `DateOnly`. Code gets the current time from `TimeProvider`, never from `DateTime.Now` or `DateTime.UtcNow` directly.
*Check:* a code search finds no `DateTime.Now` or `DateTime.UtcNow` outside the `TimeProvider` registration.

**API-031 [MUST]** Every response property is always present. A missing value is `null` and is not left out. A collection is never `null`: it is an empty array.

**API-032 [MUST]** Money and other exact numbers use `decimal`, never `double` or `float`.

**API-033 [MUST]** A request body with a property the DTO does not define is rejected with `400`, in the standard error shape. This supports the mass assignment rule (SEC-024).

**API-034 [MUST]** Paging uses fixed field names:
- request: `pageNumber` (starts at 1), `pageSize`, `searchText`, `sortBy`, `sortDirection` (`asc` or `desc`)
- response: `items`, `totalCount`, `pageNumber`, `pageSize`

These match `PagedRequest` and `PagedResult<T>` (DATA-027).

**API-035 [MUST]** Request bodies and successful response bodies use `application/json`. Error bodies use `application/problem+json` (API-010). File uploads, downloads, and other non-JSON formats that the spec requires use their documented media types. An unsupported request body type gets `415 Unsupported Media Type` (SEC-042). A request without a body is not rejected for lacking a `Content-Type` header, and a response without a body, such as `204`, declares no content type.
