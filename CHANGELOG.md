# Changelog

Versions follow [Semantic Versioning](https://semver.org/).

## 1.0.0 - 2026-12-27

First versioned release. It contains the fixes from the December 2026 audit.

### API changes

- `PUT /api/jobs/{id}` requires `isActive` and `version`. Send back the `version` returned with the job; an outdated one gets 409.
- `PATCH /api/admin/users/{id}/status` requires `isActive`.
- Search text longer than 200 characters gets 400.

### Fixed: security

- Resume uploads are checked by content, stored with the detected type, and always downloaded rather than opened.
- Failed logins from one address no longer lock the account owner out elsewhere.
- Password hashing uses 600,000 PBKDF2 iterations. Older hashes are upgraded at the next login.
- Login takes the same work for unknown emails, so timing does not reveal which are registered.
- Internal framework errors return 500 with a generic message instead of 400 with their text.
- Cached data is cleared when the signed-in user changes.
- The API container runs as an unprivileged user.
- Packages with known vulnerabilities are updated or removed.

### Fixed: data

- Changing an application's status no longer writes back old copies of the applicant, job, and company.
- Two people editing the same job cannot overwrite each other.
- Company and account are created in one transaction, so a failed registration does not reserve the name.
- Salaries the database cannot store are rejected with a validation message.
- Different searches no longer share a cache entry, and a result read before a change is not served after it.

### Fixed: behavior

- Applying to one job no longer marks the next one as applied or keeps the chosen resume.
- A deactivated employer's jobs are closed to the public until the account is active again.
- Several open tabs no longer sign the user out when the session refreshes.
- Login and registration return to the job the visitor came from.
- A job with a minimum salary of zero can be edited.
- Resume links work from the browser when the stack runs in Docker Compose.
- `docker compose up --wait` returns only when the API accepts requests.
- A broker failure during consumer setup is retried instead of stopping the API.

### Performance

- A covering index for public search. With 20,000 jobs and 60 simulated users, the 95th percentile of uncached searches was 0.29 to 0.35 s with the index and 0.43 to 0.49 s without it, over three runs each.
- The total is counted only when a result page is full.

### Upgrading

Run the migration bundle before the new API; Docker Compose does this by itself. Two migrations are added: `AddJobRowVersion` and `AddJobSearchIndex`. Deploy the client and API together.
