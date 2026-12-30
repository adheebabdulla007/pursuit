# Local demo guide

## Start the full stack

From the repository root:

Windows PowerShell:

```powershell
Copy-Item .env.example .env
```

macOS or Linux:

```bash
cp .env.example .env
```

Start the stack:

```text
docker compose up --build -d --wait
```

Open [http://localhost:5173](http://localhost:5173).

The first build downloads the .NET, Node, SQL Server, Redis, RabbitMQ, Azurite, and Nginx images. Later starts reuse those layers.

If Docker reports a daemon connection error, start Docker Desktop or the Docker service and confirm `docker info` succeeds.

## Five-minute product flow

### 1. Create an employer

1. Open **Register**.
2. Choose **Employer**.
3. Enter a company name and account details.
4. Submit the form.

The browser receives HttpOnly access and refresh cookies. Public registration cannot create an administrator.

### 2. Post a job

1. Choose **Post a Job**.
2. Enter a title, description, location, salary range, and job type.
3. Submit and open the new job page.

Copy the job title for the job-seeker search.

### 3. Create a job seeker

1. Log out.
2. Register a second account with the default **Job Seeker** role.
3. Search for the job by its title.
4. Open the result.

### 4. Apply with a resume

Upload a real PDF or DOCX file of up to 5 MB and select **Apply for this role**. A renamed file of another type is rejected. The API stores the file in Azurite and commits the application plus a pending event in SQL Server. A background publisher delivers the event to RabbitMQ and retries safely if the broker is temporarily unavailable.

Local Compose intentionally disables SMTP because no provider account or verified
sender is configured. Email events are not consumed or falsely reported as sent.
For a real inbox demonstration, configure the documented `SmtpSettings` through
environment secrets and restart the API; never add credentials to this repository.

The RabbitMQ management page is available at [http://localhost:15672](http://localhost:15672). The local broker uses the standard development `guest` account.

### 5. Inspect the administrator view

Log out and sign in with the local administrator from `.env`:

```text
Email: admin@pursuit.local
Password: PursuitDevAdmin1!
```

Open **Admin** to view counts, page through users, and activate or deactivate an account. The API creates this account at startup when `ADMIN_BOOTSTRAP_ENABLED=true` and no administrator exists. If your `.env` predates these settings, copy the three `ADMIN_` lines from `.env.example` and run `docker compose up -d` again. When running the API from source, the same account comes from `appsettings.Development.json`. Production administrator creation is disabled by default.

## Automated browser journey

The Playwright test performs the employer and job-seeker flow without shared test data:

```powershell
Set-Location client
npm ci
npm run e2e:infra:up
npx playwright test
npm run e2e:infra:down
```

The test creates unique users and a unique job on each run. It also checks logout cookie removal and rejection of the old refresh token.

## Reset local data

```powershell
docker compose down -v
docker compose up --build -d --wait
```

Removing the volume deletes all local users, jobs, applications, and refresh tokens.
