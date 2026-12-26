# Patchbay

A helpdesk system for a small IT team, built with C# and ASP.NET Core. Staff report problems, the IT team works through them against a deadline, and admins manage people, equipment and settings.

**[Try the live demo](https://helpdesk.mahyad.uk)**. Choose a person to sign in as, no account needed. It runs on a free server that sleeps when nobody is using it, so the first page can take about a minute.

![Dashboard with open tickets shown as ports on a network patch panel](docs/dashboard.png)

The dashboard shows every open ticket as a port on a patch panel. The light tells you whether it is on track, due soon, overdue or waiting for a reply.

| Ticket | Board |
|---|---|
| ![A ticket with its conversation and targets](docs/ticket.png) | ![Tickets on a drag-and-drop board](docs/board.png) |

## Run it

You need the free [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). Nothing else is downloaded, and there is no database to install.

| | |
|---|---|
| **Mac** | Double-click `start-mac.command`. If macOS blocks it, open Terminal in this folder and run `bash start-mac.command` |
| **Windows** | Double-click `start-windows.bat` |
| **Any system** | `dotnet run --project src/Patchbay` |

Your browser opens at http://localhost:5080. Choose one of the demo people to sign in as an admin, an IT agent or a member of staff. The demo company and everyone in it are made up.

**On a phone:** run `bash start-mac.command --phone` or `start-windows.bat --phone`, then open the address it shows on a phone on the same Wi-Fi. Only do this on a network you trust, because the demo passwords are public.

**Without the demo:** set `"Demo": false` in `src/Patchbay/appsettings.json` and delete `src/Patchbay/storage`. The app then asks you to create the first admin.

**Email notifications** are off until you add a mail account. Fill in the `Email` section of `appsettings.json`, and set the password as an environment variable called `Email__Password` so it never ends up in the code.

## What it does

**Staff**
- Raise tickets with screenshots, and see matching guides while they type
- Follow progress, reply, reopen a ticket that isn't fixed, and rate the help
- See the equipment assigned to them

**IT team**
- Work from a filtered list or a drag-and-drop board, and assign, resolve or close several tickets at once
- Reply to staff, or leave notes that only the team can see
- Merge duplicate tickets, so everyone who reported a problem hears when it's fixed
- Get live notifications without refreshing
- Track equipment, owners and warranties, and import them from a spreadsheet
- Write guides, use saved replies, log time, and download CSV files
- See reports on volume, deadlines, ratings and workload

**Admins**
- Add and disable people, set roles and reset passwords
- Set opening hours, targets, categories and saved replies
- Read a log of changes to people, equipment and settings

It has light and dark themes, works on phones, and has shortcuts: `Ctrl/⌘ K` to search, `C` for a new ticket, `R` to reply.

## How it works

```
src/Patchbay/
  Domain/     Rules with no database or web code: priority, statuses, working hours
  Data/       SQLite access, database schema, demo data
  Services/   Everything the app can do, with permission checks
  Pages/      Razor Pages, one folder for each area
  Api.cs      JSON endpoints for search, the board and live notifications
  Automation.cs  Endpoints for approved scripts
tests/        Rule tests, service tests on a real database, and tests over HTTP
```

Some decisions worth knowing about:

- **Deadlines count working hours only.** A 4-hour target on a ticket raised at 17:00 on Friday falls on Monday. The clock pauses while the team waits for an answer, and clock changes in spring and autumn are handled. See `Domain/Rules.cs`.
- **Rules live in the services, not in the pages.** The web pages, the board and the tests all go through the same checks, so there is no side door.
- **SQLite is called directly.** The app uses the SQLite that comes with macOS and Windows, through a small wrapper in `Data/Db.cs`. This keeps the project free of packages. A larger team would normally choose Entity Framework Core and SQL Server or PostgreSQL.
- **Emails go through an outbox.** They are saved in the same transaction as the change that caused them, then sent by a background worker that retries. A broken mail server can't block the app or lose a message. See `Services/Email.cs`.
- **Live updates use Server-Sent Events**, which suit messages that only travel from server to browser.

## Automation

A script can pick up tickets that a person has approved, do the work and update the ticket. My [Larkfield IT lab](https://github.com/Mahyadmi/larkfield-it-lab) uses this to create and disable Active Directory accounts.

It is off until you set two environment variables, and always off in the public demo:

| Variable | Value |
|---|---|
| `Automation__Token` | A random secret of at least 32 characters |
| `Automation__Email` | The IT team account the script works as |

The script sends the token as `Authorization: Bearer ...`:

| Request | What it does |
|---|---|
| `GET /api/automation/queue` | Lists open tickets tagged `approved` |
| `POST /api/automation/tickets/{id}/start` | Takes the ticket |
| `POST /api/automation/tickets/{id}/finish` | Resolves it with `{"text": "..."}` |
| `POST /api/automation/tickets/{id}/fail` | Adds a private note, removes the approval and hands it back to a person |

Only the IT team can add tags, so staff can't approve their own requests. The token only works on these four addresses. See `Automation.cs`.

## Start a ticket from another tool

A link can open the new-ticket form already filled in. My email safety checker, [Second Look](https://mahyad.uk/second-look/), uses this to turn a suspicious email into a ticket:

```
/tickets/new#ticket&title=...&details=...&category=Security&impact=Low&urgency=High
```

Everything after the `#` stays in the browser. It is never sent to the server or written to its logs, and it survives signing in. The form says that a link filled it in, and nothing is saved until a person raises the ticket.

## Security

- Passwords are hashed with ASP.NET Core's PBKDF2 hasher. An account locks for 15 minutes after 5 wrong passwords.
- Changing a password or role, or disabling a person, ends their sessions immediately.
- Staff can only open their own tickets and files, and this is checked on the server.
- Every SQL value is a parameter, every form has an anti-forgery token, and all text is encoded before it is shown. A Content Security Policy blocks inline scripts.
- Uploads are limited by type and size, stored under random names, and downloaded rather than opened, except images.

It is built to run on one computer or a private network. To put it on the internet, run it behind HTTPS with the demo turned off.

## Live demo

The live demo runs from the `Dockerfile` with `PublicDemo` turned on. Each visitor works in a private copy of the demo database, so nobody sees what a stranger typed. A copy is deleted after two hours without use. See `Services/DemoWorkspaces.cs`. `render.yaml` describes the free hosting on Render.

## Tests

```
dotnet run --project tests/Patchbay.Tests
```

GitHub also runs them on Windows, macOS and Linux after each push, and starts the demo on a tenth of a processor to check it fits a free server.

## Ideas for later

- Tickets created from email
- Single sign-on with Microsoft Entra ID
- An Android app

## Credits

Icons from [Lucide](https://lucide.dev) (ISC). Typeface [Atkinson Hyperlegible Next](https://www.brailleinstitute.org/freefont/) by the Braille Institute (SIL Open Font License).
