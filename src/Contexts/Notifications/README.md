# Notifications

The notifications bounded context ([ADR-014](../../../docs/decisions/014-right-sized-service-decomposition.md)): who
hears about an alert or a missed appointment, on which channel, and with which words
([#80](https://github.com/artemsemdev/CareBridge/issues/80), [#269](https://github.com/artemsemdev/CareBridge/issues/269)).
It consumes monitoring's `alert-raised` and `alert-escalated` and coordination's `appointment-missed`, routes them with
configured rules to the demo personas, renders PHI-free templates, keeps an in-app inbox per user and sends e-mail: to Mailpit with `aspire run`, through Azure
Communication Services in Azure. Real-time push (SignalR, [#81](https://github.com/artemsemdev/CareBridge/issues/81))
and the notification center in the SPA ([#82](https://github.com/artemsemdev/CareBridge/issues/82)) build on it. The
context was scaffolded from the `carebridge-context` template
([templates/carebridge-context](../../../templates/carebridge-context/README.md)).

| Project | What it holds | Status |
|---------|---------------|--------|
| `Notifications.Domain` | The routing rules and policy and the triggers they route, an alert or a missed appointment (`Routing/`), the `Notification` aggregate with its delivery and read state, the e-mail retry schedule (`Delivery/`). No infrastructure. | Done (#80, #269) |
| `Notifications.Api` | The host: the alert and appointment consumers, the templates, the e-mail channel (SMTP and Azure Communication Services) on a durable local queue, the inbox API, `NotificationsDbContext` and its migrations, messaging and telemetry. | Done (#80) |
| `Notifications.Contracts` | `NotificationSent` (see [Integration events](#integration-events)). The only project other contexts may reference. | Done (#80) |
| `Notifications.Migrator` | Applies the migrations and creates Wolverine's message store. No seed: notifications come from alerts. Runs before the API. | Done (#80) |

Tests: `tests/Notifications.Domain.Tests` (unit and CsCheck property-based tests, ADR-019 layers 1 and 2),
`tests/Notifications.Api.Tests` (the API through `WebApplicationFactory` on PostgreSQL, the templates, the e-mail
channel, the authorization matrix and the OpenAPI contract, layers 3 and 6) and `tests/Notifications.Integration.Tests`
(the migrator, and an alert and a missed appointment end to end through the Service Bus emulator, PostgreSQL and
Mailpit, layers 4 and 5); see [Tests](#tests).

## Routing

A notification is one message to one recipient on one channel. When an event arrives, the routing policy picks the
rules that match its kind (`AlertRaised`, `AlertEscalated`, `AppointmentMissed`) and, for an alert, its severity; each
rule names roles and channels, and every recipient who holds one of the roles gets one notification per channel. Rules
that overlap add up: a recipient and channel picked twice still get one notification.

The rules are configuration (`Notifications:Routing:Rules` in `appsettings.json`), checked at start-up: an unknown kind,
severity, role or channel, an alert rule without severities, an appointment rule with severities (a missed appointment
has none), a rule without roles or channels, or a recipient without a valid e-mail address stops the host with every
problem listed. The defaults:

| Event | Severities | Roles | Channels |
|---|---|---|---|
| `alert-raised` | Critical, High | CareCoordinator | in-app and e-mail |
| `alert-raised` | Medium, Low | CareCoordinator | in-app |
| `alert-escalated` | every severity (monitoring escalates Critical alerts only) | Clinician, OpsManager | in-app and e-mail |
| `appointment-missed` | none (an appointment has no severity) | CareCoordinator | in-app |

An escalation means the coordinator did not acknowledge a Critical alert within its SLA, so it goes to the people
above the coordinator, the clinician and the operations manager, on both channels. The coordinator already has the
alert in the inbox from `alert-raised`.

A missed appointment (#269) goes to the case's coordinator in the app, so they can follow up and rebook from the case's
Appointments tab. Coordination publishes `appointment-missed` once per appointment, for either reason: a coordinator
marked it a no-show (`no-show`), or it was still booked, with no completion recorded, its grace period after the start
(`not-completed`). The notification says which, in words; a reason code it does not know yet (the code set may grow) is
shown as the code. It is not e-mailed by default: a deployment that wants e-mail adds `Email` to the rule's channels,
and the e-mail template is there.

### Recipients

Recipients come from a configured directory (`Notifications:Routing:Recipients`): for each, the user key, the e-mail
address and the roles. The defaults are the four synthetic demo personas with their synthetic addresses:

| User key | E-mail | Role |
|---|---|---|
| `synthetic-persona-cora` | `cora@example.com` | CareCoordinator |
| `synthetic-persona-dr-lee` | `dr.lee@example.com` | Clinician |
| `synthetic-persona-omar` | `omar@example.com` | OpsManager |
| `synthetic-persona-ava` | `ava@example.com` | Auditor (no default rule notifies the auditor) |

**The case's coordinator.** v2 assigns no coordinator to a case: no context owns users, and no event names a case's
coordinator. A notification for "the case's coordinator" therefore goes to every recipient with the `CareCoordinator`
role, the same as a raised alert, which already says "a case you coordinate". With per-case care teams, the recipients
would come from a read model of the care-management event that assigns them, never from a synchronous call to another
context.

The user key is the token's `sub`: Keycloak's user ID, which the realm fixes for the personas
(`infra/keycloak/carebridge-realm.json`). The inbox matches it against the caller's `sub`, so a persona sees exactly the
notifications addressed to them. A user directory (Microsoft Graph, a case's care team) would be the production answer;
the demo has four fixed personas and no service that owns users, so the directory is configuration. In Entra External ID
the `sub` is a per-application pairwise ID, so an Azure deployment overrides the keys with
`Notifications__Routing__Recipients__0__UserKey=<sub>` and so on.

## Templates

Every kind has three [Scriban](https://github.com/scriban/scriban) templates in
`Notifications.Api/Infrastructure/Templates/Definitions`, embedded in the assembly: `<kind>.subject`, `<kind>.in-app`
(the inbox text) and `<kind>.email` (the e-mail's plain-text body). Scriban was chosen for its sandbox (templates cannot
call .NET), its parsed syntax tree (which makes the PHI guard below possible) and `StrictVariables`, which fails a render
that names an unknown variable instead of printing nothing.

**PHI guard.** A template sees only its kind's names. An alert's: `kind`, `alert_id`, `case_id`, `severity`,
`alert_type`, `rule_code`, `occurred_at`, `link`. A missed appointment's: `kind`, `appointment_id`, `case_id`,
`appointment_type`, `scheduled_at`, `reason`, `occurred_at` (when it was found missed), `link`; never the appointment's
location, which is free text and stays in coordination. Both may use Scriban's `string` functions.
`NotificationTemplates` walks each template's syntax tree when it loads them at start-up and refuses the whole set if a
template names anything else (a patient name, a reading, a note, another kind's field), or if one is missing, unknown or
does not parse. The events it renders carry no PHI to begin with (event contract
policy, §5), so a template cannot leak what it never receives; the guard keeps it that way when a template is edited.
`NotificationTemplatesTests` checks the guard and that no rendered text holds anything but identifiers, codes, types,
the severity, the times and the link. An e-mail says which case and alert or appointment, and that the details are in
CareBridge after signing in.

The link is the SPA's alert view of the case, `/alerts?caseId=<id>`, or for a missed appointment the case's Appointments
tab, `/cases/<id>?tab=appointments`: relative in the inbox, absolute in an e-mail (`Notifications:Links:SpaBaseUrl`, the
BFF's URL, which serves the SPA).

## Channels

**In-app.** The notification is the inbox entry: stored in the same transaction as the event's handling and `Sent` at
once. It publishes `notification-sent` from the same transaction (Wolverine's outbox).

**E-mail.** The notification is stored `Pending` with the recipient's address, and a `SendNotificationEmail` message is
put on the durable local queue `email-delivery` in the same transaction, so the e-mail is never sent for a notification
that was not stored, and never lost once it was. The queue's handler sends it with `IEmailSender` after the commit and
marks it `Sent` (with `notification-sent`) or records the failed attempt and re-schedules the message: 10 seconds, then
1, 5 and 15 minutes (`Notifications:Email:RetryDelays`), then `Failed`. A failing e-mail never touches the in-app
notification of the same alert, which was committed before the first attempt. Delivery is at least once: if the process
stops between the provider's acceptance and the commit, the e-mail is sent again; each message carries the header
`X-CareBridge-Notification-Id` so a duplicate can be recognized.

| Provider (`Notifications:Email:Provider`) | Where | How it signs in |
|---|---|---|
| `Smtp` (default) | `aspire run`: Mailpit, `ConnectionStrings:mailpit` (`Endpoint=smtp://host:port`), web inbox on the `mailpit` resource's HTTP endpoint | No credentials |
| `AzureCommunicationServices` | Azure: Communication Services Email with an Azure-managed sender domain, `Notifications:Email:AzureCommunicationServices:Endpoint` | The API's managed identity (`DefaultAzureCredential`) with the role Communication and Email Service Owner on that resource; no connection string, no key |

The AppHost sets the provider: `Smtp` and the Mailpit reference in run mode, `AzureCommunicationServices`, the endpoint
and the sender `DoNotReply@<managed domain>` from `infra/azure/notifications-email` when published. The ACS path is
IaC only: CareBridge is never deployed (docs/deployment/azure.md); its sender is covered by unit tests with a fake
`EmailClient`.

## Idempotency

Monitoring and coordination publish their events at least once, and the broker may deliver one more than once. A
unique index on (kind, source, recipient, channel), where the source is the alert or the appointment, makes the
notifications of one event exist at most once: the handler skips the recipients and channels already stored, and when
two copies race, the loser's insert violates the index and Wolverine retries the message (50, 100, 250 ms), which then
finds everything stored and does nothing. A no-show delivered twice is therefore one notification. An e-mail is queued
only with the row that created it, so a copy never sends a second e-mail. An event that cannot be routed (an unknown
severity, alert type or appointment type, an empty id, a malformed reason code) is refused as non-transient and
dead-lettered at once.

## API

`Notifications.Api` serves the inbox at `/api/v1/notifications`; through the BFF the SPA calls it as
`/api/notifications/v1/...` (ADR-018). Every endpoint needs a token for the audience `carebridge-notifications` and the
permission `notifications.inbox`, which all four personas hold (`AuthorizationMatrixTests`, ADR-018 §4). A caller sees
and changes only the in-app notifications addressed to their own `sub`; another user's notification, or an e-mail
row, is a `404`, never a `403`, so its existence does not leak.

| Endpoint | What it does |
|---|---|
| `GET /api/v1/notifications` | My in-app notifications in pages (cursor pagination), newest first, the id breaking ties. `unread=true` lists the unread ones only, `unread=false` the read ones. `pageSize` 1 to 100, default 25. A malformed cursor, or one from another list, is a `400` on `cursor`; a client that changes the filter starts from the first page. |
| `GET /api/v1/notifications/{id}` | One of my notifications; `404` otherwise. |
| `POST /api/v1/notifications/{id}:markRead` | Marks it read and returns it (`200`). Idempotent: marking a read notification again changes nothing and keeps the first `readAt`. `404` when it is not mine. |
| `GET /api/v1/notifications:countUnread` | `{ "unreadCount": 3 }`, for the badge. |
| `POST /api/v1/notifications:markAllRead` | Marks every unread notification of mine read in one statement (AIP-136 custom method) and returns `{ "markedCount": 3 }`; `0` when there was nothing to mark. |

A notification in JSON:

```json
{
  "id": "019ae1f0-6a7b-7c8d-9e0f-1a2b3c4d5e6f",
  "kind": "alertRaised",
  "alertId": "019ae1ef-1a2b-7c3d-8e4f-5a6b7c8d9e0f",
  "appointmentId": null,
  "caseId": "019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90",
  "severity": "critical",
  "alertType": "threshold",
  "subject": "[CareBridge] Critical alert on case 019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90",
  "body": "Critical threshold alert raised for case 019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90 at 2026-12-03 08:00 UTC. Rule threshold.oxygen-saturation. Open the alerts of the case to triage it.",
  "link": "/alerts?caseId=019ae0d4-5c6a-7b21-9d3e-4f5a6b7c8d90",
  "createdAt": "2026-12-03T08:00:00.123456+00:00",
  "readAt": null,
  "isRead": false
}
```

A missed appointment's notification has `kind` `appointmentMissed`, its `appointmentId`, and `alertId`, `severity` and
`alertType` `null`; its `link` is `/cases/<caseId>?tab=appointments`.

Errors are RFC 9457 problems. The OpenAPI document has an example for every response; its snapshot
`contracts/openapi/notifications.v1.json` is the contract the SPA's notification center will generate its client from
(#82). After an API change:

```bash
CAREBRIDGE_EXPORT_OPENAPI=true dotnet test tests/Notifications.Api.Tests --filter "FullyQualifiedName~OpenApiSnapshotTests"
```

A command endpoint that sends a notification directly (`notifications.send`) is not part of #80: every notification so
far comes from an alert or appointment event, and no persona or context needs to send one by hand.

## Persistence

One table, `notifications`, in the database `notifications`: the recipient key and channel, the e-mail address (e-mail
rows only), the kind, the source (`source_id`: the alert, or the appointment), the case, the alert's severity and type
(`null` for a missed appointment), the rendered subject, body and link, the delivery status,
attempts, `sent_at` and `read_at`, and the audit columns. Indexes: the unique source index above; the inbox's
(recipient, created desc, id desc) and the unread count's (recipient, created) where `read_at is null`, both partial on
the in-app channel. The migrator seeds nothing.

## Integration events

| Event | Published when | Payload |
|---|---|---|
| `carebridge.notifications.notification-sent` v1 | An in-app notification is stored; an e-mail is accepted by the provider | `notificationId`, `channel` (`InApp`, `Email`), `recipientUserKey`, `templateCode` (`alert-raised`, `alert-escalated`, `appointment-missed`), `sentAt`, `caseId?`, `alertId?` (absent for a missed appointment) |

It carries no address, subject or body: who was told, how, about which alert or case. Audit subscribes, and so does the BFF
(subscription `bff`, #81): it pushes in-app notifications (`channel = InApp`) to the recipient's live connection, and
the SPA reads the notification and the inbox through the API ([BFF, "Live updates"](../../Bff/CareBridge.Bff/README.md#live-updates)). The schema is in [contracts/events](../../../contracts/events/README.md).

The context consumes, through its own subscription `notifications`:

| Event | Producer | What notifications does |
|---|---|---|
| `carebridge.monitoring.alert-raised` v1 | monitoring | Routes and creates the notifications (see [Routing](#routing)) |
| `carebridge.monitoring.alert-escalated` v1 | monitoring | The same, with the escalation rule |
| `carebridge.coordination.appointment-missed` v1 | coordination | Tells the case's coordinators in the app (see [Routing](#routing), #269) |

`CareBridge.Notifications` meters: `carebridge.notifications.created` (by `carebridge.notification.channel` and
`carebridge.notification.kind`), `carebridge.notifications.delivered` (by channel) and
`carebridge.delivery_attempts.failed` (by `carebridge.delivery_attempt.outcome`: `Retried`, `GaveUp`). A recipient, an
alert, an appointment or a case is never a tag.

## Tests

```bash
dotnet test tests/Notifications.Domain.Tests
dotnet test tests/Notifications.Api.Tests            # Docker for the [IntegrationFact] tests
dotnet test tests/Notifications.Integration.Tests    # Docker: PostgreSQL, the Service Bus emulator and Mailpit
```

- **Unit and property tests** (`Notifications.Domain.Tests`): the routing policy for every default rule (a missed
  appointment to the coordinator in the app only), overlaps, the validation of rules and recipients; the aggregate's delivery and read transitions and the retry schedule; CsCheck
  properties: any rules and event route to distinct (recipient, channel) pairs that some rule allows, e-mail only to
  recipients with an address; any sequence of e-mail attempts ends `Sent` or `Failed` within the schedule.
- **API tests** (`Notifications.Api.Tests`): the templates (each kind and channel, the PHI guard on forbidden names and
  broken templates); the e-mail channel (SMTP message, ACS request, option validation); the alert consumer through
  Wolverine (routing per severity, idempotency under copies and races, non-transient refusals); the appointment consumer
  (`AppointmentConsumerTests`: one in-app notification for the coordinator only, linking to the Appointments tab, no
  e-mail, copies and races, refusals); e-mail delivery with a
  fake sender (send after commit, retries, giving up without touching the in-app notification, `notification-sent`); the
  inbox (own notifications only, pagination and the unread filter, mark read, mark all, unread count); the authorization
  matrix of every endpoint and persona, its completeness, and the OpenAPI snapshot.
- **Integration tests** (`Notifications.Integration.Tests`): the migrator on an empty database (no seed, the indexes);
  a Critical `alert-raised` on the emulator sends Cora an e-mail that Mailpit receives (read through its HTTP API) and
  an in-app notification, and puts `notification-sent` on its topic; the same alert redelivered and republished sends
  one e-mail; a Medium alert gives an in-app notification and no e-mail; `alert-escalated` e-mails Dr. Lee and Omar;
  `appointment-missed` on the emulator gives Cora one in-app notification and `notification-sent`, and no e-mail, however
  often it arrives; a body written by hand from the committed schema is consumed; an empty case id is dead-lettered.
  Mailpit runs from Testcontainers (`axllent/mailpit`, pinned).
- **Contract tests** (`tests/Contracts.Tests`): the schema, snapshot and PHI guard of `NotificationSent`.

## Wire it into the AppHost

`src/AppHost/CareBridge.AppHost/AppHost.cs`:

```csharp
messaging.AddCareBridgeIntegrationEvent<Monitoring.Contracts.AlertRaised>("notifications", "audit");
messaging.AddCareBridgeIntegrationEvent<Monitoring.Contracts.AlertEscalated>("notifications", "audit");
messaging.AddCareBridgeIntegrationEvent<Coordination.Contracts.AppointmentMissed>("audit", "notifications");
messaging.AddCareBridgeIntegrationEvent<Notifications.Contracts.NotificationSent>("audit");

var notifications = builder.AddCareBridgeContext(
        "notifications",
        apiProjectPath: "../../Contexts/Notifications/Notifications.Api/Notifications.Api.csproj",
        migratorProjectPath: "../../Contexts/Notifications/Notifications.Migrator/Notifications.Migrator.csproj",
        postgres)
    .WithCareBridgeMessaging(messaging)
    .WithCareBridgeIdentity(identity);   // audience carebridge-notifications; in Azure, parameter notifications-api-client-id

notifications.Api.WithNotificationsEmail(mailpit, bff, options.BffUrl);   // Mailpit, or ACS when published
bff.WithContextRoute(notifications.Api);                                   // /api/notifications/... through the BFF
```

The resources are `notifications-db`, `notifications-migrator` (run to completion before the API starts) and
`notifications`. In Azure the API accepts tokens with its own app registration's client ID in `aud` (parameter
`notifications-api-client-id`, `CAREBRIDGE_NOTIFICATIONS_API_CLIENT_ID` for `scripts/azure/deploy.sh`). `infra/azure`
has the context's Container App, migration job, managed identities and role assignments, the topic and subscriptions in
`messaging/messaging.bicep`, and `notifications-email` (Communication Services, its e-mail service and managed domain,
and the API identity's role on it); `scripts/ci/verify-azure-infra.sh --update` regenerates it.

## Change the model

```bash
dotnet ef migrations add <Name> \
  --project src/Contexts/Notifications/Notifications.Api \
  --output-dir Infrastructure/Persistence/Migrations
```

`HostWiringTests.Migrations_MatchTheModel` fails until you do.

## Change a contract

```bash
CAREBRIDGE_EXPORT_EVENT_SCHEMAS=true dotnet test tests/Contracts.Tests
```

See [docs/architecture/event-contract-policy.md](../../../docs/architecture/event-contract-policy.md).
