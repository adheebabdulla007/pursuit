# Pursuit

[![CI](https://github.com/adheebabdulla007/pursuit/actions/workflows/ci.yml/badge.svg)](https://github.com/adheebabdulla007/pursuit/actions/workflows/ci.yml)

A multi-tenant job board: ASP.NET Core 10, React 19, SQL Server, Redis, RabbitMQ, and Azure Blob Storage. Employers post jobs and review applications, job seekers search and apply with a resume, and administrators manage accounts.

A portfolio project. It runs locally and is not deployed yet.

## Engineering highlights

- **Tenant isolation:** EF Core query filters plus service-level ownership checks
- **Sessions:** JWTs in HttpOnly cookies, rotating refresh tokens with reuse detection, revocation on deactivation
- **Request protection:** CSRF tokens with origin checks, login throttling
- **Reliable messaging:** transactional outbox, RabbitMQ publisher confirms, tracked email delivery
- **Operations:** migrations run as a separate job, production configuration is validated at startup
- **Testing:** integration tests against real containers, component tests, cross-browser end-to-end tests

## Architecture

Clean Architecture modular monolith (`Domain` ← `Application` ← `Infrastructure` ← `API`).

```mermaid
flowchart LR
    browser["React client"] --> api["ASP.NET Core API"]
    api -->|Application + event, one transaction| sql["SQL Server"]
    api --> redis["Redis"]
    api --> blob["Blob Storage / Azurite"]
    publisher["Outbox publisher"] --> sql
    publisher --> rabbitmq["RabbitMQ"]
    rabbitmq --> consumer["Email consumer"]
    consumer --> smtp["SMTP"]
```

Design decisions and failure behavior: [architecture notes](docs/architecture.md).

## Run

Requires Docker with Compose.

```powershell
Copy-Item .env.example .env        # macOS/Linux: cp .env.example .env
docker compose up --build -d --wait
```

Open [http://localhost:5173](http://localhost:5173). The [demo guide](docs/demo-guide.md) walks through the full flow, including the administrator sign-in. Email sending is disabled locally.

## Test

Requires the .NET SDK in [`global.json`](global.json), Node.js in [`.nvmrc`](.nvmrc), and Docker.

```powershell
dotnet test Pursuit.slnx

Set-Location client
npm ci
npm run lint
npm test
npm run build
npx playwright install chromium firefox webkit
npm run e2e:infra:up
npx playwright test
npm run e2e:infra:down
```

## Known limitations

- Email delivery is at least once, and failed deliveries are not replayed.
- `/health` does not check dependencies.
- Only login is rate limited. Resume content is not verified.
- Search uses SQL `Contains` with offset pagination and is not load-tested.

## License

[MIT](LICENSE)
