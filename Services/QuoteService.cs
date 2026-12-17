#nullable enable
using DespatchWeb.EntityClasses;
using DespatchWeb.Interfaces;
using DespatchWeb.Models.Quotes;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Serilog;

namespace DespatchWeb.Services;

public sealed class QuoteService(
    IDbContextFactory<DespatchContext> contextFactory,
    ITenantInfoService tenantInfo,
    IJobQueryRepository jobQuery,
    IAccessKeyService accessKeys) : IQuoteService
{
    private const int ClosedQuoteDays = 90;

    public async Task<List<QuoteRowModel>> ListAsync(QuoteListRequest request, CancellationToken ct)
    {
        await using var ctx = await contextFactory.CreateDbContextAsync(ct);
        var search = string.IsNullOrWhiteSpace(request.Search) ? null : $"%{request.Search.Trim()}%";

        var rows = await ctx.Database.SqlQuery<QuoteRowModel>($"""
            SELECT j.ucjbID AS JobId, j.ucjbNumber AS JobNumber, j.ucjbClientID AS ClientId, c.ucclName AS ClientName,
                   j.ucjbFromAddr AS FromAddress, j.ucjbToAddr AS ToAddress, jt.Name AS Service, j.ucjbContact AS BookedBy,
                   q.QuotedAmount, j.ucjbAmount AS CurrentAmount, q.Source, q.CreatedUtc, q.ExpiresUtc, q.SentUtc, q.SentTo,
                   q.VoidedUtc, q.VoidReason, q.PricedToZipCentre, CAST(N'' AS nvarchar(10)) AS State
            FROM dbo.tucJobQuote q
            INNER JOIN dbo.tucJob j ON j.ucjbID = q.JobId
            LEFT JOIN dbo.tucClient c ON c.ucclID = j.ucjbClientID
            LEFT JOIN dbo.tblJobType jt ON jt.JobTypeID = j.ucjbSpeed
            WHERE q.AcceptedUtc IS NULL
              AND (q.CreatedUtc >= DATEADD(DAY, -{ClosedQuoteDays}, SYSUTCDATETIME()) OR (q.VoidedUtc IS NULL AND q.ExpiresUtc > SYSUTCDATETIME()))
              AND ({search} IS NULL OR j.ucjbNumber LIKE {search} OR c.ucclName LIKE {search} OR j.ucjbFromAddr LIKE {search}
                   OR j.ucjbToAddr LIKE {search} OR j.ucjbContact LIKE {search} OR q.SentTo LIKE {search})
            ORDER BY q.CreatedUtc DESC
            """).ToListAsync(ct);

        // Raw SQL bypasses the branch-scope filters on tucJob; a branch-limited user only sees the quotes of jobs the EF filter lets them see.
        if (ctx.CurrentIsBranchScoped && rows.Count > 0)
        {
            var ids = rows.Select(r => r.JobId).ToList();
            var visible = (await ctx.TucJobs.Where(j => ids.Contains(j.UcjbId)).Select(j => j.UcjbId).ToListAsync(ct)).ToHashSet();
            rows = rows.Where(r => visible.Contains(r.JobId)).ToList();
        }

        var now = DateTime.UtcNow;
        foreach (var row in rows)
        {
            Normalise(row, now);
        }

        return request.ShowExpired ? rows : rows.Where(r => !QuoteRules.IsClosed(r.State)).ToList();
    }

    private const string NotFoundMessage = "Quote not found.";

    public async Task<QuoteDetailModel?> GetAsync(int jobId, CancellationToken ct)
    {
        if (await jobQuery.IsJobHiddenByBranchScopeAsync(jobId)) return null;

        await using var ctx = await contextFactory.CreateDbContextAsync(ct);

        var row = (await ctx.Database.SqlQuery<QuoteRowModel>($"""
            SELECT j.ucjbID AS JobId, j.ucjbNumber AS JobNumber, j.ucjbClientID AS ClientId, c.ucclName AS ClientName,
                   j.ucjbFromAddr AS FromAddress, j.ucjbToAddr AS ToAddress, jt.Name AS Service, j.ucjbContact AS BookedBy,
                   q.QuotedAmount, j.ucjbAmount AS CurrentAmount, q.Source, q.CreatedUtc, q.ExpiresUtc, q.SentUtc, q.SentTo,
                   q.VoidedUtc, q.VoidReason, q.PricedToZipCentre, CAST(N'' AS nvarchar(10)) AS State
            FROM dbo.tucJobQuote q
            INNER JOIN dbo.tucJob j ON j.ucjbID = q.JobId
            LEFT JOIN dbo.tucClient c ON c.ucclID = j.ucjbClientID
            LEFT JOIN dbo.tblJobType jt ON jt.JobTypeID = j.ucjbSpeed
            WHERE q.JobId = {jobId}
            """).ToListAsync(ct)).FirstOrDefault();

        if (row is null)
        {
            return null;
        }

        Normalise(row, DateTime.UtcNow);

        var items = await ctx.Database.SqlQuery<QuoteItemModel>($"""
            SELECT CAST(Items AS int) AS Quantity, CAST(Weight AS float) AS Weight, Notes
            FROM dbo.tucJobItems WHERE JobID = {jobId}
            """).ToListAsync(ct);

        var breakdown = await ctx.Database.SqlQuery<QuoteChargeModel>($"""
            SELECT pb.PricingBreakdownID AS Id, pb.ChargeName AS Name, CAST(pb.ChargeAmount AS decimal(18,2)) AS Amount,
                   CAST(CASE WHEN t.Code = 'CUSTOM_CHARGE' THEN 1 ELSE 0 END AS bit) AS IsCustom
            FROM dbo.PricingBreakdown pb
            LEFT JOIN dbo.PricingBreakdownType t ON t.PricingBreakdownTypeId = pb.PricingBreakdownTypeId
            WHERE pb.JobID = {jobId}
            """).ToListAsync(ct);

        var canAdd = row.State == QuoteRules.Open && await accessKeys.HasAsync(QuoteRules.CustomChargeAccessKey);

        return new QuoteDetailModel { Quote = row, Items = items, Breakdown = breakdown, CanAddCustomCharge = canAdd };
    }

    public async Task<QuoteResult> AcceptAsync(QuoteAcceptRequest request, CancellationToken ct)
    {
        if (await jobQuery.IsJobHiddenByBranchScopeAsync(request.JobId)) return Fail(NotFoundMessage);

        await using var ctx = await contextFactory.CreateDbContextAsync(ct);

        var job = await ctx.TucJobs.AsNoTracking().FirstOrDefaultAsync(j => j.UcjbId == request.JobId, ct);
        if (job is null || !await IsQuoteAsync(ctx, request.JobId, ct))
        {
            return Fail("Quote not found.");
        }

        var timeZone = job.PickupTimeZoneId is null
            ? null
            : await ctx.TimeZones.AsNoTracking().FirstOrDefaultAsync(t => t.Id == job.PickupTimeZoneId, ct);
        var nowAtPickup = tenantInfo.GetCurrentTimeFromTimeZone(timeZone);

        DateTime ready;
        if (request.ReadyDateTime is { } chosen)
        {
            if (chosen < nowAtPickup.AddMinutes(-5))
            {
                return Fail("The ready time cannot be in the past.");
            }

            ready = chosen;
        }
        else if (request.ReadyNow)
        {
            ready = nowAtPickup;
        }
        else
        {
            return Fail("Choose when the job is ready.");
        }

        var staffId = tenantInfo.GetStaffIdOrNull();
        var staffName = staffId is null ? null : await jobQuery.GetStaffNameAsync(staffId.Value);
        var acceptedBy = $"{(string.IsNullOrWhiteSpace(staffName) ? "Dispatch" : staffName)} (staff, for the customer)";
        var order = string.IsNullOrWhiteSpace(request.OrderNumber) ? null : request.OrderNumber.Trim();

        try
        {
            var rows = await ctx.Database
                .SqlQuery<AcceptProcRow>($"EXEC dbo.UTL_stpJob_QuoteAccept @JobId = {request.JobId}, @ReadyDate = {ready}, @ReadyTime = {ready}, @AcceptedBy = {acceptedBy}, @OrderNumber = {order}")
                .ToListAsync(ct);
            Log.Information("Quote {JobId} accepted by staff {StaffId} for the customer", request.JobId, staffId);
            return new QuoteResult { Success = true, JobId = request.JobId, State = QuoteRules.Accepted };
        }
        catch (SqlException ex) when (QuoteRules.IsQuoteErrorNumber(ex.Number))
        {
            return Fail(ex.Message);
        }
    }

    public async Task<QuoteResult> VoidAsync(int jobId, CancellationToken ct)
    {
        if (await jobQuery.IsJobHiddenByBranchScopeAsync(jobId)) return Fail(NotFoundMessage);

        await using var ctx = await contextFactory.CreateDbContextAsync(ct);
        if (!await IsQuoteAsync(ctx, jobId, ct))
        {
            return Fail("Quote not found.");
        }

        try
        {
            await ctx.Database.SqlQuery<VoidProcRow>($"EXEC dbo.UTL_stpJob_QuoteVoid @JobId = {jobId}, @Reason = {"Staff"}").ToListAsync(ct);
            return new QuoteResult { Success = true, JobId = jobId, State = QuoteRules.Voided };
        }
        catch (SqlException ex) when (QuoteRules.IsQuoteErrorNumber(ex.Number))
        {
            return Fail(ex.Message);
        }
    }

    public async Task<QuoteResult> UnvoidAsync(int jobId, CancellationToken ct)
    {
        if (await jobQuery.IsJobHiddenByBranchScopeAsync(jobId)) return Fail(NotFoundMessage);

        await using var ctx = await contextFactory.CreateDbContextAsync(ct);
        if (!await IsQuoteAsync(ctx, jobId, ct))
        {
            return Fail("Quote not found.");
        }

        try
        {
            var rows = await ctx.Database.SqlQuery<UnvoidProcRow>($"EXEC dbo.UTL_stpJob_QuoteUnvoid @JobId = {jobId}").ToListAsync(ct);
            return new QuoteResult
            {
                Success = true, JobId = jobId, State = QuoteRules.Open,
                ExpiresUtc = QuoteRules.Utc(rows.FirstOrDefault()?.ExpiresUtc)
            };
        }
        catch (SqlException ex) when (QuoteRules.IsQuoteErrorNumber(ex.Number))
        {
            return Fail(ex.Message);
        }
    }

    public async Task<QuoteAddressCheckResult> CheckAddressAsync(QuoteAddressCheckRequest request, CancellationToken ct)
    {
        if (await jobQuery.IsJobHiddenByBranchScopeAsync(request.JobId))
        {
            return new QuoteAddressCheckResult { Success = false, Message = NotFoundMessage };
        }

        await using var ctx = await contextFactory.CreateDbContextAsync(ct);
        if (!await IsQuoteAsync(ctx, request.JobId, ct))
        {
            return new QuoteAddressCheckResult { Success = false, Message = "Quote not found." };
        }

        try
        {
            var row = (await ctx.Database
                .SqlQuery<AddressCheckProcRow>($"EXEC dbo.UTL_stpJob_QuoteAddressCompleted @JobId = {request.JobId}, @RepriceDone = {request.RepriceDone}")
                .ToListAsync(ct)).Single();
            return new QuoteAddressCheckResult
            {
                Success = true, Outcome = row.Outcome, PickupMiles = row.PickupMiles, DeliveryMiles = row.DeliveryMiles, ToleranceMiles = row.ToleranceMiles
            };
        }
        catch (SqlException ex) when (ex.Number is >= 50271 and <= 50279)
        {
            return new QuoteAddressCheckResult { Success = false, Message = ex.Message };
        }
    }

    public async Task<QuoteResult> AddCustomChargeAsync(QuoteCustomChargeRequest request, CancellationToken ct)
    {
        if (QuoteRules.ValidateCustomCharge(request.Description, request.Amount) is { } invalid) return Fail(invalid);
        if (await jobQuery.IsJobHiddenByBranchScopeAsync(request.JobId)) return Fail(NotFoundMessage);
        if (!await accessKeys.HasAsync(QuoteRules.CustomChargeAccessKey)) return Fail("You don't have access to add custom charges.");

        await using var ctx = await contextFactory.CreateDbContextAsync(ct);
        if (!await IsOpenQuoteAsync(ctx, request.JobId, ct)) return Fail("Custom charges can only be added to an open quote.");

        var staffId = tenantInfo.GetStaffIdOrNull();
        var staffName = staffId is null ? null : await jobQuery.GetStaffNameAsync(staffId.Value);
        var description = request.Description!.Trim();
        try
        {
            await ctx.Database.SqlQuery<ChargeProcRow>($"EXEC dbo.UTL_stpJob_AddCustomCharge @JobId = {request.JobId}, @Description = {description}, @Amount = {request.Amount}, @UserName = {staffName}").ToListAsync(ct);
            return new QuoteResult { Success = true, JobId = request.JobId, State = QuoteRules.Open };
        }
        catch (SqlException ex) when (ex.Number is >= 50251 and <= 50259)
        {
            return Fail(ex.Message);
        }
    }

    public async Task<QuoteResult> RemoveCustomChargeAsync(QuoteRemoveChargeRequest request, CancellationToken ct)
    {
        if (!await accessKeys.HasAsync(QuoteRules.CustomChargeAccessKey)) return Fail("You don't have access to remove custom charges.");
        if (await jobQuery.IsJobHiddenByBranchScopeAsync(request.JobId)) return Fail(NotFoundMessage);

        await using var ctx = await contextFactory.CreateDbContextAsync(ct);
        if (!await IsOpenQuoteAsync(ctx, request.JobId, ct)) return Fail("Custom charges can only be removed from an open quote.");

        try
        {
            await ctx.Database.SqlQuery<ChargeProcRow>($"EXEC dbo.UTL_stpJob_RemoveCustomCharge @JobId = {request.JobId}, @PricingBreakdownId = {request.PricingBreakdownId}").ToListAsync(ct);
            return new QuoteResult { Success = true, JobId = request.JobId, State = QuoteRules.Open };
        }
        catch (SqlException ex) when (ex.Number is >= 50251 and <= 50259)
        {
            return Fail(ex.Message);
        }
    }

    private static async Task<bool> IsOpenQuoteAsync(DespatchContext ctx, int jobId, CancellationToken ct) =>
        (await ctx.Database
            .SqlQuery<bool>($"SELECT CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.tucJobQuote WHERE JobId = {jobId} AND AcceptedUtc IS NULL AND VoidedUtc IS NULL AND ExpiresUtc > SYSUTCDATETIME()) THEN 1 ELSE 0 END AS bit) AS [Value]")
            .ToListAsync(ct)).Single();

    private static async Task<bool> IsQuoteAsync(DespatchContext ctx, int jobId, CancellationToken ct) =>
        (await ctx.Database
            .SqlQuery<bool>($"SELECT CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.tucJobQuote WHERE JobId = {jobId}) THEN 1 ELSE 0 END AS bit) AS [Value]")
            .ToListAsync(ct)).Single();

    private static void Normalise(QuoteRowModel row, DateTime utcNow)
    {
        row.CreatedUtc = QuoteRules.Utc(row.CreatedUtc);
        row.ExpiresUtc = QuoteRules.Utc(row.ExpiresUtc);
        row.SentUtc = QuoteRules.Utc(row.SentUtc);
        row.VoidedUtc = QuoteRules.Utc(row.VoidedUtc);
        row.State = QuoteRules.StateOf(null, row.VoidedUtc, row.VoidReason, row.ExpiresUtc, utcNow);
    }

    private static QuoteResult Fail(string message) => new() { Success = false, Message = message };

    private sealed class AddressCheckProcRow
    {
        public string Outcome { get; set; } = "";
        public decimal? PickupMiles { get; set; }
        public decimal? DeliveryMiles { get; set; }
        public int ToleranceMiles { get; set; }
    }

    private sealed class ChargeProcRow
    {
        public int PricingBreakdownId { get; set; }
        public decimal? NewJobTotal { get; set; }
    }

    private sealed class AcceptProcRow
    {
        public int JobId { get; set; }
        public decimal? Amount { get; set; }
        public decimal QuotedAmount { get; set; }
        public DateTime AcceptedUtc { get; set; }
    }

    private sealed class VoidProcRow
    {
        public int JobId { get; set; }
        public DateTime VoidedUtc { get; set; }
        public string? VoidReason { get; set; }
    }

    private sealed class UnvoidProcRow
    {
        public int JobId { get; set; }
        public DateTime? ExpiresUtc { get; set; }
    }
}
