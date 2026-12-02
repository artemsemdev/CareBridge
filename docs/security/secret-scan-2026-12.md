# Secret Scan Report: December 2026

**Document type:** Security record
**Date:** 2026-12-02
**Related issue:** #22 (Remove credential values from tracked `.env.example`, rotate dev passwords and scan history)
**Status:** Remediated in the working tree. History kept as is (see [Decision](#decision)).

> This report never contains secret values. Findings are identified by rule, file, line, and commit only. All scans ran with `--redact`.

---

## Summary

- The tracked `.env.example` contained a concrete SQL Server `sa` password, four connection strings embedding it, the RabbitMQ default credential, and the Azurite emulator account key.
- The same SQL password had also been committed earlier in service `appsettings.Development.json` files, the DB migrator `appsettings.json`, and the Epic 1 delivery doc. Those files were already cleaned up before this scan; `.env.example` and the Epic 1 doc still contained it until this change.
- The password protects only a SQL Server container on a developer machine. It was never used for a shared, cloud, or production system, and the repository holds synthetic data only.
- **The upstream default gitleaks ruleset did not detect this password.** It only flagged the public Azurite key and one false positive. A custom rule (`carebridge-literal-password` in `.gitleaks.toml`) now covers literal passwords in connection strings and `*_PASSWORD=` assignments.
- Remediation: placeholders in every tracked file, password rotated as a manual local step (see [Rotation steps](#rotation-steps-for-a-local-env)), gitleaks pre-commit hook via lefthook, and every historical finding triaged in `.gitleaksignore`. History is not rewritten.

---

## Tool and commands

| Item | Value |
|---|---|
| Tool | [gitleaks](https://github.com/gitleaks/gitleaks) 8.30.1 (Homebrew) |
| Default-ruleset config | a temporary TOML containing only `[extend] useDefault = true`, passed via `GITLEAKS_CONFIG` |
| Repository config | `.gitleaks.toml` (default rules + `carebridge-literal-password`; Azurite key allowlisted) |
| Refs scanned | `origin/master` at `0296234`, all other `origin/*` branches, all tags (incl. `v0.6-legacy`), and all local branches |

Commands, run from the repository root:

```bash
# Published history: everything on origin plus tags (includes v0.6-legacy)
gitleaks git --redact -v --log-opts="--remotes=origin --tags"

# Every local ref, including local-only backup refs left by an earlier history cleanup
# (`backup-epic-3-...` and `refs/original/...`). Short-lived agent worktree branches were excluded.
gitleaks git --redact -v --log-opts="--exclude=refs/heads/worktree-agent-* --all"

# Each command ran twice: once with the default-only config (GITLEAKS_CONFIG=<tmp>/default-only.toml)
# and once with the repository's .gitleaks.toml, first without and then with .gitleaksignore.
```

## Results

| Scope | Commits scanned | Default ruleset | Repository config (before triage) | Repository config + `.gitleaksignore` |
|---|---|---|---|---|
| Published (`--remotes=origin --tags`) | 36 | 3 | 25 | 0 |
| All local refs (`--all`) | 38 | 3 | 31 | 0 |

The default ruleset found the same 3 findings in both scopes. With `.gitleaks.toml`, the Azurite key findings drop out (public value, allowlisted). The new custom rule adds every occurrence of the SQL password, the RabbitMQ default credential, and one docs sample password. The 6 extra findings in the all-refs scope are in two commits that exist only in local backup refs and were never pushed.

### Findings (redacted)

Classification key:

- **TP-DEV**: true positive. The retired local-only SQL Server `sa` password. Rotated; history kept.
- **PUBLIC**: a value published by the vendor and identical for every installation. Not a secret.
- **SAMPLE**: a generic sample password copied from vendor documentation. Never used by this project.
- **FP**: false positive. Not a credential.

| # | Rule | File | Line(s) | Commit | Published? | Classification |
|---|---|---|---|---|---|---|
| 1 | `generic-api-key` | `.env.example` | 7 | `3616d8a` | yes | PUBLIC: Azurite well-known emulator account key |
| 2 | `generic-api-key` | `docs/delivery/epics/epic-1-foundation.md` | 266 | `5147ba6` | yes | PUBLIC: Azurite well-known emulator account key |
| 3 | `generic-api-key` | `docs/architecture/api-and-event-contracts.md` | 154 | `c062e4a` | yes | FP: example `Idempotency-Key` header value |
| 4 | `carebridge-literal-password` | `docs/developer/local-development.md` | 121 | `c062e4a` | yes | SAMPLE: Microsoft SQL Server docs sample password |
| 5 | `carebridge-literal-password` | `docs/delivery/epics/epic-1-foundation.md` | 260, 261 | `5147ba6` | yes | TP-DEV (2) |
| 6 | `carebridge-literal-password` | `docs/delivery/epics/epic-1-foundation.md` | 265 | `5147ba6` | yes | PUBLIC: RabbitMQ built-in default credential |
| 7 | `carebridge-literal-password` | `.env.example` | 1, 2 | `3616d8a` | yes | TP-DEV (2) |
| 8 | `carebridge-literal-password` | `.env.example` | 6 | `3616d8a` | yes | PUBLIC: RabbitMQ built-in default credential |
| 9 | `carebridge-literal-password` | `src/services/case-service/CareBridge.CaseService/appsettings.Development.json` | 3 | `3616d8a` | yes | TP-DEV |
| 10 | `carebridge-literal-password` | `tools/db-migrator/CareBridge.DbMigrator/appsettings.json` | 3–9 | `3616d8a` | yes | TP-DEV (7) |
| 11 | `carebridge-literal-password` | `.env.example` | 7 | `ae4d8de` | yes | TP-DEV |
| 12 | `carebridge-literal-password` | `.env.example` | 11 | `ae4d8de` | yes | PUBLIC: RabbitMQ built-in default credential |
| 13 | `carebridge-literal-password` | `src/services/careplan-service/CareBridge.CarePlanService/appsettings.Development.json` | 3 | `27f48c9` | yes | TP-DEV |
| 14 | `carebridge-literal-password` | `src/services/{case-service,caregap-engine,observation-service}/.../appsettings.Development.json` | 3 | `2788fe1` | yes | TP-DEV (3) |
| 15 | `carebridge-literal-password` | `.env.example` | 9, 10, 11 | `9daf92d` | yes | TP-DEV (3) |
| 16 | `carebridge-literal-password` | `src/services/{case-service,caregap-engine,observation-service}/.../appsettings.Development.json` | 3 | `131331e` | no (local backup ref only) | TP-DEV (3) |
| 17 | `carebridge-literal-password` | `.env.example` | 9, 10, 11 | `7347b42` | no (local backup ref only) | TP-DEV (3) |

Totals: 33 findings across both configurations (3 default-ruleset findings + 30 custom-rule findings): 26 TP-DEV (one distinct value), 2 PUBLIC Azurite, 3 PUBLIC RabbitMQ default, 1 SAMPLE, 1 FP. Commit `3616d8a` is reachable from the `v0.6-legacy` tag. Exact fingerprints are listed in `.gitleaksignore`.

---

## Decision

**Rotate and document. Do not rewrite history.**

The leaked value is a local-only development password for a SQL Server container that runs on a developer's machine, bound to `localhost:1433`, and holds synthetic data only. It was never used for a shared, cloud, or production environment, so its exposure gives no access to anything once it is rotated.

History is not rewritten (`git filter-repo` / BFG) because:

1. **Rewriting removes no risk.** The value has been public since March 2026. Forks, clones, caches, and mirrors keep it whatever this repository does. Rotation is the only control that matters, and it applies regardless.
2. **Rewriting public history breaks things.** It changes every SHA from the first affected commit (`3616d8a`) onward. That would break existing clones and forks, the published `v0.6-legacy` tag and anything that refers to it, merged PR links, and commit references in issues and docs.
3. **Recurrence is prevented another way.** GitHub secret scanning and push protection stay enabled on the repository. Gitleaks now runs as a lefthook pre-commit hook, and CI integration follows in the security workflow issue. The custom `carebridge-literal-password` rule catches the class of value the default rules missed.
4. **The findings are tracked, not hidden.** Each historical finding is listed by fingerprint in `.gitleaksignore` with its classification, so full-history scans pass while any new finding, even of the same value, still fails. Fingerprints are bound to existing commit SHAs.

The decision should be revisited if any future finding involves a credential that was valid outside a developer machine. In that case: rotate immediately, then decide on a history rewrite case by case.

### Allowlist and ignore entries

| Entry | File | Why |
|---|---|---|
| Azurite `devstoreaccount1` key (exact, anchored match) | `.gitleaks.toml` | Public, fixed emulator key [documented by Microsoft](https://learn.microsoft.com/azure/storage/common/storage-use-azurite#http-connection-strings). It is accepted only by the local emulator. |
| `Password=PLACEHOLDER` (rule-scoped) | `.gitleaks.toml` | The repository's placeholder convention from `CLAUDE.md`. |
| 32 fingerprints | `.gitleaksignore` | The triaged historical findings above (TP-DEV, PUBLIC RabbitMQ, SAMPLE, FP), plus the working-tree fingerprint of the FP example. |

`docs/security/secret-scan-*.md` needed no path allowlist because this report contains no secret values.

---

## Remediation in this change

- `.env.example`: every credential replaced with a descriptive placeholder (`<generate-a-strong-local-password>`, `<same-as-SQL_SA_PASSWORD>`, ...). Connection strings keep their shape. The Azurite account key is replaced with the SDK shortcut `UseDevelopmentStorage=true` plus a link to the documentation.
- `docs/delivery/epics/epic-1-foundation.md` and `docs/developer/local-development.md`: literal credentials replaced with placeholders.
- `.gitleaks.toml`, `.gitleaksignore`: scanner configuration and triage, as described above.
- `lefthook.yml`: `pre-commit` job running `gitleaks git --pre-commit --staged --redact`.
- `CONTRIBUTING.md`: "Secret hygiene" section.

---

## Rotation steps for a local `.env`

Each developer does this by hand on their own machine. Nothing in the repository can rotate it. If your `.env` still contains the password from the old template, rotate it.

1. Generate a new password that meets SQL Server complexity rules and contains none of `; ' " $ !`:

   ```bash
   echo "Cb-$(openssl rand -hex 16)"
   ```

2. Update `.env` (never `.env.example`): set `SQL_SA_PASSWORD` and the `Password=` part of every `ConnectionStrings__*` value to the new password. Do the same in any gitignored `appsettings.Development.Local.json` you keep.

3. Apply it to the SQL Server container. **The `carebridge-sqldata` volume keeps the old `sa` password**: `SA_PASSWORD` is only applied when the container initializes an empty volume, so changing `.env` alone is not enough. Choose one option:

   - **Option A: reset the volumes (simplest; deletes local data).**

     ```bash
     docker compose down -v      # removes the SQL Server, RabbitMQ and Azurite volumes
     docker compose up -d
     set -a; . ./.env; set +a
     dotnet run --project tools/db-migrator/CareBridge.DbMigrator
     ```

   - **Option B: keep the data and change the password in place.** Run this before restarting with the new `.env`. It reads both passwords without echoing them or saving them in shell history:

     ```bash
     read -rs -p "Old SA password: " OLD_PW; echo
     read -rs -p "New SA password: " NEW_PW; echo
     docker exec carebridge-sqlserver /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "$OLD_PW" -C \
       -Q "ALTER LOGIN sa WITH PASSWORD = '$NEW_PW'"
     unset OLD_PW NEW_PW
     docker compose up -d        # recreates the container with the new SA_PASSWORD so the health check passes
     ```

4. Optional, for RabbitMQ: if you change `RABBITMQ_USER` or `RABBITMQ_PASSWORD`, note that the `carebridge-rabbitmqdata` volume also keeps the users it created on first start. Either reset it (Option A above) or change the user in place: `docker exec carebridge-rabbitmq rabbitmqctl change_password <user>` (or `add_user` for a new user, then `set_permissions -p / <user> ".*" ".*" ".*"`). Keep `RabbitMQ__User` and `RabbitMQ__Password` in sync.

5. Verify: `docker compose ps` reports `carebridge-sqlserver` as healthy, and a service such as `dotnet run --project src/services/case-service/CareBridge.CaseService` starts and connects.

---

## Reproducing this scan

```bash
gitleaks version                                   # 8.30.1
gitleaks git --redact -v --log-opts="--all"        # full history; expected: no leaks found
gitleaks dir . --redact -v                         # working tree; expected: no leaks found
```

Run the next scheduled scan in a new `docs/security/secret-scan-YYYY-MM.md` report.
