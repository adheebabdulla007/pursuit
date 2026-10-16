# Reliable Application Notifications Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make application submission durable across RabbitMQ outages and replace log-only notices with configurable SMTP delivery.

**Architecture:** Save an application and its `ApplicationSubmitted` event in one SQL Server transaction. A leased background publisher sends pending events to RabbitMQ with confirms; the consumer sends two SMTP notices with SQL-backed delivery records to avoid ordinary duplicate sends.

**Tech Stack:** .NET 10, EF Core 10, SQL Server 2022, RabbitMQ.Client 7.2.1, MailKit 4.18.1, xUnit/Testcontainers, Docker Compose, Playwright.

**Spec:** `docs/superpowers/specs/2026-10-16-pursuit-reliable-application-notifications-design.md`

## Global Constraints

- Keep SQL Server, ASP.NET Core, RabbitMQ, Redis, and blob storage; do not introduce PostgreSQL.
- A committed application succeeds despite a temporary RabbitMQ outage.
- Never store SMTP credentials in tracked files or log credentials, addresses, or message bodies.
- Production startup rejects absent or unsafe SMTP configuration. Live inbox delivery remains unverified until a provider account and verified sender are supplied.
- Guarantee at-least-once delivery with normal redelivery suppression, not exactly-once SMTP delivery.

## Review Focus

- A broker outage between SQL commit and publish must return success with one pending event; Task 1 and Task 2 test it.
- Two publisher instances claiming the same row must not publish concurrently; Task 2 tests the lease claim.
- A crash after SMTP acceptance but before the delivery record commits can duplicate mail; Task 3 records and tests the normal redelivery boundary and documents this residual window.
- Malformed broker payloads and missing recipient addresses must not crash or hot-loop the consumer; Task 3 tests both.
- A production SMTP endpoint that offers no TLS must be rejected rather than downgraded; Task 4 tests startup validation and Task 3 tests transport behavior.

---

### Task 1: Atomic application and outbox persistence

**Files:**
- Create: `src/Pursuit.Infrastructure/Persistence/OutboxMessage.cs`
- Create: `src/Pursuit.Infrastructure/Persistence/Configurations/OutboxMessageConfiguration.cs`
- Modify: `src/Pursuit.Infrastructure/Persistence/AppDbContext.cs`
- Modify: `src/Pursuit.Application/Interfaces/IApplicationRepository.cs`
- Modify: `src/Pursuit.Application/Messages/ApplicationSubmittedMessage.cs`
- Modify: `src/Pursuit.Application/Services/ApplicationService.cs`
- Modify: `src/Pursuit.Infrastructure/Persistence/Repositories/ApplicationRepository.cs`
- Generate: one EF Core SQL Server migration and model snapshot under `src/Pursuit.Infrastructure/Persistence/Migrations/`
- Test: `tests/Pursuit.IntegrationTests/Applications/ApplicationOutboxTests.cs`

**Interfaces:**
- Produces: `IApplicationRepository.AddWithSubmissionEventAsync(Application application, ApplicationSubmittedMessage message, CancellationToken cancellationToken = default)`; `ApplicationSubmittedMessage.EventId` is a stable `Guid` equal to its outbox row ID.
- Consumes: existing eligibility checks, applicant/job/tenant lookup, SQL Server EF context.

- [ ] **Step 1: Write failing integration tests** asserting one application and one pending event after successful submission; no application/event after an injected SQL commit failure; one event on duplicate submission; no RabbitMQ call on the request path.
- [ ] **Step 2: Run** `dotnet test tests/Pursuit.IntegrationTests/Pursuit.IntegrationTests.csproj --filter FullyQualifiedName~ApplicationOutboxTests` with Docker access; expect failure at the absent atomic operation.
- [ ] **Step 3: Add** the outbox entity/configuration and migration. Use a unique event ID, indexed `NextAttemptAtUtc`/`DeliveredAtUtc` and bounded error text; persist the application and serialized message in one `SaveChangesAsync` transaction through the new repository method.
- [ ] **Step 4: Move** message construction ahead of persistence in `ApplicationService.ApplyAsync`; remove direct `IMessagePublisher` use from the submission path and retain duplicate enforcement.
- [ ] **Step 5: Re-run** the focused tests and migration-bundle build; expect all focused tests to pass and a clean SQL Server migration.
- [ ] **Step 6: Commit** only Task 1 files with `feat: persist application events atomically`.

### Task 2: Leased RabbitMQ outbox publisher

**Files:**
- Create: `src/Pursuit.Infrastructure/Messaging/OutboxPublisher.cs`
- Create: `src/Pursuit.Infrastructure/Persistence/OutboxStore.cs`
- Modify: `src/Pursuit.Infrastructure/Messaging/RabbitMqPublisher.cs`
- Modify: `src/Pursuit.Infrastructure/DependencyInjection.cs`
- Test: `tests/Pursuit.IntegrationTests/Messaging/OutboxPublisherTests.cs`

**Interfaces:**
- Consumes: `OutboxMessage` and `ApplicationSubmittedMessage.EventId` from Task 1.
- Produces: `OutboxStore.ClaimBatchAsync(int batchSize, string leaseOwner, DateTime utcNow, CancellationToken cancellationToken)` and `OutboxStore.MarkDeliveredAsync(Guid eventId, string leaseOwner, CancellationToken cancellationToken)`; `OutboxPublisher` is a hosted service.

- [ ] **Step 1: Write failing tests** for broker outage after SQL commit, restart recovery, one-row/one-owner atomic claim across two workers, expired-lease reclaim, publisher confirmation failure, and bounded retry/backoff.
- [ ] **Step 2: Run** `dotnet test tests/Pursuit.IntegrationTests/Pursuit.IntegrationTests.csproj --filter FullyQualifiedName~OutboxPublisherTests` with Docker access; expect failures before the worker exists.
- [ ] **Step 3: Implement** a SQL Server atomic claim using update/output under row locks, a short lease, bounded batches, attempt count, and `NextAttemptAtUtc`. Do not hold a SQL transaction open while waiting on RabbitMQ.
- [ ] **Step 4: Configure** RabbitMQ publisher confirms and mandatory routing in `RabbitMqPublisher`; mark delivered only after broker confirmation. Keep failed rows and a bounded error classification for inspection; never log serialized payload or personal data.
- [ ] **Step 5: Re-run** focused tests, then the full backend suite; expect all to pass.
- [ ] **Step 6: Commit** Task 2 files with `feat: retry outbox publication safely`.

### Task 3: SMTP delivery and duplicate suppression

**Files:**
- Create: `src/Pursuit.Infrastructure/Messaging/IEmailSender.cs`
- Create: `src/Pursuit.Infrastructure/Messaging/SmtpEmailSender.cs`
- Create: `src/Pursuit.Infrastructure/Persistence/NotificationDelivery.cs`
- Create: `src/Pursuit.Infrastructure/Persistence/Configurations/NotificationDeliveryConfiguration.cs`
- Modify: `src/Pursuit.Infrastructure/Persistence/AppDbContext.cs`
- Modify: `src/Pursuit.Infrastructure/Messaging/ApplicationSubmittedConsumer.cs`
- Modify: `src/Pursuit.Infrastructure/Pursuit.Infrastructure.csproj`
- Modify: `src/Pursuit.Infrastructure/DependencyInjection.cs`
- Generate: one EF Core SQL Server migration and model snapshot under `src/Pursuit.Infrastructure/Persistence/Migrations/`
- Test: `tests/Pursuit.IntegrationTests/Messaging/ApplicationEmailDeliveryTests.cs`

**Interfaces:**
- Consumes: stable `EventId` from Task 1 and existing RabbitMQ queue.
- Produces: `IEmailSender.SendAsync(string recipient, string subject, string body, CancellationToken cancellationToken)`; a delivery record unique on `(EventId, RecipientKind)` with `Pending`, `Sent`, or `Failed` state.

- [ ] **Step 1: Write failing tests** asserting two distinct notice contents reach a controlled SMTP server; redelivery skips recipients already marked sent; missing recipient is recorded as failed; malformed JSON is rejected without crashing; an SMTP outage records failure and does not spin in an immediate requeue loop.
- [ ] **Step 2: Run** `dotnet test tests/Pursuit.IntegrationTests/Pursuit.IntegrationTests.csproj --filter FullyQualifiedName~ApplicationEmailDeliveryTests` with Docker access; expect failures from log-only behavior.
- [ ] **Step 3: Add** MailKit 4.18.1; implement `SmtpEmailSender` using required STARTTLS or TLS-on-connect (never opportunistic downgrade), authentication, cancellation, and no protocol/content logging.
- [ ] **Step 4: Replace** consumer log-only handling with two delivery records and SMTP sends. Commit each successful recipient status after send. Retry transient SMTP failures at 5, 10, 20, and 30 seconds, then retain a failed delivery record and acknowledge the broker message; never mark it sent. Acknowledge only after durable processing state is recorded, and skip recipients already marked sent on redelivery.
- [ ] **Step 5: Re-run** focused tests and the full backend suite; expect all to pass. Document the irreducible crash-after-send duplicate window.
- [ ] **Step 6: Commit** Task 3 files with `feat: deliver application emails through SMTP`.

### Task 4: Configuration, operations, and full-system verification

**Files:**
- Modify: `src/Pursuit.API/Configuration/StartupConfigurationValidator.cs`
- Modify: `docker-compose.yml`
- Modify: `docker-compose.e2e.yml`
- Modify: `docs/production-configuration.md`
- Modify: `docs/demo-guide.md`
- Test: `tests/Pursuit.IntegrationTests/Configuration/StartupConfigurationValidatorTests.cs`
- Test: `tests/Pursuit.IntegrationTests/Deployment/ComposeMigrationBoundaryTests.cs`

**Interfaces:**
- Consumes: SMTP sender, outbox publisher, and delivery ledger from Tasks 1-3.
- Produces: documented `SmtpSettings__Enabled`, `__Host`, `__Port`, `__Security`, `__Username`, `__Password`, and `__FromAddress`; production requires enabled SMTP and rejects missing credentials or non-TLS security.

- [ ] **Step 1: Write failing configuration and Compose tests** for production missing SMTP values, plaintext SMTP, empty sender, no secrets in tracked Compose, and clean SQL migration/restart.
- [ ] **Step 2: Run** the focused tests; expect failures from absent SMTP validation.
- [ ] **Step 3: Wire** environment-only SMTP settings, explicit local-disabled behavior (do not start the consumer; retain broker messages), startup validation, retry/backlog observability, and operator documentation. Do not add real credentials or claim live delivery.
- [ ] **Step 4: Run** `dotnet test Pursuit.slnx`, frontend lint/unit/build, `docker compose up --build -d --wait`, `docker compose -f docker-compose.e2e.yml up --build -d --wait`, and the full Playwright matrix with Docker access; require green results or record exact blockers.
- [ ] **Step 5: Re-run** the NuGet vulnerability check, inspect the built API image for environment settings, verify localhost-only development ports and queue/Redis/blob behavior, and review the final diff for credential and PII leaks.
- [ ] **Step 6: Commit** Task 4 files with `docs: configure reliable notification delivery` only after its checks pass; leave live SMTP delivery marked unverified until provider credentials exist.
