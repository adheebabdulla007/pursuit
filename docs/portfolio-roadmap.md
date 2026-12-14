# Portfolio roadmap

Remaining work, in priority order. SQL Server is the database.

## 1. Public demo

Deploy a resettable demo with synthetic data, HTTPS, restricted demo accounts, and no real resumes.

## 2. Readiness

Add readiness checks for SQL Server, Redis, RabbitMQ, and Blob Storage. Keep `/health` as liveness.

## 3. Resource controls

Limit search text and request bodies, verify resume file content, and rate-limit registration, refresh, and upload.

## 4. Notifications and audit

Configure a real SMTP provider, add replay for failed deliveries, and record administrator actions.

## 5. Query growth

Measure query plans with a documented data set, then add indexes, keyset pagination, or full-text search as needed.
