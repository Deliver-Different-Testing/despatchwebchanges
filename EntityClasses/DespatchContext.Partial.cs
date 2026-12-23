#nullable enable annotations
using System.Diagnostics;
using DespatchWeb.Constants;
using DespatchWeb.Enums;
using DespatchWeb.Helpers;
using DespatchWeb.Interceptors;
using DespatchWeb.Interfaces;
using DespatchWeb.Models;
using DespatchWeb.Models.Dto;
using Microsoft.EntityFrameworkCore;

namespace DespatchWeb.EntityClasses;

public partial class DespatchContext
{
    private readonly IScopeProvider? _scopeProvider;

    public virtual DbSet<SignUpPageSetting> SignUpPageSettings { get; set; }
    public virtual DbSet<DeductionType> DeductionTypes { get; set; }
    public virtual DbSet<ExtraPaymentType> ExtraPaymentTypes { get; set; }
    public virtual DbSet<CourierDeduction> CourierDeductions { get; set; }
    public virtual DbSet<CourierDeductionLine> CourierDeductionLines { get; set; }
    public virtual DbSet<CourierExtraPayment> CourierExtraPayments { get; set; }
    public virtual DbSet<CourierExtraPaymentLine> CourierExtraPaymentLines { get; set; }
    public virtual DbSet<JobCustom> JobCustoms { get; set; }
    public virtual DbSet<JobCustomsCommodity> JobCustomsCommodities { get; set; }

    private ScopeContext CurrentScope =>
        _scopeProvider?.Scope ?? ScopeContext.BackgroundContext;

    public bool CurrentBypassFilters =>
        CurrentScope.BypassFilters
        || CurrentScope.IsDfAdmin
        || ((CurrentScope.IsTenant || CurrentScope.IsInternal) && !CurrentScope.IsBranchScoped);

    public int? CurrentNpAgentId => CurrentScope.NpAgentId;
    public bool CurrentIsNetworkPartner => CurrentScope.IsNetworkPartner;
    public bool CurrentIsAgentScoped => CurrentScope.IsAgentScoped;
    public bool CurrentIsClientDriver => CurrentScope.IsClientDriver;
    public bool CurrentIsCustomerScoped => CurrentScope.IsCustomerScoped;
    public int? CurrentClientId => CurrentScope.ClientId;

    public DespatchContext(DbContextOptions<DespatchContext> options, IScopeProvider scopeProvider)
        : this(options)
    {
        _scopeProvider = scopeProvider;
    }

    private static readonly Func<DespatchContext, int, Task<bool>> IsLiveJobCompiled =
        EF.CompileAsyncQuery((DespatchContext context, int jobId) =>
            context.TucJobs.Any(j => j.UcjbId == jobId));


    private static readonly Func<DespatchContext, int, Task<bool>> IsLivePartnerJobCompiled =
        EF.CompileAsyncQuery((DespatchContext context, int jobId) =>
            context.TucJobs.Any(j => j.UcjbId == jobId && j.PartnerJobGuid.HasValue));

    private static readonly Func<DespatchContext, int, Task<bool>> IsArchivedPartnerJobCompiled =
        EF.CompileAsyncQuery((DespatchContext context, int jobId) =>
            context.TucJobArchives.Any(j => j.UcjbId == jobId && j.PartnerJobGuid.HasValue));

    private static readonly Func<DespatchContext, int, Task<bool>> IsOutboundPartnerJobCompiled =
        EF.CompileAsyncQuery((DespatchContext context, int jobId) =>
            context.TucJobs.Where(j => j.UcjbId == jobId).Any(PartnerJobDirection.IsOutbound));

    // A leg that went live while its parent is still parked in tblBulkJob carries the bulk parent's
    // id in ParentId (ParentId == BulkParentId) until the parent is released. Bulk ids overlap tucJob
    // ids, so the parent is read through the bulk row's released JobId instead, or treated as absent.
    private static readonly Func<DespatchContext, int, Task<int>> GetEffectiveJobIdCompiled =
        EF.CompileAsyncQuery((DespatchContext context, int jobId) =>
            context.TucJobs
                .Where(j => j.UcjbId == jobId)
                .Select(j => j.BulkParentId != null && j.ParentId == j.BulkParentId
                    ? context.TblBulkJobs
                        .Where(b => b.BulkJobId == j.BulkParentId)
                        .Select(b => b.JobId)
                        .FirstOrDefault() ?? j.UcjbId
                    : j.ParentId ?? j.UcjbId)
                .FirstOrDefault());

    private static readonly Func<DespatchContext, int, Task<int>> GetEffectiveArchiveJobIdCompiled =
        EF.CompileAsyncQuery((DespatchContext context, int jobId) =>
            context.TucJobArchives
                .Where(j => j.UcjbId == jobId)
                .Select(j => j.BulkParentId != null && j.ParentId == j.BulkParentId
                    ? context.TblBulkJobs
                        .Where(b => b.BulkJobId == j.BulkParentId
                                    && context.TucJobArchives.Any(p => p.UcjbId == b.JobId))
                        .Select(b => b.JobId)
                        .FirstOrDefault() ?? j.UcjbId
                    : j.ParentId ?? j.UcjbId)
                .FirstOrDefault());

    // A leg released from bulk before its parent keeps the parent's tblBulkJob id in ParentId, so the
    // parent only counts when it is a row in the same table; otherwise the job is its own owner.
    private static readonly Func<DespatchContext, int, Task<int?>> GetEffectiveExistingJobIdCompiled =
        EF.CompileAsyncQuery((DespatchContext context, int jobId) =>
            context.TucJobs
                .Where(j => j.UcjbId == jobId)
                .Select(j => (int?)(j.BulkParentId != null && j.ParentId == j.BulkParentId
                    ? context.TblBulkJobs
                        .Where(b => b.BulkJobId == j.BulkParentId
                                    && context.TucJobs.Any(p => p.UcjbId == b.JobId))
                        .Select(b => b.JobId)
                        .FirstOrDefault() ?? j.UcjbId
                    : j.ParentId != null && context.TucJobs.Any(p => p.UcjbId == j.ParentId)
                        ? j.ParentId.Value
                        : j.UcjbId))
                .FirstOrDefault());

    private static readonly Func<DespatchContext, int, Task<int?>> GetEffectiveExistingArchiveJobIdCompiled =
        EF.CompileAsyncQuery((DespatchContext context, int jobId) =>
            context.TucJobArchives
                .Where(j => j.UcjbId == jobId)
                .Select(j => (int?)(j.BulkParentId != null && j.ParentId == j.BulkParentId
                    ? context.TblBulkJobs
                        .Where(b => b.BulkJobId == j.BulkParentId
                                    && context.TucJobArchives.Any(p => p.UcjbId == b.JobId))
                        .Select(b => b.JobId)
                        .FirstOrDefault() ?? j.UcjbId
                    : j.ParentId != null && context.TucJobArchives.Any(p => p.UcjbId == j.ParentId)
                        ? j.ParentId.Value
                        : j.UcjbId))
                .FirstOrDefault());

    private static readonly Func<DespatchContext, int, Task<int>> GetEffectiveBulkJobIdCompiled =
        EF.CompileAsyncQuery((DespatchContext context, int bulkJobId) =>
            context.TblBulkJobs
                .Where(j => j.BulkJobId == bulkJobId)
                .Select(j => j.BulkParentId ?? j.BulkJobId)
                .FirstOrDefault());

    private static readonly Func<DespatchContext, int, Task<int>> GetEffectiveJobBookingIdCompiled =
        EF.CompileAsyncQuery((DespatchContext context, int jobBookingId) =>
            context.TucJobBookings
                .Where(j => j.UcbkId == jobBookingId)
                .Select(j => j.BookingParentId ?? j.UcbkId)
                .FirstOrDefault());

    private static readonly Func<DespatchContext, int, Task<bool>> IsJobArchivedCompiled =
        EF.CompileAsyncQuery((DespatchContext context, int jobId) =>
            context.TucJobArchives.Any(j => j.UcjbId == jobId));

    private static readonly Func<DespatchContext, int, Task<int?>> GetJobParentIdCompiled =
        EF.CompileAsyncQuery((DespatchContext context, int jobId) =>
            context.TucJobs
                .Where(j => j.UcjbId == jobId)
                .Select(j => j.BulkParentId != null && j.ParentId == j.BulkParentId
                    ? context.TblBulkJobs
                        .Where(b => b.BulkJobId == j.BulkParentId)
                        .Select(b => b.JobId)
                        .FirstOrDefault()
                    : j.ParentId)
                .FirstOrDefault());

    private static readonly Func<DespatchContext, Task<int?>> GetEconomySpeedIdCompiled =
        EF.CompileAsyncQuery((DespatchContext context) =>
            context.TucJobTypes
                .Where(s => s.UcjtName == "Economy")
                .Select(s => (int?)s.UcjtId)
                .FirstOrDefault());

    private static readonly Func<DespatchContext, Task<DateTime?>> GetEcoDeliveryTimeCompiled =
        EF.CompileAsyncQuery((DespatchContext context) =>
            context.TblEcoSettings
                .Select(x => x.EconomyDeliveryTime)
                .FirstOrDefault());

    private static readonly Func<DespatchContext, int, bool, Task<bool>> DoesAddressMatchAirportComplied =
        EF.CompileAsyncQuery((DespatchContext context, int jobId, bool isPickupAddress) =>
            context.TucJobs
                .Where(j => j.UcjbId == jobId)
                .Any(j => context.TblAirports
                    .Any(a => a.AddressLine2 == (isPickupAddress ? j.PickupAddressLine2 : j.DeliveryAddressLine2))));

    private static readonly Func<DespatchContext, DateTime, bool, IAsyncEnumerable<ActiveCourierDto>>
        GetActiveCouriersCompiled = EF.CompileAsyncQuery((DespatchContext context, DateTime today, bool excludeClientDrivers) =>
            context.TucCouriers
                .Where(c => !excludeClientDrivers || c.NpAgentId == null || c.NpAgent.AgentKind != AgentKinds.ClientDriver)
                .Where(c => c.Active &&
                            (c.SendJobsViaSms ||
                             c.SendAlertSms ||
                             (c.CourierLogInOut != null &&
                              c.CourierLogInOut.LogInTime.Date == today.Date &&
                              c.CourierLogInOut.LogOutTime == null)))
                .OrderBy(c => c.Code)
                .Select(c => new ActiveCourierDto
                {
                    CourierId = c.UccrId,
                    Code = c.Code,
                    Name = c.UccrName + " " + c.UccrSurname,
                    DangerousGoods = c.UccrDangerousGoods == 1,
                    DgLicenseExpiry = c.DglicenseExpiry
                }));

    private static readonly Func<DespatchContext, NoteType, Task<bool>> ConfirmNoteTypeExistsCompiled =
        EF.CompileAsyncQuery((DespatchContext context, NoteType noteType) =>
            context.TucNoteTypes.Any(n => n.NoteTypeId == (int)noteType));

    private static readonly Func<DespatchContext, int, DateTime, Task<ActiveCouriersViewModel>> GetCourierByIdCompiled =
        EF.CompileAsyncQuery((DespatchContext context, int courierId, DateTime now) =>
            context.TucCouriers
                .Where(c => c.UccrId == courierId)
                .Select(c => new ActiveCouriersViewModel
                {
                    Code = c.Code,
                    Name = c.UccrName,
                    CourierId = c.UccrId,
                    DangerousGoods = c.UccrDangerousGoods == 1,
                    DGLicenseExpiry = c.DglicenseExpiry,
                    VehicleType = c.UccrVehicle,
                    IsActive = c.Active == true && (
                        c.SendJobsViaSms == true ||
                        c.SendAlertSms == true ||
                        (c.SendJobsViaSms == false &&
                         c.CourierLogInOut != null &&
                         c.CourierLogInOut.LogInTime.Date == now.Date &&
                         c.CourierLogInOut.LogOutTime == null)
                    )
                })
                .FirstOrDefault());


    private static readonly Func<DespatchContext, IAsyncEnumerable<Suggestion>> GetAllVehicleSizesCompiled =
        EF.CompileAsyncQuery((DespatchContext context) =>
            context.VehicleSizes
                .OrderBy(v => v.VehicleName)
                .Select(v => new Suggestion { Id = v.VehicleSizeId, Text = v.VehicleName }));

    private static readonly Func<DespatchContext, IAsyncEnumerable<Suggestion>> GetAllRegionsCompiled =
        EF.CompileAsyncQuery((DespatchContext context) =>
            context.TblBulkRegions
                .OrderBy(r => r.Name)
                .Select(r => new Suggestion { Id = r.BulkRegionId, Text = r.Name }));

    private static readonly Func<DespatchContext, IAsyncEnumerable<Suggestion>> GetAllSpeedsCompiled =
        EF.CompileAsyncQuery((DespatchContext context) =>
            context.TucJobTypes
                .OrderBy(r => r.UcjtName)
                .Select(r => new Suggestion { Id = r.UcjtId, Text = r.UcjtName }));

    private static readonly Func<DespatchContext, int, IAsyncEnumerable<TucNoteViewModel>>
        GetActiveNotesByJobIdCompiled =
            EF.CompileAsyncQuery((DespatchContext context, int jobId) =>
                context.TucNotes
                    .Where(n => n.JobId == jobId)
                    .OrderByDescending(n => n.CreatedDate)
                    .Select(NoteMappings.ActiveNoteMap));

    private static readonly Func<DespatchContext, int, Task<int>> GetUnreadMessageCountCompiled =
        EF.CompileAsyncQuery((DespatchContext context, int staffId) =>
            context.TucManualMessages
                .Count(m => m.UcmmSendToStaffId == staffId && !m.Read)
        );

    private static readonly Func<DespatchContext, int, Task<TucNoteViewModel>> GetActiveNoteByIdCompiled =
        EF.CompileAsyncQuery((DespatchContext context, int noteId) =>
            context.TucNotes
                .Where(x => x.NoteId == noteId)
                .Select(NoteMappings.ActiveNoteMap)
                .FirstOrDefault());

    private static readonly Func<DespatchContext, string, Task<bool>> JobNumberExistsAsyncCompiled =
        EF.CompileAsyncQuery((DespatchContext context, string jobNumber) =>
            // Job numbers are unique across the whole tenant, so this ignores the scope filters: a branch-limited user must
            // not be handed a number that a job outside their branches already holds.
            context.TucJobs.IgnoreQueryFilters().Any(j => j.UcjbNumber == jobNumber));

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder.AddInterceptors(BranchJobContextInterceptor.Instance, SlowSqlCommandInterceptor.Instance);

#if DEBUG
        if (Debugger.IsAttached)
        {
            optionsBuilder.LogTo(Console.WriteLine,
                    [DbLoggerCategory.Database.Command.Name],
                    LogLevel.Information)
                .EnableSensitiveDataLogging();
        }
#endif
    }

    public async Task<bool> JobNumberExistsAsync(string jobNumber) =>
        await JobNumberExistsAsyncCompiled(this, jobNumber);

    public async Task<TucNoteViewModel> GetActiveNotesByNoteIdAsync(int noteId) =>
        await GetActiveNoteByIdCompiled(this, noteId);

    public async Task<IReadOnlyList<TucNoteViewModel>> GetActiveNotesByJobIdAsync(int jobId) =>
        await GetActiveNotesByJobIdCompiled(this, jobId).ToListAsync();

    public async Task<int> GetUnreadMessageCountAsync(int staffId, DespatchContext? context) =>
        await GetUnreadMessageCountCompiled(context ?? this, staffId);

    public async Task<IReadOnlyList<Suggestion>> GetAllVehicleSizesAsync() =>
        await GetAllVehicleSizesCompiled(this).ToListAsync();

    public async Task<IReadOnlyList<Suggestion>> GetAllRegionsAsync() =>
        await GetAllRegionsCompiled(this).ToListAsync();

    public async Task<IReadOnlyList<Suggestion>> GetAllSpeedsAsync() => await GetAllSpeedsCompiled(this).ToListAsync();

    public async Task<ActiveCouriersViewModel> GetCourierByIdAsync(int courierId, DateTime tenantTime) =>
        await GetCourierByIdCompiled(this, courierId, tenantTime);

    public async Task<IReadOnlyList<ActiveCourierDto>> GetActiveCouriersAsync(DateTime today) =>
        await GetActiveCouriersCompiled(this, today, !CurrentIsAgentScoped).ToListAsync();

    public async Task<bool> ConfirmNoteTypeExistsAsync(NoteType noteType) =>
        await ConfirmNoteTypeExistsCompiled(this, noteType);

    public async Task<int> GetEffectiveJobIdAsync(int jobId) => await GetEffectiveJobIdCompiled(this, jobId);

    public async Task<int> GetEffectiveArchiveJobIdAsync(int jobId) =>
        await GetEffectiveArchiveJobIdCompiled(this, jobId);

    public async Task<int?> GetEffectiveExistingJobIdAsync(int jobId) =>
        await GetEffectiveExistingJobIdCompiled(this, jobId);

    public async Task<int?> GetEffectiveExistingArchiveJobIdAsync(int jobId) =>
        await GetEffectiveExistingArchiveJobIdCompiled(this, jobId);

    public async Task<int> GetEffectiveBulkJobIdAsync(int bulkJobId) =>
        await GetEffectiveBulkJobIdCompiled(this, bulkJobId);

    public async Task<int> GetEffectiveJobBookingIdAsync(int jobBookingId) =>
        await GetEffectiveJobBookingIdCompiled(this, jobBookingId);

    public async Task<bool> IsJobArchivedAsync(int jobId) => await IsJobArchivedCompiled(this, jobId);
    public async Task<int?> GetJobParentIdAsync(int jobId) => await GetJobParentIdCompiled(this, jobId);
    public async Task<int?> GetEconomySpeedIdAsync() => await GetEconomySpeedIdCompiled(this);
    public async Task<DateTime?> GetEcoDeliveryTimeAsync() => await GetEcoDeliveryTimeCompiled(this);

    public async Task<bool> DoesAddressMatchAirportAsync(int jobId, bool isPickupAddress)
    {
        // Lane-rated air: the same check as the api, booking and the save proc (name / code / within 3 km; a blank company never matches)
        if (await AirLaneRatingOnAsync())
        {
            return isPickupAddress
                ? await Database.SqlQuery<bool>($"SELECT CAST(ISNULL(MAX(CAST(dbo.AirLane_fncIsAirportAddress(PickupAddressLine1, TRY_CONVERT(decimal(18,9), PickUpLatitude), TRY_CONVERT(decimal(18,9), PickUpLongitude)) AS int)), 0) AS bit) AS [Value] FROM dbo.tucJob WHERE ucjbID = {jobId}").FirstAsync()
                : await Database.SqlQuery<bool>($"SELECT CAST(ISNULL(MAX(CAST(dbo.AirLane_fncIsAirportAddress(DeliveryAddressLine1, TRY_CONVERT(decimal(18,9), DeliveryLatitude), TRY_CONVERT(decimal(18,9), DeliveryLongitude)) AS int)), 0) AS bit) AS [Value] FROM dbo.tucJob WHERE ucjbID = {jobId}").FirstAsync();
        }

        return await DoesAddressMatchAirportComplied(this, jobId, isPickupAddress);
    }

    /// <summary>tblSetting.AirLaneRating. False when the column or the function is not there yet.</summary>
    private async Task<bool> AirLaneRatingOnAsync()
    {
        try
        {
            return await Database
                .SqlQuery<bool>($"SELECT CAST(ISNULL(MAX(CAST(AirLaneRating AS int)), 0) AS bit) AS [Value] FROM dbo.tblSetting")
                .FirstAsync();
        }
        catch
        {
            return false;
        }
    }

    public async Task<bool> IsLiveJobAsync(int jobId) => await IsLiveJobCompiled(this, jobId);

    public async Task<bool> IsPartnerJobAsync(int jobId) =>
        await IsLivePartnerJobCompiled(this, jobId)
        || await IsArchivedPartnerJobCompiled(this, jobId);

    public async Task<bool> IsOutboundPartnerJobAsync(int jobId) => await IsOutboundPartnerJobCompiled(this, jobId);

    private static void ConfigureInterCourierChargeTables(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<DeductionType>(e => e.ToTable("DeductionType"));
        modelBuilder.Entity<ExtraPaymentType>(e => e.ToTable("ExtraPaymentType"));

        modelBuilder.Entity<CourierDeduction>(e =>
        {
            e.ToTable("CourierDeduction");
            e.Property(x => x.Reference).HasMaxLength(50);
            e.HasMany(x => x.CourierDeductionLines).WithOne().HasForeignKey(l => l.DeductionId);
        });

        modelBuilder.Entity<CourierDeductionLine>(e =>
        {
            e.ToTable("CourierDeductionLine");
            e.Property(x => x.Quantity).HasColumnType("decimal(18, 4)");
            e.Property(x => x.UnitPrice).HasColumnType("decimal(18, 4)");
        });

        modelBuilder.Entity<CourierExtraPayment>(e =>
        {
            e.ToTable("CourierExtraPayment");
            e.Property(x => x.Reference).HasMaxLength(50);
            e.HasMany(x => x.CourierExtraPaymentLines).WithOne().HasForeignKey(l => l.CourierExtraPaymentId);
        });

        modelBuilder.Entity<CourierExtraPaymentLine>(e =>
        {
            e.ToTable("CourierExtraPaymentLine");
            e.Property(x => x.Quantity).HasColumnType("decimal(18, 4)");
            e.Property(x => x.UnitPrice).HasColumnType("decimal(18, 4)");
        });
    }

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SignUpPageSetting>(entity =>
        {
            entity.ToTable("SignUpPageSettings");
            entity.HasKey(e => e.SignUpPageSettingsId);
            entity.Property(e => e.SignUpPageSettingsId).ValueGeneratedNever();
            entity.Property(e => e.MapCenterLatitude).HasColumnType("decimal(9, 6)");
            entity.Property(e => e.MapCenterLongitude).HasColumnType("decimal(9, 6)");
        });

        modelBuilder.Entity<JobCustom>(entity =>
        {
            entity.ToTable("JobCustoms");
            entity.HasKey(e => e.JobId);
            entity.Property(e => e.JobId).ValueGeneratedNever();
            entity.Property(e => e.TotalCustomsValue).HasColumnType("decimal(18, 2)");
        });

        modelBuilder.Entity<JobCustomsCommodity>(entity =>
        {
            entity.ToTable("JobCustomsCommodity");
            entity.HasKey(e => new { e.JobId, e.LineNumber });
            entity.Property(e => e.Quantity).HasColumnType("decimal(18, 3)");
            entity.Property(e => e.UnitPriceAmount).HasColumnType("decimal(18, 4)");
            entity.Property(e => e.WeightKg).HasColumnType("decimal(18, 3)");
        });

        ConfigureInterCourierChargeTables(modelBuilder);

        ConfigureBranches(modelBuilder);
        ConfigureBranchFamilies(modelBuilder);
        ConfigureBranchOnlyFilters(modelBuilder);

        modelBuilder.Entity<TucJobBooking>(entity =>
        {
            entity.HasOne(d => d.Route)
                .WithMany()
                .HasForeignKey(d => d.RouteId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasQueryFilter(OrBranch<TucJobBooking>(
                j => CurrentBypassFilters
                    || (CurrentIsAgentScoped && CurrentNpAgentId != null && j.NpAgentId == CurrentNpAgentId)
                    || (CurrentIsCustomerScoped && CurrentClientId != null && j.UcbkClientId == CurrentClientId),
                Expanded(JobBookingBranchArm())));
        });

        modelBuilder.Entity<TblJob>(entity =>
        {
            entity.HasOne(d => d.Client)
                .WithMany()
                .HasForeignKey(d => d.ClientId);

            entity.HasOne(d => d.StatusNavigation)
                .WithMany()
                .HasForeignKey(d => d.Status);

            entity.HasOne(d => d.Agent)
                .WithMany()
                .HasForeignKey(d => d.AgentId);

            entity.HasOne(d => d.Invoice)
                .WithMany()
                .HasForeignKey(d => d.InvoiceNo);

            entity.HasOne(d => d.LoggedInContact)
                .WithMany()
                .HasForeignKey(d => d.LoggedInContactId);

            entity.HasOne(d => d.Courier)
                .WithMany()
                .HasForeignKey(d => d.CourierId);

            entity.HasOne(d => d.FromSuburb)
                .WithMany()
                .HasForeignKey(d => d.FromSuburbId);

            entity.HasOne(d => d.ToSuburb)
                .WithMany()
                .HasForeignKey(d => d.ToSuburbId);
        });

        modelBuilder.Entity<TucJob>(entity =>
        {
            entity.HasOne(d => d.Parent)
                .WithMany(p => p.InverseParent)
                .HasForeignKey(d => d.ParentId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.LoggedInContact)
                .WithMany()
                .HasForeignKey(d => d.LoggedInContactId)
                .HasPrincipalKey(cc => cc.UcctId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<TblBulkJob>()
                .WithMany()
                .HasForeignKey(d => d.BulkParentId)
                .HasPrincipalKey(b => b.BulkJobId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.AddressDetail)
                .WithOne()
                .HasForeignKey<TucJobAddressDeatil>(ad => ad.JobId)
                .HasPrincipalKey<TucJob>(j => j.UcjbId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.NpAgent)
                .WithMany()
                .HasForeignKey(d => d.NpAgentId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasQueryFilter(OrBranch<TucJob>(
                j => CurrentBypassFilters
                    || (CurrentIsAgentScoped && CurrentNpAgentId != null && j.NpAgentId == CurrentNpAgentId)
                    || (CurrentIsCustomerScoped && CurrentClientId != null && j.UcjbClientId == CurrentClientId),
                Expanded(JobBranchArm())));
        });

        modelBuilder.Entity<TblBulkJob>(entity =>
        {
            entity.HasOne(d => d.Parent)
                .WithMany(p => p.InverseParent)
                .HasForeignKey(d => d.ParentId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.LoggedInContact)
                .WithMany()
                .HasForeignKey(d => d.LoggedInContactId)
                .HasPrincipalKey(cc => cc.UcctId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasQueryFilter(OrBranch<TblBulkJob>(
                j => CurrentBypassFilters
                    || (CurrentIsAgentScoped && CurrentNpAgentId != null && j.NpAgentId == CurrentNpAgentId)
                    || (CurrentIsCustomerScoped && CurrentClientId != null && j.ClientId == CurrentClientId),
                Expanded(BulkJobBranchArm())));
        });

        modelBuilder.Entity<TblBulkRunSchedule>(entity =>
        {
            entity.HasOne(d => d.RegionNavigation)
                .WithMany()
                .HasForeignKey(d => d.Region);
        });

        // SQLite (tests) can't parse a schema-qualified function call in a column default, and
        // EnsureCreated skips views, so the tblBulkRunSchedule view becomes a table there.
        if (Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite")
        {
            modelBuilder.Entity<TucEvent>()
                .Property(e => e.UcevDueTime)
                .HasDefaultValueSql("(getdate())", "DF_tucEvent_ucevDueTime");

            modelBuilder.Entity<TblBulkRunSchedule>().ToTable("tblBulkRunSchedule");

        }

        modelBuilder.Entity<TucJobArchive>(entity =>
        {
            entity.HasOne(d => d.NpAgent)
                .WithMany()
                .HasForeignKey(d => d.NpAgentId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.UcjbClient)
                .WithMany()
                .HasForeignKey(d => d.UcjbClientId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.Contact)
                .WithMany()
                .HasForeignKey(d => d.ContactId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.InternalStatusNavigation)
                .WithMany()
                .HasForeignKey(d => d.InternalStatus)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.UndeliverableLocation)
                .WithMany()
                .HasForeignKey(d => d.UndeliverableLocationId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.NotifiedJobType)
                .WithMany()
                .HasForeignKey(d => d.NotifiedJobTypeId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.SpeedNavigation)
                .WithMany()
                .HasForeignKey(d => d.UcjbSpeed)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.DeliverToLeave)
                .WithMany()
                .HasForeignKey(d => d.DeliverToLeaveId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.Parent)
                .WithMany(p => p.InverseParent)
                .HasForeignKey(d => d.ParentId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.Nationwide)
                .WithOne()
                .HasForeignKey<TucJobNationwide>(d => d.UcnwJobId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasMany(d => d.PricingBreakdowns)
                .WithOne()
                .HasForeignKey(p => p.JobId)
                .HasPrincipalKey(j => j.UcjbId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasMany(d => d.NoteArchives)
                .WithOne()
                .HasForeignKey(n => n.JobBookingId)
                .HasPrincipalKey(j => j.UcjbId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.LoggedInContact)
                .WithMany()
                .HasForeignKey(d => d.LoggedInContactId)
                .HasPrincipalKey(cc => cc.UcctId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.InvoiceProcess)
                .WithMany()
                .HasForeignKey(d => d.InvoiceProcessId)
                .HasPrincipalKey(cc => cc.UcipId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.Invoice)
                .WithMany()
                .HasForeignKey(d => d.UcjbInvoiceNo)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.AcceptedJobType)
                .WithMany()
                .HasForeignKey(d => d.AcceptedJobTypeId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.DesiredJobType)
                .WithMany()
                .HasForeignKey(d => d.DesiredJobTypeId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.UcjbCourier)
                .WithMany()
                .HasForeignKey(d => d.UcjbCourierId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.UcjbStatusNavigation)
                .WithMany()
                .HasForeignKey(d => d.UcjbStatus)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.UcjbFromNavigation)
                .WithMany()
                .HasForeignKey(d => d.UcjbFrom)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.UcjbToNavigation)
                .WithMany()
                .HasForeignKey(d => d.UcjbTo)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.Source)
                .WithMany()
                .HasForeignKey(d => d.SourceId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.ClosestCourier)
                .WithMany()
                .HasForeignKey(d => d.ClosestCourierId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.JobRelationshipType)
                .WithMany()
                .HasForeignKey(d => d.JobRelationshipTypeId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.AddressDetail)
                .WithOne()
                .HasForeignKey<TucJobAddressDeatil>(ad => ad.JobId)
                .HasPrincipalKey<TucJobArchive>(j => j.UcjbId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasMany(d => d.TucJobItemsArchiveJobs)
                .WithOne(i => i.Job)
                .HasForeignKey(i => i.JobId)
                .HasPrincipalKey(j => j.UcjbId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.UcjbDisp)
                .WithMany()
                .HasForeignKey(d => d.UcjbDispId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasQueryFilter(OrBranch<TucJobArchive>(
                j => CurrentBypassFilters
                    || (CurrentIsAgentScoped && CurrentNpAgentId != null && j.NpAgentId == CurrentNpAgentId)
                    || (CurrentIsCustomerScoped && CurrentClientId != null && j.UcjbClientId == CurrentClientId),
                Expanded(JobArchiveBranchArm())));
        });

        // Client and courier lists for a branch-limited user. Both are named so a query rooted at a job can drop them
        // (BranchJobContextInterceptor): a visible job shows its client and the couriers on its legs even when they belong
        // to another branch. Queries rooted at clients or couriers (pickers, dropdowns) keep both.
        modelBuilder.Entity<TucClient>().HasQueryFilter(BranchClientsFilter, Expanded<TucClient>(c =>
            !CurrentIsBranchScoped || ClientVisibleToBranch(c)));

        modelBuilder.Entity<TucCourier>()
            .HasQueryFilter(ScopeFilter, c =>
                CurrentBypassFilters
                || (CurrentIsAgentScoped && CurrentNpAgentId != null && c.NpAgentId == CurrentNpAgentId)
                || CurrentIsBranchScoped)
            .HasQueryFilter(BranchCouriersFilter, Expanded<TucCourier>(c =>
                !CurrentIsBranchScoped || CourierVisibleToBranch(c)));

        // Notes follow their job (or prebook). A note on neither is not branch data.
        modelBuilder.Entity<TucNote>().HasQueryFilter(n =>
            CurrentBypassFilters
            || (CurrentIsAgentScoped && CurrentNpAgentId != null && n.NpAgentId == CurrentNpAgentId)
            || (CurrentIsBranchScoped
                && (n.JobId != null
                    ? Set<TucJob>().Any(j => j.UcjbId == n.JobId)
                    : n.JobBookingId == null || Set<TucJobBooking>().Any(b => b.UcbkId == n.JobBookingId))));

        modelBuilder.Entity<TucNoteArchive>(entity =>
        {
            entity.HasOne<TucNoteType>()
                .WithMany()
                .HasForeignKey(n => n.NoteTypeId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<TucStaff>()
                .WithMany()
                .HasForeignKey(n => n.CreatedBy)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne<TucStaff>()
                .WithMany()
                .HasForeignKey(n => n.UpdatedBy)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasQueryFilter(n =>
                CurrentBypassFilters
                || (CurrentIsAgentScoped && CurrentNpAgentId != null && n.NpAgentId == CurrentNpAgentId)
                || (CurrentIsBranchScoped
                    && (n.JobId != null
                        ? Set<TucJobArchive>().Any(j => j.UcjbId == n.JobId)
                        : n.JobBookingId == null || Set<TucJobBooking>().Any(b => b.UcbkId == n.JobBookingId))));
        });

        modelBuilder.Entity<JobDeliveryJourneyArchive>(entity =>
        {
            entity.HasOne(d => d.Courier).WithMany()
                .HasForeignKey(d => d.CourierId);

            entity.HasOne(d => d.Flight).WithMany()
                .HasForeignKey(d => d.FlightId);

            entity.HasOne(d => d.Job).WithMany()
                .HasForeignKey(d => d.JobId)
                .OnDelete(DeleteBehavior.ClientSetNull);

            entity.HasOne(d => d.NewAgent).WithMany()
                .HasForeignKey(d => d.NewAgentId);

            entity.HasOne(d => d.NewCourier).WithMany()
                .HasForeignKey(d => d.NewCourierId);

            entity.HasOne(d => d.NewInternalStatus).WithMany()
                .HasForeignKey(d => d.NewInternalStatusId);

            entity.HasOne(d => d.NewJobStatus).WithMany()
                .HasForeignKey(d => d.NewJobStatusId);

            entity.HasOne(d => d.OldAgent).WithMany()
                .HasForeignKey(d => d.OldAgentId);

            entity.HasOne(d => d.OldCourier).WithMany()
                .HasForeignKey(d => d.OldCourierId);

            entity.HasOne(d => d.OldInternalStatus).WithMany()
                .HasForeignKey(d => d.OldInternalStatusId);

            entity.HasOne(d => d.OldJobStatus).WithMany()
                .HasForeignKey(d => d.OldJobStatusId);

            entity.HasOne(d => d.Staff).WithMany()
                .HasForeignKey(d => d.StaffId);
        });
    }
}