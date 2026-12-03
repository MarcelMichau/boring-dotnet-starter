# Runbooks

One section per alert, plus the operational settings people change in Azure. Alert descriptions link here
(`docs/runbooks.md#<alert>`).

## Runtime settings

Runtime settings are values people change in App Configuration without a deploy. They are unlabelled key-values under
`Runtime:` in each environment's store, changed by App Configuration Data Owners (dev: the team, from a laptop; prod: the
ops group, from a network connected to the prod VNet). Deployments never write them, and a revision rollback doesn't
roll them back. A missing key means the code default. The App Configuration audit log (`AACAudit` table) records who
changed what.

Every runtime setting is listed here. Add a row with each new `*RuntimeOptions` class.

| Key | Owner | Allowed values | What changing it does |
| --- | --- | --- | --- |
| _None yet_ | | | |

## Runtime setting rejected

**Alert:** `starter.runtime_settings.rejected` > 0 (Sev3, dev and prod).

**What happened:** someone saved a value under `Runtime:` that fails validation. The app rejected it and keeps
running on the last valid value. The warning log `Runtime setting <section> rejected` names the setting and the
validation errors (never the value).

**What to do:**
1. Find the setting in the warning log, or in the metric's `options.type` dimension.
2. Look up its allowed values in the table above.
3. Correct the value in App Configuration. Within about 30 seconds the app applies it and the rejections stop.
