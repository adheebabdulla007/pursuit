# Portfolio roadmap

Remaining work, in priority order. SQL Server is the database.

## 1. Public demo

Deploy a resettable demo with synthetic data, HTTPS, restricted demo accounts, and no real resumes.

## 2. Readiness

Add readiness checks for SQL Server, Redis, RabbitMQ, and Blob Storage. Keep `/health` as liveness.

## 3. Resource controls

Rate-limit registration, refresh, and upload. Scan resumes for malware. Remove old refresh tokens and delivered outbox rows.

## 4. Notifications and audit

Configure a real SMTP provider, add replay for failed deliveries, and record administrator actions.

## 5. Query growth

Replace SQL `Contains` with full-text search, then add keyset pagination. The CI load test gives the baseline.
