# Dead-letter tool

`carebridge-dead-letters` lists, replays and purges the dead letters of one bounded context (#92). The runbook that
uses it is [Dead-letter replay](../../docs/runbooks/dead-letter-replay.md).

## Where dead letters live

Each context keeps its dead letters in **its own database**, in Wolverine's `wolverine.wolverine_dead_letters` table:

- A message whose handler fails is retried in process (200 ms, then 1 s by default) and then moved to that table.
  A message that can never succeed (`NonTransientMessageException`, a payload that does not deserialize, an unknown
  message type) is moved there at once ([messaging guide §7](../../docs/developer/messaging.md#7-error-policy)).
- A message the broker dead-letters itself (too many deliveries, an expired time to live) lands in the native
  `$DeadLetterQueue` of the context's subscription. The context drains that sub-queue into the same table
  (`EnableDeadLetterQueueRecovery`), over the Service Bus client it already holds.

So there is one place to look per context, and the tool needs only that database: it opens **no Service Bus
connection**, which matters locally, where the emulator allows 10 AMQP connections and the stack uses all of them
(one per context).

## What it does

| Command | Effect |
|---|---|
| `list` | Prints the dead letters, oldest first: message id, failure time, message type, subscription, source, exception type and message (one line, at most 300 characters), replay count. **Never the payload**, so listing writes no PHI to a terminal, a ticket or a log. `--json` prints the same fields as JSON. |
| `replay` | Marks the selected dead letters replayable. The running context moves them back into its inbox within a few seconds (its durability agent) and handles them again, for its own subscription only: no other context sees the message a second time. If the handler fails again, the message returns to the table with its replay count raised. |
| `purge` | Deletes the selected dead letters for good. Needs `--yes`. |

Select dead letters with `--id <message id>` (repeatable), `--exception <full exception type>` or
`--message-type <versioned type>`, for example `carebridge.coordination.task-completed.v1`. `replay` and `purge`
need a selection or `--all`. Exit codes: 0 done, 1 failed (the reason is printed), 2 wrong usage.

## Run it

The connection string is read from an environment variable (`CAREBRIDGE_DEAD_LETTERS_DB`, or the one named with
`--connection-env`), never from the command line, so it does not end up in the shell history.

```bash
# Locally: copy the context database's connection string from the Aspire dashboard
# (resource care-management-db, for example) into the variable, without echoing it.
read -rs CAREBRIDGE_DEAD_LETTERS_DB && export CAREBRIDGE_DEAD_LETTERS_DB

dotnet run --project tools/DeadLetters -- list
dotnet run --project tools/DeadLetters -- replay --id 0196f2a4-5b7c-7d8e-9f01-23456789abcd
dotnet run --project tools/DeadLetters -- purge --message-type carebridge.coordination.task-completed.v1 --yes
dotnet run --project tools/DeadLetters -- --help
```

In Azure the connection string has no password (`Host=<server>.postgres.database.azure.com;Database=care_management;
Username=<your Entra user>;SSL Mode=Require`): the tool signs in with Microsoft Entra ID through the Azure CLI login
(`az login`), as every CareBridge host run outside Azure does (`CareBridgeAzureCredential`). Your account needs to be a
PostgreSQL Entra administrator or a role with rights on the `wolverine` schema. See the runbook for the Azure steps;
this project does not deploy to Azure, so they are documented, not exercised.

## Tests

`tests/Resilience.Tests`: `DeadLetterToolTests` cover the command line and the output without a database;
`PoisonMessageTests` run the tool against the real CareManagement API on Testcontainers: list without a payload,
replay after a fix (handled once), purge.
