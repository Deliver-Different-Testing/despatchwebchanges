# DESPATCH - Medical test round fixes (5 Dec 2026)

Owner: Jacob for #1167 and #1128 (he wrote every DespatchWeb file touched: `5d85c8599`, `d4cf8dd7f`, both authored "jacobt"). #1174 is SQL in dbmigrationsv2: Garry, as an add-on to his T4 work in the 23 Oct timezone tasks spec (Steve's 23 Oct split was dispatch = Jacob, app/SQL = Garry). Jacob last touched the main proc (`06dabd4`, 2 Dec), so he is the fallback.

Source: Kenneth's ticket list, Slack 4 Dec 2026 (https://urgentcouriers.slack.com/archives/C0C87DJQ1K9/p1796351616737749)

Baseline:
- despatchweb `gl/develop` `4684653d5b1603c2ca28a0a232491fddfb92caa5` (4 Dec 2026)
- dbmigrationsv2 `dd/master` `e07f0f6194e28b1d5da6693b0b8699c9d0edffa2` (4 Dec 2026). This repo has no `develop` branch on gitlab.com; `master` was read.
- api `gitlab/develop` `4a9cc33` (3 Dec 2026), read only to confirm which proc the booking API calls.
- Timezone audit `origin/docs/timezone-audit-2026-10-22` and tasks spec `origin/docs/timezone-tasks-2026-10-23` (GitHub mirror), read for overlap.

## Summary

| Ticket | Problem | Cause | Size |
|---|---|---|---|
| #1167 | Typing a number plate in Driver management > Select driver offers no driver. Same in After hours schedule > Add schedule. | Two causes. Driver details: the server finds the driver, but the Mantine `Autocomplete` filters the returned labels against the typed text, and the label has no plate in it. After hours: that picker calls a different endpoint (`courier/AllActiveSearch`) which does not search the plate at all. | S |
| #1174 | Pickup Notes and Delivery Notes written at booking show NZ time on a Pacific tenant (21 hours ahead). | The booking procs insert the `tucNote` rows with `CURRENT_TIMESTAMP`. The SQL server clock is NZ. Despatch reads `tucNote.CreatedDate` as tenant wall-clock. A June 2025 fix was overwritten by a later whole-proc ALTER. | M |
| #1128 (similar, included) | Job Search shows every job with the same job number, whatever the date filter. | By design since `d4cf8dd7f` (#891, 25 Nov): an exact job number match skips the date window. Job numbers repeat over time, so old jobs come back. | S |

## #1167 Driver search does not find a driver by number plate

### What Kenneth saw
Medical staging, Despatch build of 26 Nov. Plate saved on a driver in Settings. In Driver management > Driver details > Select driver, typing the plate offers nothing. `GET /courier/SearchAllCouriers?searchTerm=TSTVOID20` returned driver 20, but the list stayed empty. Typing part of the name works. Same result in After hours schedule > Add schedule.

### Cause A: Driver details (confirmed in code)
The server side is right. `Repositories/CourierRepository.cs:751-774` `SearchAllCouriersAsync` matches the plate (line 760) and returns a label built from code and name only:

```csharp
|| EF.Functions.Like(c.UccrReg, searchPattern)
...
.Select(c => new Suggestion
{
    Id = c.UccrId,
    Text = $"{c.Code} - {c.UccrName} {c.UccrSurname}"
})
```

The client then throws the match away. `DespatchWeb.Client/src/pages/driver-management/components/DriverDetailsTab.tsx:72-80`:

```tsx
<Autocomplete
    size="xs"
    label="Select driver"
    maw={400}
    value={searchText}
    onChange={handleDriverSelect}
    data={Array.from(new Set(searchResults.map(option => option.text)))}
    rightSection={isSearching ? <Loader size={16} aria-label="Searching drivers"/> : undefined}
/>
```

Mantine's `Autocomplete` filters `data` against `value` by default, and no `filter` prop is passed. The typed text is `TSTVOID20`. The only option is `20 - <first name> <surname>`. The label does not contain the plate, so Mantine hides it. The same thing hides any driver matched by email, mobile or vehicle model (lines 759-763 of the repository), not only by plate.

Second effect of the same design, worth fixing in the same change: `handleDriverSelect` (lines 46-50) puts the chosen label into `searchText`, which fires a new search for the text `20 - John Smith`. None of the LIKE clauses in `SearchAllCouriersAsync` match a string of that shape, so the search should come back empty and the "No drivers match that search" line (same file, just below the picker) can show under a driver that was just picked. Read from code, not seen on screen: please confirm on staging while fixing.

#1026 (Done, `5d85c8599`, 25 Nov) added the plate to the server query and to the details card. It did not change this picker, which is why the 27 Nov release note said plate search works and it does not.

### Cause B: After hours schedule > Add schedule (confirmed in code)
This picker does not call `SearchAllCouriers`. `DespatchWeb.Client/src/components/dialogs/edit-afterhours-dialog/EditAfterhoursDialog.tsx:71-75` uses `useCourierSearch` (`hooks/useCourierApi.ts`), which calls `courier/AllActiveSearch`. That lands in `Repositories/CourierRepository.cs:314-321` `AllActiveCouriersAsync`:

```csharp
var query = Context.TucCouriers.ForCandidateList(Context)
    .Where(c =>
        c.Active == true
        && EF.Functions.Like(
            c.Code + " " + c.UccrName + " " + c.UccrSurname,
            $"%{searchTerm}%"
        )
    );
```

Code and name only. The plate is never searched. The picker here is the shared `SearchSelect` (`components/common/search-select/SearchSelect.tsx`), which shows whatever the server returns, so there is no client filter problem on this one.

### Fix
1. `DriverDetailsTab.tsx`: replace the Mantine `Autocomplete` with the shared `SearchSelect<FleetOption>` (same component the after-hours dialog, Change courier and Dispatch dialogs use). Keep `selected: FleetOption | null` in state, drive `useDriverSearch` from `onSearchChange`, and set `selectedDriverId` from the chosen option's `id`. This removes the label-equality lookup in `handleDriverSelect` and the re-search on select. Minimum alternative if the swap is not wanted: pass `filter={({options}) => options}` to the `Autocomplete` so it stops re-filtering server results. The swap is the better fix because it also removes the empty re-search.
2. `CourierRepository.AllActiveCouriersAsync` (line 314): add the plate to the predicate, keeping the existing concatenated match:
   `|| EF.Functions.Like(c.UccrReg, $"%{searchTerm}%")`
   See D1: this method feeds every dispatch courier picker, so all of them gain plate search.
3. Show why a row matched. In both methods, when the match came from the plate, the label gives no clue. Append the plate when it is set: `Text = c.UccrReg == null || c.UccrReg == "" ? "<code> - <name>" : "<code> - <name> (<plate>)"`. See D2.
4. Tests:
   - `DriverDetailsTab` test: mock `searchAllCouriers('TSTVOID20')` returning `[{id: 20, text: '20 - Test Driver'}]`, type the plate, assert the option is offered and selecting it loads driver 20.
   - `DespatchWeb.Tests/Repositories/CourierDriverManagementListTests.cs` already covers `SearchAllCouriersAsync("NZX")` (line 581). Add the same case for `AllActiveCouriersAsync`.

No migration. No grants.

### Done when
- On any tenant, typing a saved plate in Driver management > Driver details > Select driver offers that driver, and picking it shows the details with no "No drivers match" line.
- Typing the plate in After hours schedule > Add schedule > Search driver offers that driver.
- Typing a name or code still works in both.

## #1174 Notes written at booking show New Zealand time

### What Kenneth saw
Medical staging (Pacific tenant). E928BIO booked 3 Dec 2026 2:18 PM PST. Pickup Notes and Delivery Notes in Job details read Dec 4, 2026 11:18 AM. That is NZDT (UTC+13) against PST (UTC-8): 21 hours. An internal note added in Despatch at 2:26 PM PST reads correctly.

### Cause (confirmed in code)
Read side. Despatch treats `tucNote.CreatedDate` as tenant wall-clock and only attaches the tenant offset, with no conversion. `Repositories/NoteRepository.cs:773-775`:

```csharp
note.CreatedDate = TimeZoneHelper.SetDateTimeWithTimeZone(note.CreatedDate, tenantTimeZone);
```

Despatch's own writes follow that rule: `NoteRepository.cs:116,157,196` stamp `clock.TenantNow`. That is why the internal note is right.

Write side. The booking procs stamp the SQL server clock. The RDS instance is `New Zealand Standard Time` (audit section 3, confirmed 22 Oct). Current definition of `dbo.DD_stpJob_Excelerator_Insert` (the proc the booking API calls: api `Models/DespatchContextProcedures.cs:918`), last altered in `DatabaseScripts/Migrations/20261202170000_AccessorialFuelLineLinkAndRuleErrorLog.sql:1130-1146`:

```sql
INSERT INTO tucNote (NoteTypeID, JobID, JobBookingID, NoteText, IsImportant, CreatedDate, CreatedBy, UpdatedDate, UpdatedBy)
VALUES (@PickupNoteID, @JobID, null, @PickupNotes, 0, CURRENT_TIMESTAMP, @BookingStaffID, CURRENT_TIMESTAMP, @BookingStaffID)
```

Four inserts in that proc (pickup and delivery, recurring and one-off), all `CURRENT_TIMESTAMP`.

This is a regression of an earlier fix. `20250617141306_FixNotesTimeZone.sql` ("Fix: fix notes created with NZD time zone", 17 Jun 2025) changed these inserts to `@Bookdate`. `20250704115815_BookSchedulerRates.sql` still had it. A later whole-proc ALTER went back to `CURRENT_TIMESTAMP` and every ALTER since has carried it. `@Bookdate` was not a good value anyway: it is the job's ready time, so a prebooked job got a note dated in the future.

I am confident of the mechanism. Which of the booking procs Medical's Booking page hit for E928BIO was not traced end to end (LIKELY `DD_stpJob_Excelerator_Insert`). It does not change the fix, because every booking proc has the same line (list below).

### Where this sits in the timezone audit
- It is not one of F1 to F16. It is the audit's section 3 server-clock row ("every row written by a DB default, trigger or proc GETDATE() carries NZ wall-clock") and milestone M4 ("Replace getdate() defaults"). F8 is the neighbour (notes carry no zone label) but is a display finding, not this bug.
- It is the same defect class as W2 in the 23 Oct tasks spec (SQL writers stamp NZ on `tucEvent`), which T4 fixes with `dbo.UTL_GetTenantLocalDateTime()`. That spec covers `tucEvent` only and lists notes under "Not in this spec". This section extends T4 to `tucNote`. It does not repeat T4.
- T4.1 (confirm `TenantSettings` has a `TimeZone` row on every tenant DB) is a hard dependency here too. `UTL_GetTenantLocalDateTime()` (`20260324092120_FixGetTeanantTime.sql`) falls back to `New Zealand Standard Time` when the row is missing, so the fix would silently do nothing on a tenant without it.

### Fix: write side
Read-side conversion is the wrong place. `tucNote.CreatedDate` holds tenant wall-clock for app-written rows and NZ wall-clock for proc-written rows in the same column, and the read path cannot tell them apart. Fix the writers.

1. New migration in dbmigrationsv2, suggested name `<timestamp>_BookingNotesStampTenantLocalTime.sql`. In each proc below, replace `CURRENT_TIMESTAMP` in the `tucNote` insert (both `CreatedDate` and `UpdatedDate`) with a local variable set once at the top:
   ```sql
   DECLARE @NoteNow datetime = dbo.UTL_GetTenantLocalDateTime()
   ```
   and add `CreatedDateUtc` to the column list with `GETUTCDATE()`. `EntityClasses/TucNote.cs:34` has `CreatedDateUtc` (nullable); Despatch's archive path already fills it (`NoteRepository.cs:420,448`). Check the column exists on `tucNote` in the live DB before relying on it; I read the EF entity, not the table.
2. Procs whose latest definition in `dd/master` inserts `tucNote` with `CURRENT_TIMESTAMP` (found by taking the last `ALTER/CREATE PROCEDURE` per proc name in file-name order; please re-check against `sys.sql_modules` on a tenant DB before editing, since whole-proc ALTERs are how this regressed):

   | Proc | Last altered in | Note inserts |
   |---|---|---|
   | `DD_stpJob_Excelerator_Insert` | `20261202170000_AccessorialFuelLineLinkAndRuleErrorLog.sql` | 4 |
   | `DD_stpJob_NationWideFlight_Insert` | `20261112100700_DDstpJobNationWideFlightInsert_AfterHoursStatusFromCharge.sql` | 4 |
   | `NP_stpJob_NationWideFlight_Insert` | `20261014120000_NationwideDangerousGoodsRates.sql` | 4 |
   | `UTL_stpJob_InsertFromTblBulkJob` | `20261029163409_ScheduleOnHoldRelease.sql` | 2 |
   | `DD_stpJob_CreateInitialPhaseRecurringJobs` | `20260820170103_FixNZUnknownSuburbRecurring.sql` | 2 |
   | `DD_stpJob_CreateNationwideFlightInitialPhaseRecurringJobs` | `20260818182434_ClientReferenceExpansion.sql` | 2 |
   | `NP_stpJob_SDShorthaul_Insert` | same | 4 |
   | `UTL_stpJob_Insert_Rated` | same | 4 |
   | `UTL_stpJob_NationWide_Insert` | same | 4 |
   | `UTL_stpJob_NationWide_PickupJobInsert` | same | 4 |
   | `UTL_stpJob_NationWide_HamiltonDeliveryJob_Insert` | same | 4 |
   | `UTL_stpJob_Truck_Insert` | same | 4 |
   | `UTL_stpJob_Topup_Insert_Rated` | same | 1 |
   | `WS_stpJob_Insert_FromParent` | same | 4 |
   | `UTL_stpJobBooking_InsertJob` | `20260721160000_AddDimensionsTypeToInitialPhaseJobs.sql` | 1 |
   | `RVW_stpMissingJob` | `20261126150000_MissingJobClosedParentStaysClosed.sql` | 1 |
   | `RVW_stpUpdateJob` | `20260414124126_FixRunViewerNotesDuplicates.sql` | 1 |

   `DD_stpJob_Excelerator_Insert` is the one confirmed on the booking API path, so it goes first. Which of the others a non-NZ tenant reaches today was not traced. See D3.
3. Table default. `DF_tucNote_CreatedDate` and `DF_tucNote_UpdatedDate` are `GETDATE()` (re-set by `20251203213823_RevertTucNoteandTucNoteArchiveChanges.sql:43,46` after a `GETUTCDATE()` attempt was reverted the same day). Change both to `DEFAULT (dbo.UTL_GetTenantLocalDateTime())`, matching what T4.2 does for `DF_tucEvent_ucevDueTime`. This catches any insert that omits the column (for example `RVW_stpUpdateJob` lists `CreatedDate` but not `UpdatedDate`). Same for `tucNoteArchive` (lines 74, 77).
4. Stop the regression coming back. Add a line to the migration header and to the repo's migration README or PR template: "booking procs: never `CURRENT_TIMESTAMP`/`GETDATE()` into `tucNote`". A cheap guard is a CI grep on new migration files for `tucNote` inserts containing `CURRENT_TIMESTAMP` or `GETDATE()`.
5. Grants: none. No new objects. `ALTER PROCEDURE` keeps existing EXECUTE grants. The function is `dbo`-owned and called from `dbo` procs, so ownership chaining covers it. If a default constraint is changed to call the function, inserts by app logins do not need EXECUTE on it for the default to fire, but confirm on staging with the booking API login and the Despatch login (one booking, one Despatch note).
6. No DespatchWeb code change.

### Done when
- T4.1 pre-check done: `SELECT SettingValue FROM dbo.TenantSettings WHERE SettingKey = 'TimeZone'` returns the right Windows zone on Medical staging and prod.
- Book a job with pickup and delivery notes on Medical staging Booking. In Despatch > Job details both notes show the booking time in Pacific, within a minute of the internal note Despatch writes.
- Same test on an NZ tenant (Urgent staging) shows no change.
- `SELECT TOP 5 CreatedDate, CreatedDateUtc FROM tucNote ORDER BY NoteId DESC` on Medical staging shows `CreatedDate = CreatedDateUtc - 8 h` (PST).

## #1128 Job Search returns all jobs with the same job number, ignoring the date filter

### What was reported
30 Nov 2026, no tenant given: "Job search page bringing up all jobs with same ref number irrespective of date whether the filter is on or not", example E256T, "since the release 27th Nov".

### Cause (confirmed in code)
Deliberate behaviour added by `d4cf8dd7f` "Speed up job search and job detail (#891)" (jacobt, 25 Nov, in the 27 Nov release). When any job, live or archived, has exactly the typed number, the search switches to the Exact tier, and the Exact tier drops the date window. `Repositories/JobRepository.PodSearch.cs`:

```csharp
// ResolveJobNumberMatchAsync, lines 294-305
if (await live.Where(j => j.UcjbNumber == term).Select(j => j.UcjbId)
        .Concat(archived.Where(j => j.UcjbNumber == term).Select(j => j.UcjbId))
        .TagWith("PodSearch - Exact Job Number Probe")
        .AnyAsync(cancellationToken))
{
    return JobNumberMatch.Exact;
}
```

```csharp
// BuildPodSearchQueries, lines ~388-405
if (!exact)
{
    live = live.Where(j => j.UcjbDate >= fromDate && j.UcjbDate < toExclusive);
    ...
}
if (exact)
{
    live = live.Where(j => j.UcjbNumber.StartsWith(term)
                           && (j.UcjbNumber == term || (j.UcjbDate >= fromDate && j.UcjbDate < toExclusive)));
```

So `E256T` returns every job ever numbered `E256T`, plus in-window numbers that start with it. The rows outside the dates are only flagged (`OutsideDateRange`, shown in `JobListTable.tsx:849`). On a tenant whose job numbers are reused over the years, that is a long list of old jobs. The design assumed a job number is unique.

### Fix
See D4. Recommended: keep the any-date reach (it is why a dispatcher can find an old job without touching the dates) but stop it flooding the list.
1. In the Exact tier, apply the date window to exact matches when at least one exact match is inside the window. Only fall back to any-date when no exact match is inside the window.
2. In that fallback, return the most recent exact match only, and reuse the existing "matches outside the dates, widen?" notice (`jobSearchNotice.ts`, `JobSearchMatchBar.tsx`, `FindJobNumberOutsideWindowAsync`) to say how many older jobs share the number.
3. Tests: extend `DespatchWeb.Tests/.../JobRepositoryPodSearchJobNumberTests.cs` with two jobs sharing a number, one inside and one outside the window: only the inside one returns. And both outside: newest returns, notice count = 1.

### Done when
- Searching a reused job number with a date range that holds one of them returns that one only.
- Searching a job number that exists only outside the range still finds the newest one and offers to widen the dates.
- Search time for an exact number is unchanged (still an index seek on `ucjbNumber`).

## Decisions for Steve

- D1 (#1167). Add plate matching to `AllActiveCouriersAsync`, which feeds every dispatch courier picker (Create job, Split job, Change courier, Dispatch, Recurring jobs toolbar, After hours), or only to the after-hours picker? Recommendation: all of them. One predicate, one behaviour, and dispatchers will expect plate search everywhere once it works in one place. Risk: a short term such as "12" now also matches plates, so lists get a little longer.
- D2 (#1167). Show the plate in the option label, `20 - John Smith (TSTVOID20)`? Recommendation: yes, only when a plate is set. Without it a plate match looks like a random driver.
- D3 (#1174). Fix all 17 procs in one migration, or `DD_stpJob_Excelerator_Insert` now and the rest later? Recommendation: all 17 in one go. It is a mechanical one-line change per insert, and leaving any behind keeps the mixed column.
- D4 (#1128). Exact job number: (a) respect the date filter when a match is inside it, newest-only fallback otherwise (recommended), (b) always respect the date filter, as before 27 Nov, or (c) leave as is and treat as "working as designed". (b) is the smallest change but brings back "I typed the number and got nothing".
- D5 (#1174). Backfill existing booking notes on non-NZ tenants (shift `CreatedDate` for Pickup/Delivery note rows written by procs)? Recommendation: no. Old rows cannot be told apart from correct ones with certainty. New bookings are right from the release on.

## Already covered / Not included

Already covered:
- None of #1167, #1174, #1128 appear in any `docs/` or `.md` on any remote branch of despatchweb, or in the memory notes.
- #1026 (Done, released 27 Nov): plate shown in Driver details and matched server side. #1167 is the part it missed.
- #1074 (Done, Kerran, `bug-uc-1074`): Booking site job details showed the booked time in NZ. Same root (NZ server clock) on a different surface; not reopened here.
- Timezone tasks spec 23 Oct, T4/T5 (Garry): `tucEvent` writers. #1174 extends it to `tucNote`; T4.1 is shared.

Not included:
- #1114 (job label QR holds the job number, not the piece barcode): not investigated, cause not found. Label printing appears to go through external packages (commit `6064b9fba` "Take DeliverDifferent.AlertLabel.Data 1.0.10 and DeliverDifferentReporting 2.0.56"), so the cause is probably outside this repo and not cheap to find here. Needs its own look, and it touches driver-app scanning.
- #1124 (Send to partner agent email message is un-editable): not investigated. The ticket is two lines with no steps, and it sits beside the partner-job cluster that is owned elsewhere. Suggest folding it into that cluster.
- Partner-job cluster #1070, #1071, #1079, #1107, #1108, #1109 and #1069: owned, excluded by instruction.

## Milestones

| Key | Title | Done when |
|---|---|---|
| M0 | Confirm causes and reply with plan | Dev has reproduced #1167 (both pickers) and #1174 on Medical staging, re-checked the proc list against `sys.sql_modules`, run the T4.1 `TenantSettings` check, and replied with the plan and answers needed on D1 to D5 |
| M1 | #1167 Driver details picker shows server matches | Plate, email and mobile searches offer the driver in Driver management > Select driver; no "No drivers match" line after picking; component test added |
| M2 | #1167 Plate search in shared courier pickers | `AllActiveCouriersAsync` matches the plate (scope per D1), label shows the plate (per D2), repository test added; After hours > Add schedule finds a driver by plate |
| M3 | #1174 Booking notes stamped in tenant time | T4.1 `TenantSettings` check passed; migration `BookingNotesStampTenantLocalTime` merged (procs per D3, `tucNote`/`tucNoteArchive` defaults); new booking on Medical staging shows Pacific time on Pickup and Delivery notes; NZ tenant unchanged |
| M4 | #1128 Exact job number respects the date filter | Behaviour per D4 merged with tests; reused job number returns only in-range jobs |
| M5 | Released to staging and Kenneth retests | All of the above on Medical staging; Kenneth retests #1167 and #1174, reporter retests #1128; tickets moved on |
