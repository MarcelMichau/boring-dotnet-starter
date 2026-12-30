---
description: Follow a deployment from the reviewed revision through migrations and smoke tests.
---
# Deploy to Azure

Use a [configured workflow](github-actions.md) with the correct production gate or a dev-only workflow. Deployment provisions billable infrastructure and runs migrations. Review the [environment defaults](../reference/environments.md) and migration SQL before starting.

## 1. Choose the revision

[Run the tests](run-tests.md) on the revision you intend to deploy. In GitHub Actions, select **Deploy → Run workflow** and choose the reviewed branch. A push to `main` already starts Deploy, so check for an existing run first.

## 2. Follow the dev rollout

Open the dev job. Check Azure login and the role check first. The workflow runs the following as the deploy identity.

```sh
dotnet aspire deploy --environment dev --non-interactive
```

Follow the image build, infrastructure changes and migration job. Expect migrations to succeed before the API and Worker roll out. If the role check names a missing role, [rerun bootstrap](prepare-azure.md). If migration fails, inspect the job logs and database state before retrying. Correct shipped schema changes with a new migration.

## 3. Check readiness before promotion

After the rollout, `aspire deploy` starts `smoke-test` inside the environment in its `run-smoke-test` step. Expect it to succeed. It checks that `/health/ready` returns 200 and an unauthenticated request to a protected endpoint returns 401.

If it fails, use **Smoke test failed** in the generated `docs/runbooks.md` and [trace the request](investigate-a-request.md). A passing smoke test does not exercise your user roles. Check a real authenticated request from an allowed network too.

For production, review the revision, dev result and production target before approving the waiting job. Verify its own smoke test. For a temporary environment, plan [teardown](tear-down.md).
