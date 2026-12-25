# Scheduling

One link, `/schedule`, that books time with the host. The server answers _what
is happening right now_ and the page renders it: the queue when a session is
open, bookable slots otherwise. That is deliberate. The link goes in an email
signature and in a text to everyone at once, and it cannot be two links the
reader has to choose between.

## Why this exists rather than a subscription

Two failures drove it, and they are what most of the design is answering.

**Time zones.** Availability rules store _civil_ time and an IANA zone rather
than an instant, because "Tuesdays nine to five" survives a daylight saving
transition even though the elapsed hours it describes do not. Everything
downstream works in instants. NodaTime throughout rather than `DateTime`, partly
because it makes the civil/elapsed distinction a type error instead of a
comment, and partly because it ships its own copy of the IANA database, so a
correct answer does not depend on how recently the base image was rebuilt.

The tests assert both 2027 transitions against real dates. A 01:00–05:00 window
yields six half-hour slots on the morning the clocks go forward and six on the
morning they go back, where wall-clock arithmetic says eight and four.

**Delivery.** Provider acceptance is not success. A provider taking a message
over HTTP says only that a carrier queued it, and the gap between that and a
handset is where messages disappear: an unregistered 10DLC campaign, a filtered
number, a disconnected line. Only a delivery receipt moves a message to
`Delivered`. Anything still unconfirmed when its receipt window closes is
treated as lost and retried.

## Shape

| Piece       | Job                                                                                                      |
| ----------- | -------------------------------------------------------------------------------------------------------- |
| `Domain/`   | Pure. Availability, slot planning, queue projection, notification policy. No clock, no database, no HTTP |
| `Data/`     | EF Core entities, the `DbContext`, migrations                                                            |
| `Outbox/`   | The transactional outbox and the dispatcher that drains it                                               |
| `Sms/`      | Twilio sending and delivery-receipt verification                                                         |
| `Calendar/` | Free/busy from Google, and the local appointment source                                                  |
| `Admin/`    | Google sign-in, the allowlist, and the host's queue controls                                             |
| `Api/`      | The public endpoints                                                                                     |

The domain is a library rather than a folder in the web project for two reasons.
It is the right shape (it knows nothing about HTTP), and `aberaTech.Server`
references the client `esproj`, so anything referencing the server would need
Node installed to run these tests.

## Guarantees, and where they live

- **No double booking.** A `btree_gist` exclusion constraint on `Appointments`.
  Not application logic: "read the calendar, see it is free, insert" is correct
  only until two people press book at the same moment, and no amount of checking
  first closes that window. The insert is what is wrapped, and SQLSTATE `23P01`
  surfaces as "that time was just taken".
- **A notification is as durable as the change that caused it.** The outbox row
  is written in the same transaction as the booking, so a crash between the two
  cannot happen.
- **No message goes out twice.** A unique idempotency key per logical
  notification, and an idempotency token on the send itself.
- **Nothing forges a receipt.** Twilio signatures are verified with HMAC-SHA1
  against the _configured_ callback URL (a URL rebuilt from request headers is
  one the caller controls) and compared in fixed time.
- **A room can share one Wi-Fi address.** In a minute an address gets 60
  writes, 300 reads of the schedule, and 600 reads of a place in line. At most
  10 of the 60 writes can be bookings, because each booking sends an invite and
  may send a text. One browser gets 5 writes, and one phone number gets 5. A
  script can claim to be many browsers, and the 60 and the 10 stop it
  (`Api/PublicWriteLimits.cs`).
- **The host learns that Google stopped answering.** /schedule/admin says so
  within 30 s, with a Reconnect button.
- **The dispatcher scales past one replica.** Claiming uses
  `SELECT … FOR UPDATE SKIP LOCKED`.

## Configuration

Every section below is optional, and each one absent degrades rather than
breaks. With no database the tab explains itself. With no Twilio the dispatcher
runs against a logging sender. With no Google the admin surface does not exist
and slots come from rules alone.

| Setting                                        | Purpose                                                                                                    |
| ---------------------------------------------- | ---------------------------------------------------------------------------------------------------------- |
| `ConnectionStrings:Scheduling`                 | Postgres. Migrations run at start                                                                          |
| `Database:UseEntraAuth`                        | Authenticate as the container's managed identity instead of with a password                                |
| `Scheduling:HostName`, `HostZoneId`            | Whose queue, and the last fallback zone for texts to the host, after the paired phone and the weekly hours |
| `Scheduling:DefaultWindowDays`, `HorizonDays`  | Days sent up front, and the furthest anybody may book                                                      |
| `Twilio:AccountSid`, `AuthToken`, `FromNumber` | Sending                                                                                                    |
| `Twilio:StatusCallbackUrl`                     | **Required**. Must be the exact public URL, which is what the signature covers                             |
| `Scheduling:HostPhoneE164`                     | Where to text the host about bookings and cancellations. Empty means they are not told                     |
| `Scheduling:EarlyReminderLeadMinutes`          | How far ahead the first reminder goes out. A day by default                                                |
| `Admin:GoogleClientId`, `GoogleClientSecret`   | OAuth client                                                                                               |
| `Admin:AllowedEmails`                          | Who may run the queue. **Empty means nobody**                                                              |

Secrets belong in container app secrets, never `appsettings.json`. The Twilio
auth token in particular is the key that signs delivery receipts.

### Connecting to Postgres without a password

With `Database:UseEntraAuth` the connection string carries a `Username` and no
`Password`, and Npgsql asks Azure for a short-lived token instead, refreshed on
a timer for the whole process. There is then no password in a container app
secret, a deploy command or anybody's shell history, and nothing to rotate.

Three things have to be true, and none of them are in this repository:

1. Entra authentication enabled on the server. Password authentication keeps
   working, so anything else on the same server is unaffected.
2. An Entra administrator set on the server, so somebody can create the role.
3. A Postgres role for the container app's managed identity, created by that
   administrator, and granted rights on the `scheduling` database.

Off by default, so a developer machine with a plain connection string keeps
working unchanged. When it is on and no identity is available the application
fails immediately with a credential error rather than falling back to anything.

### Booking links

The host gives each audience its own link, made on /schedule/admin. A link
holds rules: the first day it books, how many days ahead, the notice a time
needs, the meeting length, and whether an open queue replaces its times.
Plain /schedule uses the default rules, saved on the same card. Until they
are saved, the `Scheduling:` settings are the default.

`BookingWindow.For` turns the rules into a first day, a last day and an
earliest instant. The page and the booking check both call it, so a time the
page did not offer cannot be booked. The first day is a date in the zone the
weekly hours are written in.

The link is `/schedule#k=<key>`. The page sends the key in the
`X-Booking-Link` header. The lookup reads the key's SHA-256. The key is also
kept encrypted with Data Protection, so the admin card shows every link to
copy. Off pauses a link. Revoke deletes both and ends the address for good.
New key issues a new address for the same rules.

### Calendar invites

Every booking needs an email. The booking and its invite job land in one
commit. The dispatcher hands the job to Google Calendar with the booking's id
as the event id, so a retry after a lost reply gets 409 and counts as done.
An invite gets 10 attempts over 4 hours 15 minutes. One that runs out texts
the host. Canceling queues a withdrawal the same way. Google sends no receipt,
so the Messages card says "Google accepted" and claims nothing more.

### A booking follows its calendar event

A visitor cancels or moves a booking in their own calendar. The invite and the
confirmation on the page both say how.

| In Google Calendar                  | On the site, within `Scheduling:CalendarSyncSeconds` (60)             |
| ----------------------------------- | --------------------------------------------------------------------- |
| The visitor declines the invite     | The booking is canceled and the event is withdrawn                    |
| The visitor proposes a new time     | Nothing, until the host accepts by moving the event                   |
| The host moves or resizes the event | The booking takes the event's times, and its reminders are re-planned |
| The host deletes the event          | The booking is canceled                                               |

`BookingCalendarSync` reads each upcoming booking's event with `events.get`.
`BookingEvent.FromGoogle` reads the answer and `BookingSync.Decide` picks the
action. Both are pure. A cancel runs `BookingChanges.CancelAsync`, the same
code the cancel route runs.

Only a 200 with `status: cancelled` counts as a deleted event. Google's
reference says `get` always returns a deleted event that way. A 404, any other
error and a body that is not a timed event change nothing. A reconnected,
different calendar answers 404 for every booking, and that must not cancel
them.

A move onto another booking's time is refused by the overlap constraint. The
booking keeps its old time, and the log says why.

### What gets sent, and to whom

| Event                             | Visitor                                                                                | Host          |
| --------------------------------- | -------------------------------------------------------------------------------------- | ------------- |
| Books a time                      | Calendar invite by Google. Text confirmation, with the opt-out, if they ticked the box | New booking   |
| Invite runs out of attempts       |                                                                                        | Invite failed |
| A day before                      | Reminder, if it is more than a day away                                                |               |
| An hour before                    | Reminder                                                                               |               |
| Cancels, either side              | Invite withdrawn by Google. Text cancellation                                          | Canceled      |
| Declines the invite               | Invite withdrawn by Google. Text cancellation                                          | Canceled      |
| Host deletes the event            | Text cancellation                                                                      | Canceled      |
| Host moves the event              | Text with the new time. Reminders move with it                                         | Moved         |
| Joins a queue                     | Place and estimate, with the opt-out                                                   |               |
| Estimate moves past the tolerance | New estimate                                                                           |               |
| Nearly their turn, and their turn | One each                                                                               |               |
| Queue closes, by hand or by time  | Told, if still waiting                                                                 |               |

Reminders are ordinary outbox rows with a due time in the future, so they
inherit the same retries, receipts and dead lettering as everything else and
need no scheduler. Canceling deletes the ones that have not gone yet: a
reminder for an appointment that is not happening is worse than no reminder.

`MessageRelevance` checks each text again just before it goes. A text that
waited out an outage or a missing receipt is dropped if the booking was
canceled or moved, or if the person left the line. The Messages card shows it
as not sent, with the reason. `QueueClock` runs every 30 s. It sends "up soon"
when the time comes, and closes a queue at its closing time.

Every change to a queue runs through `QueueNotifier.BeginChangeAsync`, which
takes one lock. People who join together each get a place.

Only the first message in a thread carries "Reply STOP". Repeating it on every
reminder spends characters that push a message into a second segment, which
doubles both its cost and its consumption of the daily carrier cap.

### Sending real SMS

US A2P 10DLC registration gates this, and owning the code does not dodge it. An
individual registers a **Sole Proprietor** brand, capped around 3,000 segments a
day with a 1,000/day T-Mobile sub-limit. That is ample for a counseling
session, and the ceiling to watch if the list ever reaches the hundreds, since
crossing it means registering as a Standard Brand with an EIN.

## Running it locally

```bash
make db          # Postgres on 127.0.0.1:5433
make servertest  # the scheduling tests
make check       # the whole gate: both suites, lint, format
```

Availability rules seed automatically in Development only, so a fresh database
produces a page with slots rather than an empty state that looks like a bug.
