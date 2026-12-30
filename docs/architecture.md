# Architecture notes

## System boundary

Pursuit is a modular monolith. One ASP.NET Core process owns the HTTP API, the outbox publisher, and, when SMTP is enabled, the email consumer. SQL Server is the source of truth. Redis holds disposable search results, Blob Storage holds resumes, and RabbitMQ carries application-submitted events.

```mermaid
flowchart TB
    Browser[React browser client]
    API[ASP.NET Core API]
    Auth[Authentication and CSRF middleware]
    App[Application services]
    SQL[(SQL Server)]
    Redis[(Redis cache)]
    Blob[(Blob Storage)]
    Rabbit[(RabbitMQ)]
    Consumer[Application event consumer]
    Migration[One-time migration job]

    Browser -->|HttpOnly cookies + CSRF header| API
    API --> Auth
    Auth --> App
    App --> SQL
    App --> Redis
    App --> Blob
    SQL --> Publisher[Outbox publisher]
    Publisher --> Rabbit
    Rabbit --> Consumer
    Consumer --> SMTP[SMTP provider]
    Migration --> SQL
```

This shape keeps deployment and debugging manageable for one developer. The project boundaries still make database, cache, messaging, and file-storage code replaceable without moving each concern into its own service.

## Backend project boundaries

```mermaid
flowchart LR
    API[Pursuit.API] --> Application[Pursuit.Application]
    API --> Infrastructure[Pursuit.Infrastructure]
    Infrastructure --> Application
    Infrastructure --> Domain[Pursuit.Domain]
    Application --> Domain
```

`Pursuit.Domain` contains entities and enums. It has no dependency on ASP.NET Core, EF Core, or a message broker.

`Pursuit.Application` owns use cases and interfaces. Services receive repository, cache, storage, and publisher interfaces through dependency injection.

`Pursuit.Infrastructure` implements those interfaces with EF Core, SQL Server, Redis, RabbitMQ, PBKDF2 password hashing, and Azure Blob Storage.

`Pursuit.API` is the composition root. It configures authentication, CORS, antiforgery protection, middleware, controllers, and startup checks.

## Authentication flow

```mermaid
sequenceDiagram
    participant B as Browser
    participant A as API
    participant D as SQL Server

    B->>A: GET /api/auth/csrf
    A-->>B: CSRF cookie + request token
    B->>A: POST /api/auth/login + CSRF token
    A->>D: Verify user and account state
    A->>D: Store hashed refresh token
    A-->>B: Access and refresh HttpOnly cookies
    B->>A: POST /api/auth/refresh
    A->>D: Lock token owner and rotate token
    A-->>B: Replacement cookies
```

Access tokens live for at most 15 minutes and carry the user role, tenant ID, and security version. Each authenticated request checks those claims against current account state. Deactivating a user or tenant therefore blocks an otherwise valid token.

Refresh tokens are random values. SQL Server stores only their SHA-256 hashes. Rotation runs under a database transaction and locks the user row, which stops two requests from successfully rotating the same session at once. Reuse of an old token revokes all refresh tokens for that user.

## Tenant boundary

Employer users belong to a tenant. Jobs and applications carry a tenant ID. The current tenant comes from validated identity claims.

The boundary is enforced in two places:

1. EF Core query filters restrict ordinary tenant-scoped queries.
2. Application services check ownership before writes and sensitive reads.

Authentication and administrator queries use narrow `IgnoreQueryFilters` paths because they must locate users before a tenant context exists. Those calls live in named repository methods so a code review can find them.

## Job search and cache

The API builds a cache key from a version, the escaped search filters, and the page values. A cache miss executes the SQL query and stores the result for five minutes. A job write or a change to an employer's account renews the version, which retires every stored result at once. The version is read before the database, so a search that overlaps a write cannot store its old result as current.

A job is public while it is open, its company is active, and at least one employer account of that company is active. That check bypasses the user query filter, which would otherwise hide every employer from visitors.

Redis failure is treated as a cache miss. The SQL database remains authoritative, and cache exceptions are logged rather than returned to the browser.

Current SQL search uses `Contains` and offset pagination. Search text is limited to 200 characters. A covering index supplies the search order and the filtered columns, and the total is counted only when the page is full. CI measures this with 20,000 jobs across 500 companies. The text comparison itself still reads every open job, so full-text search is the next step for larger data.

## Application submission

```mermaid
sequenceDiagram
    participant B as Browser
    participant A as API
    participant S as Blob Storage
    participant D as SQL Server
    participant P as Outbox publisher
    participant R as RabbitMQ

    B->>A: POST resume + job ID
    A->>S: Store resume
    A->>D: Insert application + outbox event (one transaction)
    A-->>B: Application response
    P->>D: Claim pending event
    P->>R: Publish with confirmation
    P->>D: Mark delivered
```

The resume type is decided from the file content, not from the name or type the browser sends. Employers download it through a signed link that is valid for 15 minutes.

SQL Server has a unique index on `(JobId, ApplicantId)`, so concurrent requests cannot create duplicate applications.

The application and its event are committed together, so a broker outage does not fail the request or lose the event. The publisher retries with backoff. Delivery is at least once; per-recipient records suppress ordinary duplicate emails.

## Concurrent job edits

Every job has a SQL Server `rowversion`. The API returns it as `version`, and an update must send it back. The `UPDATE` statement compares it, so there is no gap between checking and saving. An outdated version gets 409 and the user is asked to reload.

## Startup and deployment

Startup validates required settings before administrator creation or hosted consumers run. Production rejects development credentials and insecure SQL or Blob settings. Data Protection keys must live in a shared directory when multiple instances serve browser requests.

CI builds a Linux EF Core migration bundle and verifies it against empty and current databases. A one-time deployment job runs that bundle before API rollout. The normal API process never calls `MigrateAsync`, so replicas can use a database identity without schema-alteration permissions. A failed migration exits non-zero and blocks dependent API startup in Docker Compose.

## Failure behavior

| Dependency | Current behavior |
| --- | --- |
| SQL Server | Migration job blocks rollout; an API request fails if connectivity is lost after deployment |
| Redis | Cache operations log the error and fall back to SQL |
| RabbitMQ unavailable | Applications still save; events wait in the outbox and are retried |
| SMTP unavailable | Bounded retries, then the delivery is recorded as failed |
| Blob Storage | Resume upload or download fails |
| Data Protection key ring | Production startup fails when the configured directory is missing |

`/health` currently proves that the process can answer HTTP. Separate readiness checks for required dependencies are still planned.

## Why a modular monolith

The job board has one small team and one transactional data model. A modular monolith keeps local setup, transactions, tests, and deployment easier to reason about. Redis, RabbitMQ, and Blob Storage still provide concrete examples of external dependency handling.

Service extraction would make sense when a boundary needs independent ownership, release timing, or load characteristics. Splitting the current code into services before those pressures appear would add network and operational failure modes without solving a measured problem.
