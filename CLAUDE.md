# DespatchWeb - Claude Code Instructions

## Running Tests

The test project uses **xUnit v3** which produces a self-contained executable. Do NOT use `dotnet test` — it fails with test discovery issues on this project.

### Backend (C# / xUnit)

```bash
# Build first
dotnet build

# Run all tests
C:/Users/jacobt/RiderProjects/despatchweb/DespatchWeb.Tests/bin/Debug/net10.0/DespatchWeb.Tests.exe

# Check for failures
C:/Users/jacobt/RiderProjects/despatchweb/DespatchWeb.Tests/bin/Debug/net10.0/DespatchWeb.Tests.exe 2>&1 | grep -E "FAIL|SUMMARY|Total:"
```

### Frontend (Vite + Vitest)

```bash
# Run specific test files matching a pattern
cd DespatchWeb.Client && npx vitest run --project unit <pattern>

# Run all unit tests (integration: --project integration)
cd DespatchWeb.Client && npx vitest run --project unit
```

The SPA is `DespatchWeb.Client/` (Vite 8, `src/`, `index.html`). `npm run build` (`tsc -b && vite build`) writes `wwwroot/dist`; `npm run dev` runs the dev server, proxying `/api` and the MVC routes to the .NET host.

## Test mocking — NSubstitute, not Moq

New C# tests use NSubstitute. Some legacy tests use Moq; migrate them when you
touch them, never add new Moq usage. `await` received-checks on async methods.
For SQLite-backed repository tests use `SqliteTestDatabase.CreateFactoryMock(context)`,
not `CreateMoqFactoryMock`.

## Code comments

Only write comments when they are necessary and useful. Prefer self-explanatory code and avoid comments that restate what the code already says. When a comment is warranted (e.g. non-obvious "why" rationale), keep it to a concise summary rather than a step-by-step narration.

## Database migrations

Schema changes go in `dbmigrationsv2\DatabaseScripts\Migrations\`
(`YYYYMMDDHHMMSS_Description.sql`), never in this repo. Load the
`legacy-db-policy` skill before writing any migration or index.

## HERE Maps overlay controls

See the `here-maps-overlay` skill before mounting a HERE map or adding control overlays around one — it has the
z-index/isolation gotcha.

## Dialog design language

See the `dfrnt-dialog-design` skill before touching any dialog in
`dialogs/` — DialogShell/Header/Footer composition, styling precedence, icons, and testing gotchas all live there.

## Frontend layout (`DespatchWeb.Client/src`)

Mirrors IntegrationManager's AdminPortal: `main.tsx` / `App.tsx` (root + `mountSpa`), `api/` (HTTP wrappers, `client.ts`, `session.ts`, query client), `components/` (shared UI, `dialogs/` + dialog registry, `layout/PageFrame`), `pages/` (one folder per page, with its `*Screen` wrapper beside it), `routes/` (route table, navigation context, guards, app loader), `hooks/`, `services/` (non-HTTP flows, toasts), `theme/`, `constants/`, `types/` (interfaces, `enums/`), `utils/`, `test/` (setup, mocks, `utils/` test helpers). Imports are relative; tests sit beside the code.

## DFRNT architecture guardrails: regressions need Steve's sign-off
Some legacy couplings have been deliberately retired. If a fix would bring one back,
STOP. Don't implement it. Tell the developer it is a regression, name the rule below,
and propose fixing the code that reads the legacy data instead.

Rules:
- Staff = tucClient.ClientTypeId 4 (Tenant) or 5 (DF Admin). DF Admin = 5 only.
  Never decide staff/admin from tucClientContact.StaffID, tucStaff, tblUser.UserGroupID,
  ucclInternal or ClientType 1.
- Permissions come from Access Control roles and role actions only.
- A staff person's tucStaff row is owned by Settings (IStaffRecordService) and linked to
  the contact by the M1 staff-contact link. Don't create, link or edit tucStaff rows
  anywhere else, and never create tblUser rows.
- tucClientContact.StaffID on a customer contact means account manager, not the caller.
- AdminManager / ClientManager are retiring. Settings is where things get set up.

Warning signs: "create a placeholder/shadow row so the FK passes", "default the legacy
column", "add the old record back so screen X works", "populate StaffID", "give them a
tblUser", "set Internal = 1", "treat UserGroupID 1 as admin".
If the quick fix touches legacy data to satisfy old code, it's the wrong layer.

Exception: a time-boxed data patch on one tenant, done by a developer with Steve's OK,
with a ticket for the real fix. Name the regression in the commit message and never
bundle it with unrelated work. (The 30 Nov 2026 M0a StaffID backfill on Cheetah/Crisis
was a sanctioned one-off under this exception.)

Source: staff identity spec (Steve, 30 Nov 2026), Appendix A / milestone M0c.
