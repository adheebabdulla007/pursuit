# Reliable application submission and notifications

## Intent and limits

Pursuit must remain a SQL Server, ASP.NET Core, RabbitMQ, Redis, and blob-storage application. A job seeker must not receive a failed submission merely because RabbitMQ is temporarily unavailable after SQL Server has committed the application. Application notifications must be sent through configurable SMTP rather than written only to logs. Local and automated tests must demonstrate the failure boundaries. A real provider account and verified sender do not yet exist, so live inbox delivery cannot be asserted until they are supplied outside the repository.

This design addresses application-submitted events and their two notification emails. It does not move the project to PostgreSQL, add a hosted service, or claim exactly-once SMTP delivery.

## Current failure

`ApplicationService.ApplyAsync` calls `IApplicationRepository.AddAsync`, which saves the application, and then calls `IMessagePublisher.PublishAsync`. If RabbitMQ rejects or loses the connection, the request fails after the application already exists. A retry then encounters the duplicate-application rule. `ApplicationSubmittedConsumer` currently acknowledges messages after logging the intended email text; it does not deliver mail.

## Chosen approach

Use a SQL Server transactional outbox. A single database transaction saves the application and a pending `ApplicationSubmitted` event. A hosted publisher claims pending rows, publishes persistent messages to the existing RabbitMQ exchange and queue with publisher confirmation, then marks rows delivered. A broker failure leaves the row pending for a later retry. A committed application returns success even when RabbitMQ is down.

The consumer sends the applicant and employer notices through an SMTP transport configured from environment or secret-store settings. Production startup rejects absent or unsafe SMTP configuration. Credentials are never stored in tracked source or logged. The local Docker configuration may omit SMTP; in that mode notification delivery is explicitly unavailable, not represented as successfully sent.

## Data and component boundaries

- The outbox table stores a stable event ID, event type, serialized payload, creation time, next-attempt time, attempt count, lease owner and expiry, delivered time, and bounded last-error metadata. The payload contains only fields the existing consumer needs. It is treated as sensitive because it contains names and email addresses.
- The application repository exposes one atomic operation for adding the application and its outbox event. The service builds the event before calling that operation. A failure before commit saves neither record; a failure after commit is recovered from the outbox.
- The publisher uses a bounded batch and SQL Server claim/lease operation so two API instances cannot work the same row concurrently during normal operation. Expired leases are reclaimable after a crash. Retries use bounded backoff; repeated failures remain visible as undelivered rows rather than being silently discarded.
- RabbitMQ messages carry the stable event ID. The consumer acknowledges only after processing. A small delivery ledger keyed by event ID and notification recipient suppresses normal redeliveries after a successful send. If SMTP accepts a message and the process crashes before the ledger commit, a duplicate email is still possible; exactly-once delivery across SMTP and SQL Server is not claimed.
- SMTP uses authenticated TLS with configured host, port, sender address and credentials. Tests use a controlled SMTP server; a real provider account and verified sender are required for a live-delivery test. The API must not silently fall back to log-only email in production.

## Failure behavior

- SQL Server unavailable: application submission fails without a success response or event claim.
- RabbitMQ unavailable: submission succeeds after the SQL transaction; the outbox retries and exposes pending/error state to operators.
- Publisher crash or timeout: lease expiry permits replay. Publisher confirmation and stable event IDs make replay observable and safe for the consumer.
- SMTP unavailable: the consumer does not acknowledge a notification as delivered; retries are bounded and the failed state remains inspectable. Logs exclude message bodies, credentials, and recipient addresses.
- Duplicate application requests remain constrained by the existing applicant/job uniqueness rule. The API must return a clear duplicate response without creating another event or resume blob.

## Verification and acceptance

1. Integration tests prove application and event are committed together and neither is committed when the SQL transaction fails.
2. Broker-outage tests prove an application response remains successful, a pending event survives restart, and subsequent publishing delivers it once the broker recovers.
3. Concurrent-worker and duplicate-message tests prove one claimed outbox row per lease and no normal duplicate notifications.
4. SMTP tests verify sender, recipients, subject, body, TLS/auth configuration, transient failure, and that no credentials or personal email contents enter logs.
5. Existing tenant-isolation, duplicate-application, upload, authentication, and full browser suites remain green. The intermittent WebKit title-loss failure is investigated and resolved separately; it is not masked by retrying a failed form submission.
6. Local Compose and migration tests prove the new SQL Server migration applies cleanly, startup and restart succeed, and health checks distinguish API liveness from dependencies required for readiness.
7. A real SMTP inbox-delivery check remains an explicit release gate until the user supplies a provider account and verified sender through secure configuration. Passing automated SMTP tests does not satisfy that gate.

## Rejected alternatives

- Keep publishing immediately after SQL save: retains the demonstrated split-brain failure.
- Remove RabbitMQ and send SMTP in the request: changes the current messaging design and makes an external mail outage fail submissions.
- Claim exactly-once email: SMTP and SQL Server do not share a transaction, so that guarantee cannot be made honestly.
