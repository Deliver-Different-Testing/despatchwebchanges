using System.Data.Common;
using System.Diagnostics;
using DespatchWeb.EntityClasses;
using DespatchWeb.Enums;
using DespatchWeb.Extensions;
using DespatchWeb.Helpers;
using DespatchWeb.Interfaces;
using DespatchWeb.Models;
using DespatchWeb.Models.Dto;
using DespatchWeb.Models.RequestModels;
using DespatchWeb.Models.Response;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Serilog;

namespace DespatchWeb.Repositories;

public partial class CourierRepository(
    IDbContextFactory<DespatchContext> contextFactory,
    ITenantInfoService infoService,
    ITenantClock clock,
    IClearListEnvelopeService clearListEnvelopeService,
    IMemoryCache cache,
    IDriverTopUpStatusService? topUpStatusService = null)
    : BaseRepository(contextFactory),
        ICourierRepository
{
    /// <summary>
    /// How long an open (never logged out) courier session still counts as "Active". A full day so a
    /// driver who clocked on last night is still active after midnight, short enough that an
    /// abandoned session from earlier in the week is not.
    /// </summary>
    private const int ActiveSessionWindowHours = 24;

    /// <summary>How far back to look for a courier's most recent completed delivery.</summary>
    private const int LastDeliveryLookbackDays = 30;

    private static readonly IReadOnlyList<ClearListResult> StaticSeparatorRows =
    [
        new()
        {
            CourierId = null,
            Code = "----",
            DisplayOrder = 2,
            Deliver = "---------",
            DisplayOrderDesc = null,
            DisplayOrderAsc = null,
            AutoDespatch = null
        },
        new()
        {
            CourierId = null,
            Code = "----",
            DisplayOrder = 4,
            Deliver = "---------",
            DisplayOrderDesc = null,
            DisplayOrderAsc = null,
            AutoDespatch = null
        }
    ];

    private readonly IDbContextFactory<DespatchContext> _contextFactory = contextFactory;

    public async Task<ActiveCouriersViewModel> GetCourierByIdAsync(int courierId)
    {
        var now = clock.TenantNow;
        var courier = await Context.GetCourierByIdAsync(courierId, now);
        return courier;
    }

    public async Task<TruckCourierStatusViewModel> TruckCourierStatusAsync(int courierId)
    {
        try
        {
            const string truckVehicleName = "Truck";

            var courierData = await Context.TucCouriers
                .Where(c => c.Active && c.UccrId == courierId)
                .Select(c => new
                {
                    c.UccrId,
                    c.Code,
                    c.UccrName,
                    c.LastModified,
                    c.MaxPallets,
                    c.MaxPayload,
                    c.UccrVehicle
                })
                .TagWith("TruckCourierStatus - Step 1: Courier Data")
                .FirstOrDefaultAsync();

            if (courierData == null)
            {
                return null;
            }

            if (courierData.UccrVehicle != truckVehicleName)
            {
                return new TruckCourierStatusViewModel
                {
                    CourierId = courierData.UccrId,
                    CourierCode = courierData.Code,
                    FirstName = courierData.UccrName,
                    LastUpdated = courierData.LastModified,
                    MaxPallets = null,
                    MaxPayLoad = null,
                    CurrentPallets = null,
                    CurrentWeight = null,
                    AvailablePallets = null,
                    AvailablePalletCapacity = null
                };
            }

            var jobItemsAggregate = await Context.TucJobs
                .Where(j => j.UcjbCourierId == courierId &&
                            !j.UcjbJobDone &&
                            !j.UcjbVoid)
                .SelectMany(j => j.TucJobItemJobs)
                .Where(i => (i.ItemStatus ?? 0) == 0)
                .GroupBy(i => 1)
                .Select(g => new
                {
                    TotalItems = g.Sum(i => i.Items),
                    TotalWeight = g.Sum(i => i.Items * i.Weight)
                })
                .TagWith("TruckCourierStatus - Step 2: Job Items Aggregate")
                .FirstOrDefaultAsync();

            var currentPallets = jobItemsAggregate?.TotalItems ?? 0;
            var currentWeight = jobItemsAggregate?.TotalWeight ?? 0;

            return new TruckCourierStatusViewModel
            {
                CourierId = courierData.UccrId,
                CourierCode = courierData.Code,
                FirstName = courierData.UccrName,
                LastUpdated = courierData.LastModified,
                MaxPallets = courierData.MaxPallets,
                MaxPayLoad = courierData.MaxPayload,
                CurrentPallets = currentPallets,
                CurrentWeight = currentWeight,
                AvailablePallets = courierData.MaxPallets - currentPallets,
                AvailablePalletCapacity = courierData.MaxPayload - currentWeight
            };
        }
        catch (Exception e)
        {
            Log.Error(e, "An error occurred getting courier status for {CourierId}", courierId);
            throw;
        }
    }

    /// <summary>
    /// Minimum hourly top-up standing for the map's driver panel (empty unless the caller holds
    /// dw-driver-earnings-status). Only the behind amount and the minimum end time reach the client.
    /// </summary>
    private async Task ApplyTopUpStatusAsync(IReadOnlyList<AvailableCourierPosition> positions)
    {
        if (topUpStatusService == null || positions.Count == 0)
        {
            return;
        }

        var byCourier = (await topUpStatusService.GetStatusesAsync()).ToDictionary(s => s.CourierId);
        if (byCourier.Count == 0)
        {
            return;
        }

        foreach (var position in positions)
        {
            if (!byCourier.TryGetValue(position.CourierId, out var topUp))
            {
                continue;
            }

            position.EarningsBehindBy = topUp.BehindBy > 0 ? topUp.BehindBy : null;
            position.MinimumEndsAt = topUp.MinimumEndsAt;
            position.MinimumAlertMinutes = topUp.MinimumAlertMinutes;
        }
    }

    public async Task<IReadOnlyList<AvailableCourierPosition>> GetAvailableCouriersAsync(CourierLocationRequest data,
        CancellationToken cancellationToken = default)
    {
        var correlationId = Guid.NewGuid().ToString();

        Log.Information(
            "[GetAvailableCouriers] START | CorrelationId: {CorrelationId} | MinLng: {MinLng}, MinLat: {MinLat}, MaxLng: {MaxLng}, MaxLat: {MaxLat}",
            correlationId,
            data.MinLng,
            data.MinLat,
            data.MaxLng,
            data.MaxLat
        );

        try
        {
            var isUsTenant = infoService.IsUsTenant();

            Log.Information(
                "[GetAvailableCouriers] Tenant determined | CorrelationId: {CorrelationId} | IsUsTenant: {IsUsTenant}",
                correlationId,
                isUsTenant
            );

            var stopwatch = Stopwatch.StartNew();

            // AU shares the US model: driver locations are ZipPolygon (postcode) areas the courier's GPS falls in
            var result = isUsTenant || infoService.IsAuTenant()
                ? await GetUsAvailableCourierPositionsAsync(data, cancellationToken)
                : await GetNzAvailableCourierPositionsAsync(data, cancellationToken);

            stopwatch.Stop();

            await ApplyTopUpStatusAsync(result);

            Log.Information(
                "[GetAvailableCouriers] SUCCESS | CorrelationId: {CorrelationId} | CourierCount: {CourierCount} | DurationMs: {DurationMs}",
                correlationId,
                result.Count,
                stopwatch.ElapsedMilliseconds
            );

            return result;
        }
        catch (Exception ex)
        {
            Log.Error(
                ex,
                "[GetAvailableCouriers] ERROR | CorrelationId: {CorrelationId} | Message: {ErrorMessage}",
                correlationId,
                ex.Message
            );
            throw;
        }
    }

    public async Task<IReadOnlyList<PotentialCouriersViewModel>> GetPotentialCouriersAsync(int jobId)
    {
        // Branch-limited staff: only for a job they can see, and only couriers in their own courier list. The stored
        // procedure takes no scope, so the result is narrowed here.
        if (Context.CurrentIsBranchScoped && !await Context.TucJobs.AnyAsync(j => j.UcjbId == jobId))
        {
            return [];
        }

        var results = await Context.Procedures.DESWEB_qryPotentialCouriersAsync(jobId);
        // The proc takes no scope: narrow to the caller's couriers (branch, agent) and drop Client Drivers for tenants.
        if (results.Count > 0)
        {
            var ids = results.Select(c => c.CourierID ?? 0).ToList();
            var allowed = (await Context.TucCouriers.ForCandidateList(Context).Where(r => ids.Contains(r.UccrId)).Select(r => r.UccrId).ToListAsync()).ToHashSet();
            results = [.. results.Where(c => allowed.Contains(c.CourierID ?? 0))];
        }

        return
        [
            .. results.Select(c => new PotentialCouriersViewModel
            {
                Code = c.Code,
                CourierId = c.CourierID ?? 0,
                FirstName = c.FirstName,
                Reason = c.Reason,
                RuleNumber = c.RuleNumber ?? 0
            })
        ];
    }

    public async Task<IReadOnlyList<ActiveCouriersViewModel>> ActiveCouriersAsync()
    {
        try
        {
            var results = await Context.GetActiveCouriersAsync(clock.TenantToday);
            return
            [
                .. results.Select(c => new ActiveCouriersViewModel
                {
                    Code = c.Code,
                    CourierId = c.CourierId,
                    Name = c.Name,
                    DangerousGoods = c.DangerousGoods,
                    DGLicenseExpiry = c.DgLicenseExpiry
                })
            ];
        }
        catch (DbException ex)
        {
            Log.Error(ex, "Database error occurred while fetching active couriers");
            throw;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Unexpected error occurred while fetching active couriers");
            throw;
        }
    }

    public async Task<IReadOnlyList<Suggestion>> AllActiveCouriersAsync(string searchTerm, bool dgOnly = false,
        bool loggedInOnly = false)
    {
        var isUsTenant = infoService.IsUsTenant();
        var now = clock.TenantNow;
        var term = CourierSearchTerm.Normalise(searchTerm);
        var likeTerm = CourierSearchTerm.EscapeForLike(term);

        try
        {
            Log.Information(
                "Starting AllActiveCouriersAsync search with term: {SearchTerm}, DG Only: {DgOnly}, Logged In Only: {LoggedInOnly}",
                term,
                dgOnly,
                loggedInOnly
            );

            var query = Context.TucCouriers.ForCandidateList(Context)
                .Where(c =>
                    c.Active == true
                    && (EF.Functions.Like(
                            c.Code + " " + c.UccrName + " " + c.UccrSurname,
                            $"%{likeTerm}%",
                            CourierSearchTerm.LikeEscape.ToString()
                        )
                        || EF.Functions.Like(c.UccrReg, $"%{likeTerm}%", CourierSearchTerm.LikeEscape.ToString()))
                );

            // Filter for DG-certified couriers if dgOnly is true
            if (dgOnly)
            {
                query = query.Where(c =>
                    c.UccrDangerousGoods == 1
                    && c.DglicenseExpiry != null
                    && c.DglicenseExpiry >= now.AddDays(-1)
                );
            }

            // Filter for logged-in couriers if loggedInOnly is true
            if (loggedInOnly)
            {
                var today = now.Date;
                query = query.Where(c =>
                    c.CourierLogInOut != null &&
                    c.CourierLogInOut.LogInTime.Date == today &&
                    c.CourierLogInOut.LogOutTime == null
                );
            }

            // Rank the typed code ahead of loose substring hits before the cap, or a short code like "3"
            // sorts (as text) behind 50 "1xxx" couriers and never reaches the picker.
            var results = await query
                .OrderBy(c => c.Code == term ? 0 : EF.Functions.Like(c.Code, $"{likeTerm}%", CourierSearchTerm.LikeEscape.ToString()) ? 1 : 2)
                .ThenBy(c => c.Code)
                .Take(50)
                .Select(c => new CourierSuggestion
                {
                    Id = c.UccrId,
                    Code = c.Code,
                    Text = (isUsTenant
                        ? c.UccrName + " " + c.UccrSurname
                        : c.Code + " (" + c.UccrName + " " + c.UccrSurname + ")")
                        + (c.UccrReg == null || c.UccrReg == "" ? "" : " (" + c.UccrReg + ")")
                })
                .ToListAsync();

            Log.Information(
                "AllActiveCouriersAsync completed. Found {Count} active couriers",
                results.Count
            );
            return results;
        }
        catch (Exception ex)
        {
            Log.Error(
                ex,
                "Error in AllActiveCouriersAsync with search term {SearchTerm}",
                searchTerm
            );
            throw;
        }
    }

    public async Task<ClearListEnvelopeViewModel> GetClearListAreaEnvelopeAsync(
        int clearListAreaId, Country country, bool includeCouriers = false) =>
        await clearListEnvelopeService.GetClearListAreaEnvelopeAsync(
            clearListAreaId, country, includeCouriers);

    public async Task<ClearListViewModel> GetClearListsAsync(
        IReadOnlyList<int> despatchViewIds,
        DateTimeOffset? startDate = null,
        DateTimeOffset? endDate = null,
        bool useTime = false,
        CancellationToken cancellationToken = default)
    {
        if (despatchViewIds.Count == 0)
        {
            return new ClearListViewModel();
        }

        try
        {
            var currentDate = clock.TenantNow;
            var currentDateOnly = currentDate.Date;

            // Use provided date range or default to today. Like DispatchJobInRange, a date range covers
            // whole days (end day included); only a time range (useTime) ends at the exact instant.
            var jobStartDate = startDate?.Date ?? currentDateOnly;
            var jobEndDate = endDate.HasValue
                ? useTime ? endDate.Value.DateTime : endDate.Value.Date.AddDays(1)
                : currentDateOnly.AddDays(1);

            // ===================================================================
            // WAVE 1: Independent queries (Clear Lists + Courier Data) - PARALLEL
            // ===================================================================
            var clearListsTask = GetClearListAreasAsync(despatchViewIds, cancellationToken);
            var courierDataTask = GetAllCourierDataAsync(currentDateOnly, cancellationToken);

            await Task.WhenAll(clearListsTask, courierDataTask);

            var clearLists = await clearListsTask;
            if (clearLists.Count == 0)
            {
                return new ClearListViewModel();
            }

            var allCourierData = await courierDataTask;
            var clearListAreaIds = clearLists.Select(cl => cl.ClearListAreaId).ToList();
            var courierIds = allCourierData.Select(c => c.UccrId).ToList();

            Log.Information("Wave 1 complete: Found {ClearListCount} clear lists, {CourierCount} couriers",
                clearLists.Count, allCourierData.Count);

            // ===================================================================
            // WAVE 2: Queries depending on Wave 1 results - PARALLEL
            // ===================================================================
            var polygonMappingsTask = GetPolygonMappingsAsync(clearListAreaIds, cancellationToken);
            var hasAreaFiltersTask = HasAreaFiltersAsync(clearLists, cancellationToken);
            var displayOrdersTask = GetDisplayOrdersAsync(courierIds, cancellationToken);
            var jobsTask = GetAllJobsAsync(courierIds, jobStartDate, jobEndDate, cancellationToken);
            // Full-day query for courier status — prebooked jobs must always be counted
            var courierStatusJobsTask =
                GetAllJobsAsync(courierIds, currentDateOnly, currentDateOnly.AddDays(1), cancellationToken);

            await Task.WhenAll(polygonMappingsTask, hasAreaFiltersTask, displayOrdersTask, jobsTask,
                courierStatusJobsTask);

            var allValidCourierGpsIds = await polygonMappingsTask;
            var hasAreaFilters = await hasAreaFiltersTask;
            var displayOrders = await displayOrdersTask;
            var allJobs = await jobsTask;
            var courierStatusJobs = await courierStatusJobsTask;

            Log.Information("Wave 2 complete: {PolygonCount} polygon mappings, {JobCount} jobs",
                allValidCourierGpsIds.Count, allJobs.Count);

            // Process polygon mappings - use appropriate ID based on tenant
            var isUsTenant = infoService.IsUsTenant();
            var isAuTenant = infoService.IsAuTenant();
            var usesZipAreas = isUsTenant || isAuTenant;

            var polygonChannelsByClearListArea = allValidCourierGpsIds
                .GroupBy(x => x.ClearListAreaId)
                .ToDictionary(
                    g => g.Key,
                    g => g.Select(x => new { MatchingId = usesZipAreas ? x.ZipPolygonId : x.PolygonId, x.ChannelId })
                        .ToList()
                );

            // Apply display orders to courier data
            var displayOrderDict = displayOrders.ToDictionary(d => d.CourierId);
            foreach (var courier in allCourierData)
            {
                if (!displayOrderDict.TryGetValue(courier.UccrId, out var order))
                {
                    continue;
                }

                courier.DisplayOrder = order.Status;
                courier.OrderTime = order.OrderTime;
            }

            // Minimum hourly top-up standing (empty unless the caller holds dw-driver-earnings-status).
            if (topUpStatusService != null)
            {
                var topUpByCourier = (await topUpStatusService.GetStatusesAsync()).ToDictionary(s => s.CourierId);
                if (topUpByCourier.Count > 0)
                {
                    foreach (var courier in allCourierData)
                    {
                        if (!topUpByCourier.TryGetValue(courier.UccrId, out var topUp))
                        {
                            continue;
                        }

                        courier.EarningsBehindBy = topUp.BehindBy > 0 ? topUp.BehindBy : null;
                        courier.MinimumEndsAt = topUp.MinimumEndsAt;
                        courier.MinimumAlertMinutes = topUp.MinimumAlertMinutes;
                    }
                }
            }

            // Group couriers by GPS polygon ID for area filtering
            var couriersByPolygon = allCourierData
                .Where(c => usesZipAreas ? c.ZipPolygonId.HasValue : c.PolygonId.HasValue)
                .GroupBy(c => usesZipAreas ? c.ZipPolygonId!.Value : c.PolygonId!.Value)
                .ToDictionary(g => g.Key, g => g.ToList());

            // Process job counts — use full-day jobs so prebooked work is always counted
            var jobCountsByCourier = courierStatusJobs
                .GroupBy(j => j.CourierId)
                .ToDictionary(g => g.Key, g => g.Count());

            foreach (var courier in allCourierData)
            {
                courier.JobCount = jobCountsByCourier.GetValueOrDefault(courier.UccrId, 0);

                // If a courier has no jobs in the filtered range, move them to the "no jobs" section (3/purple)
                if (courier.JobCount == 0 && courier.DisplayOrder is 1 or 5)
                {
                    courier.DisplayOrder = 3;
                }
            }

            var jobsByCourier = allJobs
                .GroupBy(j => j.CourierId)
                .ToDictionary(g => g.Key, g => g.ToList());

            // ===================================================================
            // WAVE 3: Queries depending on Wave 2 results - PARALLEL
            // ===================================================================
            var areaRemainingTask = GetTotalRemainingForAllAreasAsync(hasAreaFilters, cancellationToken);

            Dictionary<int, List<SuburbClearListAreaDto>> suburbLookup = [];
            Dictionary<(decimal, decimal), List<SuburbClearListAreaDto>> coordinateLookup = [];
            Dictionary<string, List<SuburbClearListAreaDto>> postcodeLookup = [];

            if (isAuTenant)
            {
                // AU: driver locations are postcodes (ZipPolygon). Jobs sit in the area their delivery postcode belongs to;
                // the US coordinate match needs the job to sit exactly on the zip's centre point, which a geocoded address doesn't.
                var allPostcodes = allJobs
                    .Where(j => !string.IsNullOrWhiteSpace(j.DeliveryPostCode))
                    .Select(j => NormaliseAuPostcode(j.DeliveryPostCode))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                var postcodeMappingsTask = GetPostcodeMappingsAsync(allPostcodes, cancellationToken);
                await Task.WhenAll(postcodeMappingsTask, areaRemainingTask);
                postcodeLookup = await postcodeMappingsTask;

                Log.Information(
                    "Wave 3 complete (AU): {PostcodeCount} postcode mappings, {AreaCount} area remaining counts",
                    postcodeLookup.Count, (await areaRemainingTask).Count);
            }
            else if (isUsTenant)
            {
                var allCoordinates = allJobs
                    .Where(j => j.DeliveryLatitude.HasValue && j.DeliveryLongitude.HasValue)
                    .Select(j => (j.DeliveryLatitude!.Value, j.DeliveryLongitude!.Value))
                    .ToHashSet();

                var coordinateMappingsTask = GetCoordinateMappingsAsync(allCoordinates, cancellationToken);
                await Task.WhenAll(coordinateMappingsTask, areaRemainingTask);
                coordinateLookup = await coordinateMappingsTask;

                Log.Information(
                    "Wave 3 complete (US): {CoordinateCount} coordinate mappings, {AreaCount} area remaining counts",
                    coordinateLookup.Count, (await areaRemainingTask).Count);
            }
            else
            {
                var allSuburbIds = allJobs
                    .Where(j => j.ToSuburbId.HasValue)
                    .Select(j => j.ToSuburbId.Value)
                    .Distinct()
                    .ToHashSet();

                var suburbMappingsTask = GetSuburbMappingsAsync(allSuburbIds, cancellationToken);
                await Task.WhenAll(suburbMappingsTask, areaRemainingTask);
                suburbLookup = await suburbMappingsTask;

                Log.Information(
                    "Wave 3 complete (NZ): {SuburbCount} suburb mappings, {AreaCount} area remaining counts",
                    suburbLookup.Count, (await areaRemainingTask).Count);
            }

            var areaRemainingCounts = await areaRemainingTask;

            // ===================================================================
            // IN-MEMORY PROCESSING: Build clear lists for each area
            // ===================================================================
            Dictionary<string, int> columnDefinitions;
            if (usesZipAreas)
            {
                // US/AU: sort by database AreaOrder, distribute round-robin across 4 columns
                clearLists = [.. clearLists.OrderBy(cl => cl.AreaOrder)];
                columnDefinitions = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < clearLists.Count; i++)
                    columnDefinitions[clearLists[i].AreaName] = i % 4 + 1;
            }
            else
            {
                // NZ: hardcoded column definitions and display order
                columnDefinitions = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                {
                    { "Central", 1 }, { "Other", 1 },
                    { "West Mid", 2 }, { "Shallow West", 2 }, { "Deep West", 2 },
                    { "East Mid", 3 }, { "Shallow Shore", 3 }, { "Deep Shore", 3 },
                    { "Mangere", 4 }, { "Deep South", 4 }, { "Deep East", 4 }
                };

                var areaDisplayOrder = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                {
                    { "Central", 1 }, { "Other", 2 }, { "West Mid", 3 }, { "Shallow West", 4 },
                    { "Deep West", 5 }, { "East Mid", 6 }, { "Shallow Shore", 7 }, { "Deep Shore", 8 },
                    { "Mangere", 9 }, { "Deep South", 10 }, { "Deep East", 11 }
                };

                clearLists =
                [
                    .. clearLists
                        .OrderBy(cl => areaDisplayOrder.TryGetValue(cl.AreaName, out var order) ? order : 999)
                ];
            }

            var courierLookup = allCourierData
                .Where(c => c != null)
                .ToDictionary(c => c.UccrId);

            var areas = new List<AreaClearList>();

            foreach (var clearList in clearLists)
            {
                // Get couriers for this specific area WITH channel matching
                List<CourierClearListDto> areaCouriers = [];

                if (polygonChannelsByClearListArea.TryGetValue(clearList.ClearListAreaId, out var validPolygonChannels))
                {
                    // For each polygon-channel pair in this clear list area
                    foreach (var polygonChannel in validPolygonChannels)
                    {
                        if (polygonChannel.MatchingId == null ||
                            !couriersByPolygon.TryGetValue(polygonChannel.MatchingId.Value,
                                out var couriersWithPolygon))
                        {
                            continue;
                        }

                        // Filter to only couriers whose channel matches the area's channel
                        var matchingCouriers = couriersWithPolygon
                            .Where(c => c.UccrChannelId == polygonChannel.ChannelId)
                            .ToList();

                        areaCouriers.AddRange(matchingCouriers);
                    }

                    // Remove duplicates (in case a courier matches multiple polygon-channel combos)
                    areaCouriers =
                    [
                        .. areaCouriers
                            .GroupBy(c => c.UccrId)
                            .Select(g => g.First())
                    ];
                }

                // Build clear list results even if empty
                var clearListResults = BuildClearListResultsInMemory(
                    areaCouriers,
                    jobsByCourier,
                    suburbLookup,
                    coordinateLookup,
                    isUsTenant,
                    currentDate,
                    isAuTenant ? postcodeLookup : null
                );

                // Build sections (will be empty if no couriers)
                var areaClearList = new AreaClearList
                {
                    Id = clearList.ClearListAreaId,
                    Name = clearList.AreaName,
                    Order = clearList.AreaOrder,
                    PercentHeight = 33,
                    Top = BuildClearListSection(clearListResults, courierLookup, 1),
                    Middle = BuildClearListSection(clearListResults, courierLookup, 3),
                    Bottom = BuildClearListSection(clearListResults, courierLookup, 5),
                    TotalRemaining = areaRemainingCounts.GetValueOrDefault(
                        clearList.AreaName?.ToLower() ?? string.Empty,
                        0
                    )
                };

                areas.Add(areaClearList);
            }

            Log.Information("Final: Built {Count} areas for display", areas.Count);

            // ===================================================================
            // Build column layout
            // ===================================================================
            var columns = new List<ClearListColumn>();
            var assignedAreas = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (var columnNum = 1; columnNum <= 4; columnNum++)
            {
                var columnAreas = areas
                    .Where(a => columnDefinitions.TryGetValue(a.Name, out var col) && col == columnNum)
                    .ToList();

                foreach (var area in columnAreas)
                {
                    assignedAreas.Add(area.Name);
                }

                if (columnAreas.Count != 0)
                {
                    columns.Add(new ClearListColumn { Areas = columnAreas });
                }
            }

            var unassignedAreas = areas
                .Where(a => !assignedAreas.Contains(a.Name))
                .OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (unassignedAreas.Count == 0)
            {
                return new ClearListViewModel
                {
                    Areas = areas,
                    Columns = columns
                };
            }

            if (columns.Count != 0)
            {
                columns.Last().Areas.AddRange(unassignedAreas);
            }
            else
            {
                const int maxColumns = 4;
                for (var i = 0; i < maxColumns; i++)
                    columns.Add(new ClearListColumn { Areas = [] });

                for (var i = 0; i < unassignedAreas.Count; i++)
                    columns[i % maxColumns].Areas.Add(unassignedAreas[i]);
            }

            return new ClearListViewModel
            {
                Areas = areas,
                Columns = columns
            };
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error in GetClearListsAsync for despatchViewIds: {@DespatchViewIds}", despatchViewIds);
            throw;
        }
    }

    public async Task<IReadOnlyList<Suggestion>> SearchAllCouriersAsync(string searchTerm)
    {
        var searchPattern = $"%{searchTerm}%";

        var couriers = await Context.TucCouriers.ForCandidateList(Context)
            .Where(c => EF.Functions.Like(c.Code, searchPattern)
                        || EF.Functions.Like(c.UccrName, searchPattern)
                        || EF.Functions.Like(c.UccrSurname, searchPattern)
                        || EF.Functions.Like(c.UccrVehicleModel, searchPattern)
                        || EF.Functions.Like(c.UccrReg, searchPattern)
                        || EF.Functions.Like(c.UccrEmail, searchPattern)
                        || EF.Functions.Like(c.PersonalMobile, searchPattern)
                        || EF.Functions.Like(c.UccrMobile, searchPattern)
                        || EF.Functions.Like(c.UccrName + " " + c.UccrSurname, searchPattern))
            .OrderBy(c => c.Code)
            .Take(50)
            .Select(c => new Suggestion
            {
                Id = c.UccrId,
                Text = c.Code + " - " + c.UccrName + " " + c.UccrSurname
                       + (c.UccrReg == null || c.UccrReg == "" ? "" : " (" + c.UccrReg + ")")
            })
            .ToListAsync();

        return couriers;
    }

    public async Task<IReadOnlyList<Suggestion>> GetAllFleetOptionsAsync()
    {
        var fleetOptions = await Context.TucCourierFleets
            .Select(f => new Suggestion
            {
                Id = f.UccfId,
                Text = f.UccfName
            })
            .OrderBy(f => f.Text)
            .ToListAsync();

        return fleetOptions;
    }

    public async Task<PaginatedResponse<CourierEmailViewModel>> GetCourierEmailsAsync(PaginatedRequest request)
    {
        // Ensure valid page and pageSize
        var page = Math.Max(1, request.Page);
        var pageSize = Math.Max(1, Math.Min(100, request.PageSize));

        var query = Context.TucCouriers
            .Where(c => c.UccrEmail != null);

        if (!string.IsNullOrWhiteSpace(request.SearchTerm))
        {
            var searchPattern = $"%{request.SearchTerm}%";
            query = query.WithSearchFilter(searchPattern);
        }

        var totalCount = await query.CountAsync();
        var totalPages = (int)Math.Ceiling(totalCount / (double)pageSize);

        query = request.OrderBy?.ToLower() switch
        {
            "code" => request.SortDescending
                ? query.OrderByDescending(c => c.Code)
                : query.OrderBy(c => c.Code),
            "email" => request.SortDescending
                ? query.OrderByDescending(c => c.UccrEmail)
                : query.OrderBy(c => c.UccrEmail),
            "phone" => request.SortDescending
                ? query.OrderByDescending(c => c.UccrMobile)
                : query.OrderBy(c => c.UccrMobile),
            "fleet" => request.SortDescending
                ? query.OrderByDescending(c => c.CourierFleet.UccfName)
                : query.OrderBy(c => c.CourierFleet.UccfName),
            _ => request.SortDescending
                ? query.OrderByDescending(c => c.UccrName).ThenByDescending(c => c.UccrSurname)
                : query.OrderBy(c => c.UccrName).ThenBy(c => c.UccrSurname)
        };

        var courierEmails = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(c => new CourierEmailViewModel
            {
                CourierId = c.UccrId,
                Code = c.Code,
                Name = c.UccrName + " " + c.UccrSurname,
                Email = c.UccrEmail,
                Phone = c.UccrMobile,
                Fleet = c.CourierFleet != null ? c.CourierFleet.UccfName : "Not Available"
            })
            .ToListAsync();


        return new PaginatedResponse<CourierEmailViewModel>
        {
            Items = courierEmails,
            Page = page,
            Pages = totalPages,
            Total = totalCount
        };
    }

    public async Task SendEmailToCouriersAsync(GroupEmailDataViewModel request)
    {
        var emailsToSendTo = await Context.TucCouriers
            .Where(c => request.CourierIds.Contains(c.UccrId))
            .Select(c => c.UccrEmail)
            .ToListAsync();

        var currentDate = clock.TenantNow;
        var manualMessages = emailsToSendTo.Select(email =>
                new TucManualMessage
                {
                    UcmmDate = currentDate,
                    UcmmCreatedAtUtc = clock.UtcNow,
                    SendToEmailAddress = email,
                    ReplyToEmailAddress = Environment.GetEnvironmentVariable("ReplyToEmailAddress") ??
                                          "support@deliverdifferent.com",
                    Subject = request.Subject,
                    UcmmMessage = request.Body
                })
            .ToList();

        await Context.TucManualMessages.AddRangeAsync(manualMessages);
        await Context.SaveChangesAsync();
    }

    public async Task UpdateAfterHoursCourierScheduleAsync(AfterHoursCourierScheduleViewModel request)
    {
        try
        {
            if (!request.StartTime.HasValue)
            {
                throw new ArgumentNullException(nameof(request), "StartTime is required");
            }

            if (!request.EndTime.HasValue)
            {
                throw new ArgumentNullException(nameof(request), "EndTime is required");
            }

            // Delete the original schedule group in a single query
            await Context.TblAfterhoursCouriers
                .Where(s => Context.TblAfterhoursCouriers
                    .Where(c => c.Id == request.AfterHoursScheduleId
                                && (Context.CurrentBypassFilters || Context.TucCouriers.Any(k => k.UccrId == c.CourierId)))
                    .Any(c => c.CourierId == s.CourierId &&
                              c.StartTime == s.StartTime &&
                              c.EndTime == s.EndTime))
                .ExecuteDeleteAsync();

            // Create new schedules with the updated data (new days, new times)
            var schedules = request.Days.Select(GetDayOfWeekAsInt).Select(dayOfWeek => new TblAfterhoursCourier
            {
                CourierId = request.CourierId,
                WeekDay = dayOfWeek,
                StartTime = request.StartTime.Value.DateTime,
                EndTime = request.EndTime.Value.DateTime
            }).ToList();

            await Context.TblAfterhoursCouriers.AddRangeAsync(schedules);
            await Context.SaveChangesAsync();
        }
        catch (Exception e)
        {
            Log.Error(e, "{Message}",
                ErrorMessageStringFormatter.FormatForLogging(e, nameof(CourierRepository),
                    nameof(UpdateAfterHoursCourierScheduleAsync)));
            throw;
        }
    }

    public async Task CreateAfterHoursCourierScheduleAsync(AfterHoursCourierScheduleViewModel request)
    {
        try
        {
            if (!request.StartTime.HasValue)
            {
                throw new ArgumentNullException(nameof(request), "StartTime is required");
            }

            if (!request.EndTime.HasValue)
            {
                throw new ArgumentNullException(nameof(request), "EndTime is required");
            }

            // Add records for each day in batch
            var schedules = request.Days.Select(GetDayOfWeekAsInt).Select(dayOfWeek => new TblAfterhoursCourier
            {
                CourierId = request.CourierId,
                WeekDay = dayOfWeek,
                StartTime = request.StartTime.Value.DateTime,
                EndTime = request.EndTime.Value.DateTime
            }).ToList();

            await Context.TblAfterhoursCouriers.AddRangeAsync(schedules);
            await Context.SaveChangesAsync();
        }
        catch (Exception e)
        {
            Log.Error(e, "{Message}",
                ErrorMessageStringFormatter.FormatForLogging(e, nameof(CourierRepository),
                    nameof(CreateAfterHoursCourierScheduleAsync)));
            throw;
        }
    }

    public async Task DeleteAfterHoursCourierScheduleAsync(int afterHoursScheduleId)
    {
        try
        {
            await Context.TblAfterhoursCouriers
                .Where(s => Context.TblAfterhoursCouriers
                    .Where(c => c.Id == afterHoursScheduleId
                                && (Context.CurrentBypassFilters || Context.TucCouriers.Any(k => k.UccrId == c.CourierId)))
                    .Any(c => c.CourierId == s.CourierId &&
                              c.StartTime == s.StartTime &&
                              c.EndTime == s.EndTime))
                .ExecuteDeleteAsync();
        }
        catch (Exception e)
        {
            Log.Error(e, "{Message}",
                ErrorMessageStringFormatter.FormatForLogging(e, nameof(CourierRepository),
                    nameof(DeleteAfterHoursCourierScheduleAsync)));
            throw;
        }
    }

    public async Task<Suggestion> GetExactCourierByCodeAsync(string courierCode)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(courierCode);
            var code = CourierSearchTerm.Normalise(courierCode);

            return await Context.TucCouriers
                .Where(c => c.Code == code && c.Active)
                .Select(c => new Suggestion
                {
                    Id = c.UccrId,
                    Text = c.Code + ": " + c.UccrName + " " + c.UccrSurname
                })
                .FirstOrDefaultAsync();
        }
        catch (Exception e)
        {
            Log.Error(e, "{Message}",
                ErrorMessageStringFormatter.FormatForLogging(e, nameof(CourierRepository),
                    nameof(GetExactCourierByCodeAsync)));
            throw;
        }
    }

    public async Task<IReadOnlyList<DriverWorkOverviewViewModel>> GetDriverWorkOverviewAsync()
    {
        var now = clock.TenantNow;

        // An open session alone is not enough: drivers routinely never tap log-out, so without a
        // window a session from last week keeps reading "Active" forever. The window spans a whole
        // day so the driver who clocked on at 23:00 is still Active at 01:00.
        var sessionCutoff = now.AddHours(-ActiveSessionWindowHours);

        var drivers = await Context.TucCouriers.ForCandidateList(Context)
            .Where(c => c.Active)
            .OrderBy(c => c.UccrName)
            .ThenBy(c => c.UccrSurname)
            .Take(500)
            .Select(c => new
            {
                c.UccrId,
                CourierName = c.UccrName + " " + c.UccrSurname,
                c.UccrVehicle,
                DriverStatusText = c.CourierLogInOut != null
                                   && c.CourierLogInOut.LogOutTime == null
                                   && c.CourierLogInOut.LogInTime > sessionCutoff
                    ? "Active"
                    : "Inactive"
            })
            .TagWith("GetDriverWorkOverview - Step 1: Active Drivers")
            .ToListAsync();

        if (drivers.Count == 0)
        {
            return [];
        }

        var driverIds = drivers.Select(d => d.UccrId).ToList();

        var jobCounts = await BaseJobRepository.ExcludeRouteMasters(Context, Context.TucJobs
            .Where(j => j.UcjbCourierId.HasValue && driverIds.Contains(j.UcjbCourierId.Value))
            .Where(BaseJobRepository.CurrentWorkJob(now)))
            .GroupBy(j => j.UcjbCourierId!.Value)
            .Select(g => new { CourierId = g.Key, Count = g.Count() })
            .TagWith("GetDriverWorkOverview - Step 2: Job Counts")
            .ToListAsync();

        var jobCountDict = jobCounts.ToDictionary(x => x.CourierId, x => x.Count);

        return
        [
            .. drivers
                .Select(d => new DriverWorkOverviewViewModel
                {
                    CourierId = d.UccrId,
                    Name = d.CourierName,
                    VehicleType = MapVehicleTypeToAbbreviation(d.UccrVehicle) ?? "No Vehicle",
                    JobCount = jobCountDict.GetValueOrDefault(d.UccrId, 0),
                    DriverStatusText = d.DriverStatusText
                })
        ];
    }

    public Task ResetClearListAreaOrderAsync(int courierId) => ResetClearListAreaOrderAsync(courierId, Context);

    public async Task ResetClearListAreaOrderAsync(int courierId, DespatchContext context,
        CancellationToken cancellationToken = default)
    {
        var tenantTime = clock.TenantNow;

        // Count jobs for the courier that are not void and not done
        var jobCount = await context.TucJobs
            .Where(j =>
                j.UcjbVoid == false &&
                j.UcjbJobDone == false &&
                j.UcjbCourierId == courierId)
            .CountAsync(cancellationToken);

        switch (jobCount)
        {
            case 0:
                // Update clear list area order - set status to 3 and format OrderTime
                await context.TblClearListAreaOrders
                    .Where(c => c.CourierId == courierId)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(c => c.Status, 3)
                        .SetProperty(c => c.OrderTime, tenantTime), cancellationToken);
                break;
            case > 0:
            {
                // Check if jobs are only status 5 (picked up) or 8 (late delivery)
                var jobsNotPickedUpOrLate = await context.TucJobs
                    .Where(j =>
                        j.UcjbVoid == false &&
                        j.UcjbJobDone == false &&
                        j.UcjbCourierId == courierId &&
                        j.UcjbStatus != (int)JobStatus.PickedUp &&
                        j.UcjbStatus != (int)JobStatus.LateDelivery)
                    .CountAsync(cancellationToken);

                if (jobsNotPickedUpOrLate == 0)
                {
                    // All jobs are only picked up or late delivery
                    await context.TblClearListAreaOrders
                        .Where(c => c.CourierId == courierId)
                        .ExecuteUpdateAsync(setters => setters
                            .SetProperty(c => c.Status, 5)
                            .SetProperty(c => c.OrderTime, tenantTime), cancellationToken);
                }

                break;
            }
        }
    }

    public async Task<IReadOnlyList<Suggestion>> GetVehicleSizesAsync() => await Context.GetAllVehicleSizesAsync();

    public async Task<IReadOnlyList<Suggestion>> GetAllRegionsAsync() => await Context.GetAllRegionsAsync();

    public async Task<IReadOnlyList<Suggestion>> GetAllSpeedsAsync() => await Context.GetAllSpeedsAsync();

    public async Task<ClearListDebugViewModel> GetClearListDebugAsync(int courierId,
        CancellationToken cancellationToken = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var tenantNow = clock.TenantNow;
        // US and AU driver locations are ZipPolygon (ZIP/postcode) areas; tblCourierGPS.PolygonID is NULL there.
        var usesZipAreas = infoService.IsUsTenant() || infoService.IsAuTenant();

        var courier = await context.TucCouriers
            .Where(c => c.UccrId == courierId)
            .Select(c => new
            {
                c.UccrId,
                c.Code,
                Name = c.UccrName + " " + c.UccrSurname,
                c.UccrChannelId,
                FleetName = c.CourierFleet != null ? c.CourierFleet.UccfName : null,
                c.Active,
                GpsPolygonId = c.CourierGps != null
                    ? (usesZipAreas ? c.CourierGps.ZipPolygonId : c.CourierGps.PolygonId)
                    : null,
                GpsZip = usesZipAreas && c.CourierGps != null && c.CourierGps.ZipPolygon != null
                    ? c.CourierGps.ZipPolygon.Zip
                    : null,
                GpsLatitude = c.CourierGps != null ? c.CourierGps.Latitude : null,
                GpsLongitude = c.CourierGps != null ? c.CourierGps.Longitude : null,
                GpsCreated = c.CourierGps != null ? (DateTime?)c.CourierGps.Created : null,
                LoginTime = c.CourierLogInOut != null ? (DateTime?)c.CourierLogInOut.LogInTime : null,
                LogoutTime = c.CourierLogInOut != null ? c.CourierLogInOut.LogOutTime : null,
                AssignedAreaId = c.TblClearListAreaOrder != null
                    ? (int?)c.TblClearListAreaOrder.ClearListAreaId
                    : null,
                AssignedAreaName = c.TblClearListAreaOrder != null
                    ? c.TblClearListAreaOrder.ClearListArea.Name
                    : null,
                AssignedStatus = c.TblClearListAreaOrder != null
                    ? (int?)c.TblClearListAreaOrder.Status
                    : null
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (courier == null)
        {
            return null;
        }

        // Get polygon name and suburbs
        string polygonName = null;
        List<string> polygonSuburbs = [];
        if (courier.GpsPolygonId.HasValue && usesZipAreas)
        {
            polygonName = courier.GpsZip != null ? $"Postcode {courier.GpsZip}" : null;
        }
        else if (courier.GpsPolygonId.HasValue)
        {
            polygonName = await context.TblPolygons
                .Where(p => p.PolygonId == courier.GpsPolygonId.Value)
                .Select(p => p.Name)
                .FirstOrDefaultAsync(cancellationToken);

            polygonSuburbs = await context.TblPolygonSuburbs
                .Where(ps => ps.PolygonId == courier.GpsPolygonId.Value)
                .Select(ps => ps.Suburb.UcsuName)
                .ToListAsync(cancellationToken);
        }

        // Find which clear list areas this polygon maps to
        var polygonAreaMappings = courier.GpsPolygonId.HasValue
            ? await context.TblClearListAreaPolygons
                .Where(cap => usesZipAreas
                    ? cap.ZipPolygonId == courier.GpsPolygonId.Value
                    : cap.PolygonId == courier.GpsPolygonId.Value)
                .Select(cap => new PolygonAreaMapping
                {
                    ClearListAreaId = cap.ClearListAreaId,
                    ClearListAreaName = cap.ClearListArea.Name,
                    AreaChannelId = cap.ClearListArea.ChannelId,
                    ChannelMatches = cap.ClearListArea.ChannelId == courier.UccrChannelId
                })
                .ToListAsync(cancellationToken)
            : [];

        var gpsAge = courier.GpsCreated.HasValue
            ? (tenantNow - courier.GpsCreated.Value).TotalMinutes
            : (double?)null;

        var isLoggedIn = courier.LoginTime.HasValue
                         && courier.LoginTime.Value.Date >= tenantNow.Date
                         && courier.LogoutTime == null;

        var statusLabel = courier.AssignedStatus switch
        {
            1 => "Top (Green)",
            3 => "Middle (Purple)",
            5 => "Bottom (Blue)",
            _ => courier.AssignedStatus?.ToString() ?? "Not assigned"
        };

        // Build explanation
        var matchingAreas = polygonAreaMappings.Where(m => m.ChannelMatches).ToList();
        var explanation = BuildDebugExplanation(courier.Code, courier.GpsPolygonId, polygonName,
            polygonSuburbs, polygonAreaMappings, matchingAreas, courier.UccrChannelId, gpsAge,
            courier.AssignedAreaName, usesZipAreas ? "ZIP/postcode polygon" : "polygon");

        return new ClearListDebugViewModel
        {
            CourierId = courier.UccrId,
            CourierCode = courier.Code,
            CourierName = courier.Name,
            ChannelId = courier.UccrChannelId,
            FleetName = courier.FleetName,
            GpsPolygonId = courier.GpsPolygonId,
            GpsPolygonName = polygonName,
            GpsPolygonSuburbs = polygonSuburbs,
            GpsLatitude = courier.GpsLatitude,
            GpsLongitude = courier.GpsLongitude,
            GpsTimestamp = courier.GpsCreated,
            GpsAgeMinutes = gpsAge.HasValue ? Math.Round(gpsAge.Value, 1, MidpointRounding.AwayFromZero) : null,
            AssignedClearListAreaId = courier.AssignedAreaId,
            AssignedClearListAreaName = courier.AssignedAreaName,
            AssignedStatus = courier.AssignedStatus,
            AssignedStatusLabel = statusLabel,
            PolygonAreaMappings = polygonAreaMappings,
            IsLoggedIn = isLoggedIn,
            LoginTime = courier.LoginTime,
            Explanation = explanation
        };
    }

    private static string GetPolygonMappingsCacheKey(List<int> clearListAreaIds)
    {
        // Sort IDs to ensure a consistent cache key regardless of order
        var sortedIds = string.Join("-", clearListAreaIds.OrderBy(x => x));
        return $"polygon-mappings:{sortedIds}";
    }

    /// <summary>
    /// The delivery place and completion time of each courier's most recently completed job, keyed by
    /// courier. Feeds the "last delivery" line on the map courier flags. Scoped to the last 30 days so
    /// the descending index on ucjbComplTime carries the scan instead of walking the whole job history;
    /// a courier who has not delivered in a month reads as having no last delivery, which is the
    /// same thing as far as the flag is concerned.
    /// </summary>
    /// <remarks>
    /// Address lines 5 and 6 mean different things per country (NZ: suburb, city; US: township/city,
    /// state), so both are returned raw and the client picks what to show from the user's flag setting.
    /// </remarks>
    private async Task<Dictionary<int, LastDelivery>> GetLastDeliveriesAsync(
        List<int> courierIds, DateTime now, CancellationToken cancellationToken)
    {
        var completionCutoff = now.AddDays(-LastDeliveryLookbackDays);

        var lastDeliveries = await Context.TucJobs
            .Where(j => j.UcjbCourierId.HasValue &&
                        courierIds.Contains(j.UcjbCourierId.Value) &&
                        j.UcjbStatus == (int)JobStatus.Completed &&
                        !j.UcjbVoid &&
                        j.UcjbComplTime.HasValue &&
                        j.UcjbComplTime.Value >= completionCutoff)
            .GroupBy(j => j.UcjbCourierId.Value)
            .Select(g => new
            {
                CourierId = g.Key,
                Place = g.OrderByDescending(j => j.UcjbComplTime)
                    .Select(j => new { j.DeliveryAddressLine5, j.DeliveryAddressLine6 })
                    .FirstOrDefault(),
                CompletedAt = g.Max(j => j.UcjbComplTime)
            })
            .TagWith("GetAvailableCouriers: Last Delivery")
            .ToListAsync(cancellationToken);

        return lastDeliveries
            .Where(d => d.CompletedAt.HasValue)
            .ToDictionary(d => d.CourierId, d => new LastDelivery(
                d.Place?.DeliveryAddressLine5, d.Place?.DeliveryAddressLine6, d.CompletedAt!.Value));
    }

    private readonly record struct LastDelivery(string? Locality, string? Region, DateTime CompletedAt);

    private sealed class AvailableCourierRow
    {
        public int UccrId { get; init; }
        public string UccrName { get; init; } = string.Empty;
        public string UccrSurname { get; init; } = string.Empty;
        public decimal? Latitude { get; init; }
        public decimal? Longitude { get; init; }
        public int ChannelId { get; init; }
        public string UccrVehicle { get; init; } = string.Empty;
        public List<int> ClearListAreaIDs { get; init; } = [];
        public string Code { get; init; } = string.Empty;
        public int? CourierFleetId { get; init; }
        public string? CourierFleetName { get; init; }
        public int DisplayOrder { get; init; }
    }

    private sealed class AvailableCourierJobRow
    {
        public int CourierId { get; init; }
        public DateTime UcjbDate { get; init; }
        public DateTime? UcjbTime { get; init; }
        public int? Minutes { get; init; }
    }

    private async Task<IReadOnlyList<AvailableCourierPosition>> BuildAvailableCourierPositionsAsync(
        List<AvailableCourierRow> courierData,
        List<AvailableCourierJobRow> jobData,
        DateTime now,
        List<int> courierIds,
        CancellationToken cancellationToken)
    {
        var jobsByCourier = jobData
            .GroupBy(j => j.CourierId)
            .ToDictionary(
                g => g.Key,
                g => (Count: g.Count(), TimedJobs: g.Where(j => j.UcjbTime != null).ToList()));

        var lastDeliveries = await GetLastDeliveriesAsync(courierIds, now, cancellationToken);
        var tenantTimeZone = infoService.GetTenantTimeZone();

        return
        [
            .. courierData.Select(c =>
            {
                var hasJobs = jobsByCourier.TryGetValue(c.UccrId, out var jobs);
                var hasLastDelivery = lastDeliveries.TryGetValue(c.UccrId, out var lastDelivery);

                return new AvailableCourierPosition
                {
                    CourierId = c.UccrId,
                    CourierName = c.UccrName + " " + c.UccrSurname,
                    Latitude = c.Latitude,
                    Longitude = c.Longitude,
                    ChannelId = c.ChannelId,
                    VehicleType = MapVehicleTypeToAbbreviation(c.UccrVehicle),
                    ClearListAreaIDs = c.ClearListAreaIDs,
                    Code = c.Code,
                    IsUrgentArmyDriver = c.CourierFleetId != null &&
                                         ((CourierFleet)c.CourierFleetId.Value).IsUrgentArmy(),
                    TotalJobs = hasJobs ? jobs.Count : 0,
                    OverDueJobs = hasJobs
                        ? jobs.TimedJobs.Count(j =>
                            j.UcjbDate.CombineWithTime(j.UcjbTime).AddMinutes(j.Minutes ?? 0) < now)
                        : 0,
                    DisplayOrder = c.DisplayOrder,
                    CourierFleetId = c.CourierFleetId,
                    CourierFleetName = c.CourierFleetName,
                    LastDeliveryLocality = hasLastDelivery ? lastDelivery.Locality : null,
                    LastDeliveryRegion = hasLastDelivery ? lastDelivery.Region : null,
                    LastDeliveryTime = hasLastDelivery
                        ? TimeZoneHelper.SetDateTimeWithTimeZone(lastDelivery.CompletedAt, tenantTimeZone)
                        : null
                };
            })
        ];
    }

    private async Task<IReadOnlyList<AvailableCourierPosition>> GetUsAvailableCourierPositionsAsync(
        CourierLocationRequest data, CancellationToken cancellationToken = default)
    {
        try
        {
            var currentDate = clock.TenantNow;

            // Fleet 29 stays hidden from tenants as before; a client driver sees its own drivers on its own map.
            var agentScoped = Context.CurrentIsAgentScoped;
            var query = Context.TucCouriers.ForCandidateList(Context)
                .Where(c => c.Active &&
                            (agentScoped || c.CourierFleetId != (int)CourierFleet.ClientDriver) &&
                            c.CourierGps != null &&
                            c.CourierGps.Longitude >= data.MinLng &&
                            c.CourierGps.Longitude <= data.MaxLng &&
                            c.CourierGps.Latitude >= data.MinLat &&
                            c.CourierGps.Latitude <= data.MaxLat &&
                            c.CourierLogInOut != null &&
                            c.CourierLogInOut.LogOutTime == null);

            if (data.CourierFleetIds is { Count: > 0 })
            {
                query = query.Where(c => c.CourierFleetId.HasValue
                                         && data.CourierFleetIds.Contains(c.CourierFleetId.Value));
            }

            var courierData = await query
                .Select(c => new AvailableCourierRow
                {
                    UccrId = c.UccrId,
                    UccrName = c.UccrName,
                    UccrSurname = c.UccrSurname,
                    Latitude = c.CourierGps.Latitude ?? 0,
                    Longitude = c.CourierGps.Longitude ?? 0,
                    ChannelId = c.UccrChannelId ?? 0,
                    UccrVehicle = c.UccrVehicle,
                    ClearListAreaIDs = c.CourierGps.ZipPolygon.TblClearListAreaPolygons
                        .Select(x => x.ClearListAreaId).ToList(),
                    Code = c.Code,
                    CourierFleetId = c.CourierFleetId,
                    CourierFleetName = c.CourierFleet != null ? c.CourierFleet.UccfName : null,
                    DisplayOrder = c.TblClearListAreaOrder != null ? c.TblClearListAreaOrder.Status : 0
                })
                .TagWith("GetUsAvailableCouriers - Step 1: Courier Data")
                .ToListAsync(cancellationToken);

            if (courierData.Count == 0)
            {
                return [];
            }

            var courierIds = courierData.Select(c => c.UccrId).ToList();

            var jobData = await BaseJobRepository.ExcludeRouteMasters(Context, Context.TucJobs
                .Where(j => j.UcjbCourierId.HasValue &&
                            courierIds.Contains(j.UcjbCourierId.Value))
                .Where(BaseJobRepository.CurrentWorkJob(currentDate)))
                .Select(j => new AvailableCourierJobRow
                {
                    CourierId = j.UcjbCourierId.Value,
                    UcjbDate = j.UcjbDate,
                    UcjbTime = j.UcjbTime,
                    Minutes = j.AcceptedJobType.Minutes ?? 0
                })
                .TagWith("GetUsAvailableCouriers - Step 2: Job Data")
                .ToListAsync(cancellationToken);

            return await BuildAvailableCourierPositionsAsync(courierData, jobData, currentDate, courierIds, cancellationToken);
        }
        catch (Exception e)
        {
            Log.Error(e, "{Message}",
                ErrorMessageStringFormatter.FormatForLogging(e, nameof(CourierRepository),
                    nameof(GetUsAvailableCourierPositionsAsync)));
            throw;
        }
    }

    private async Task<IReadOnlyList<AvailableCourierPosition>> GetNzAvailableCourierPositionsAsync(
        CourierLocationRequest data, CancellationToken cancellationToken = default)
    {
        try
        {
            var now = clock.TenantNow;

            var query = Context.TucCouriers.ForCandidateList(Context)
                .Where(c => c.Active &&
                            c.CourierLogInOut != null &&
                            c.CourierLogInOut.LogOutTime == null &&
                            c.CourierGps != null &&
                            c.CourierGps.Longitude >= data.MinLng &&
                            c.CourierGps.Longitude <= data.MaxLng &&
                            c.CourierGps.Latitude >= data.MinLat &&
                            c.CourierGps.Latitude <= data.MaxLat);

            if (data.CourierFleetIds is { Count: > 0 })
            {
                query = query.Where(c => c.CourierFleetId.HasValue
                                         && data.CourierFleetIds.Contains(c.CourierFleetId.Value));
            }

            var courierData = await query
                .Select(c => new AvailableCourierRow
                {
                    UccrId = c.UccrId,
                    UccrName = c.UccrName,
                    UccrSurname = c.UccrSurname,
                    Latitude = c.CourierGps.Latitude ?? 0,
                    Longitude = c.CourierGps.Longitude ?? 0,
                    ChannelId = c.UccrChannelId ?? 0,
                    UccrVehicle = c.UccrVehicle,
                    ClearListAreaIDs = c.CourierGps.Polygon.TblClearListAreaPolygons
                        .Select(x => x.ClearListAreaId).ToList(),
                    Code = c.Code,
                    CourierFleetId = c.CourierFleetId,
                    CourierFleetName = c.CourierFleet != null ? c.CourierFleet.UccfName : null,
                    DisplayOrder = c.TblClearListAreaOrder != null ? c.TblClearListAreaOrder.Status : 0
                })
                .TagWith("GetNzAvailableCouriers - Step 1: Courier Data")
                .ToListAsync(cancellationToken);

            if (courierData.Count == 0)
            {
                return [];
            }

            var courierIds = courierData.Select(c => c.UccrId).ToList();

            // Single query for all job data
            var jobData = await BaseJobRepository.ExcludeRouteMasters(Context, Context.TucJobs
                .Where(j => j.UcjbCourierId.HasValue &&
                            courierIds.Contains(j.UcjbCourierId.Value))
                .Where(BaseJobRepository.CurrentWorkJob(now)))
                .Select(j => new AvailableCourierJobRow
                {
                    CourierId = j.UcjbCourierId.Value,
                    UcjbDate = j.UcjbDate,
                    UcjbTime = j.UcjbTime,
                    Minutes = j.AcceptedJobType.Minutes
                })
                .TagWith("GetNzAvailableCouriers - Step 2: Job Data")
                .ToListAsync(cancellationToken);

            return await BuildAvailableCourierPositionsAsync(courierData, jobData, now, courierIds, cancellationToken);
        }
        catch (Exception e)
        {
            Log.Error(e, "{Message}",
                ErrorMessageStringFormatter.FormatForLogging(e, nameof(CourierRepository),
                    nameof(GetNzAvailableCourierPositionsAsync)));
            throw;
        }
    }

    internal static List<ClearListResult> BuildClearListResultsInMemory(
        List<CourierClearListDto> areaCouriers,
        Dictionary<int, List<CourierJobSuburbDto>> jobsByCourier,
        Dictionary<int, List<SuburbClearListAreaDto>> suburbLookup,
        Dictionary<(decimal, decimal), List<SuburbClearListAreaDto>> coordinateLookup,
        bool isUsTenant,
        DateTime currentDate,
        Dictionary<string, List<SuburbClearListAreaDto>> postcodeLookup = null)
    {
        var clearListResults = new List<ClearListResult>();

        foreach (var courier in areaCouriers)
        {
            var courierJobs = jobsByCourier.GetValueOrDefault(courier.UccrId, []);
            var deliverCodes = new List<string>();

            if (courierJobs.Count != 0)
            {
                var jobsByArea = courierJobs
                    .GroupBy(job =>
                    {
                        List<SuburbClearListAreaDto> areaOptions = null;

                        if (postcodeLookup != null)
                        {
                            // AU: by delivery postcode
                            if (!string.IsNullOrWhiteSpace(job.DeliveryPostCode))
                            {
                                postcodeLookup.TryGetValue(NormaliseAuPostcode(job.DeliveryPostCode), out areaOptions);
                            }
                        }
                        else if (isUsTenant)
                        {
                            if (job.DeliveryLatitude.HasValue && job.DeliveryLongitude.HasValue)
                            {
                                coordinateLookup.TryGetValue(
                                    (job.DeliveryLatitude.Value, job.DeliveryLongitude.Value),
                                    out areaOptions);
                            }
                        }
                        else
                        {
                            if (job.ToSuburbId.HasValue)
                            {
                                suburbLookup.TryGetValue(job.ToSuburbId.Value, out areaOptions);
                            }
                        }

                        if (areaOptions == null)
                        {
                            return "O";
                        }

                        var matchingSameChannel = areaOptions
                            .FirstOrDefault(sca => sca.ChannelId == courier.UccrChannelId);

                        if (matchingSameChannel != null)
                        {
                            return matchingSameChannel.Code;
                        }

                        var matchingDifferentChannel = areaOptions
                            .FirstOrDefault(sca => sca.ChannelId != courier.UccrChannelId);

                        return matchingDifferentChannel?.Code ?? "O";
                    })
                    .Select(g => new
                    {
                        DeliverCode = g.Key,
                        JobCount = g.Count()
                    });

                deliverCodes =
                [
                    .. jobsByArea
                        .Select(area =>
                            area.DeliverCode + (area.JobCount > 0 ? area.JobCount.ToString() : string.Empty))
                ];
            }

            // Build courier code with indicators
            var codeBuilder = courier.Code;
            if (courier.SendJobsViaSms)
            {
                codeBuilder += "#";
            }

            if (courier.GpsCreated.HasValue &&
                (currentDate - courier.GpsCreated.Value).TotalMinutes > 3)
            {
                codeBuilder += "*";
            }

            if (!courier.AutoDespatch)
            {
                codeBuilder += "^";
            }

            if (courier.UccrVehicle == "Truck")
            {
                codeBuilder += "T";
            }

            clearListResults.Add(new ClearListResult
            {
                CourierId = courier.UccrId,
                Code = codeBuilder,
                DisplayOrder = courier.DisplayOrder ?? 0,
                Deliver = string.Join(",", deliverCodes),
                DisplayOrderDesc = courier.DisplayOrder == 1 ? courier.OrderTime : null,
                DisplayOrderAsc = courier.DisplayOrder != 1 ? courier.OrderTime : null,
                AutoDespatch = courier.AutoDespatch
            });
        }

        // Add static separator rows and sort
        return
        [
            .. clearListResults
                .Concat(StaticSeparatorRows)
                .OrderBy(x => x.DisplayOrder)
                .ThenBy(x => x.DisplayOrderDesc)
                .ThenBy(x => x.DisplayOrderAsc)
                .ThenBy(x => x.Code)
                .ThenBy(x => x.Deliver)
        ];
    }

    // ===================================================================
    // PARALLEL QUERY HELPER METHODS FOR GetClearListsAsync
    // ===================================================================

    /// <summary>
    /// Query 1: Get all clear list areas for the given despatch view IDs.
    /// </summary>
    private async Task<IReadOnlyList<ClearListAreaDto>> GetClearListAreasAsync(IReadOnlyList<int> despatchViewIds,
        CancellationToken cancellationToken = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        return await context.TblDespatchViews
            .Where(dv => despatchViewIds.Contains(dv.DespatchViewId))
            .SelectMany(dv => dv.DespatchViewZoneGroups)
            .Select(dvzg => dvzg.ZoneGroup.ClearListArea)
            .Where(cla => cla != null)
            .Distinct()
            .Select(cl => new ClearListAreaDto
            {
                ClearListAreaId = cl.ClearListAreaId,
                AreaName = cl.Name,
                AreaOrder = cl.Order
            })
            .TagWith("GetClearLists - Wave 1: Clear List Areas")
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Query 3&4: Get all courier data with GPS, Fleet info.
    /// </summary>
    private async Task<IReadOnlyList<CourierClearListDto>> GetAllCourierDataAsync(DateTime currentDateOnly,
        CancellationToken cancellationToken = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        return await context.TucCouriers.ForCandidateList(context)
            .Where(c => c.Active && c.TblClearListAreaOrder != null)
            .Where(c => c.CourierFleetId == (int)CourierFleet.UaAucklandP2P ||
                        (c.CourierLogInOut != null &&
                         c.CourierLogInOut.LogInTime >= currentDateOnly &&
                         c.CourierLogInOut.LogOutTime == null))
            .Where(c => c.CourierFleet.DisplayOnClearlistsDespatch)
            .Select(c => new CourierClearListDto
            {
                UccrId = c.UccrId,
                Code = c.Code,
                Name = c.UccrName + " " + c.UccrSurname,
                DangerousGoods = c.UccrDangerousGoods == 1,
                DgLicenseExpiry = c.DglicenseExpiry,
                UccrChannelId = c.UccrChannelId,
                SendJobsViaSms = c.SendJobsViaSms,
                AutoDespatch = c.AutoDespatch,
                UccrVehicle = c.UccrVehicle,
                CourierGpsid = c.CourierGpsid,
                GpsCreated = c.CourierGps != null ? c.CourierGps.Created : null,
                PolygonId = c.CourierGps != null ? c.CourierGps.PolygonId : null,
                ZipPolygonId = c.CourierGps != null ? c.CourierGps.ZipPolygonId : null,
                JobCount = 0
            })
            .OrderBy(c => c.Code)
            .TagWith("GetClearLists - Wave 1: All Courier Data with GPS")
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Query 2: Get polygon mappings for clear list areas (cached).
    /// </summary>
    private async Task<IReadOnlyList<PolygonChannelMapping>> GetPolygonMappingsAsync(List<int> clearListAreaIds,
        CancellationToken cancellationToken = default)
    {
        var cacheKey = $"{infoService.GetCurrentTenantId()}:{GetPolygonMappingsCacheKey(clearListAreaIds)}";

        return await cache.GetOrCreateAsync(
            cacheKey,
            async entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5);
                entry.Priority = CacheItemPriority.Normal;

                Log.Information("Cache MISS for polygon mappings - fetching from database");

                await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
                return await Context.TblClearListAreas
                    .Where(cla => clearListAreaIds.Contains(cla.ClearListAreaId))
                    .Join(
                        Context.TblClearListAreaPolygons,
                        cla => cla.ClearListAreaId,
                        cap => cap.ClearListAreaId,
                        (cla, cap) => new PolygonChannelMapping
                        {
                            ClearListAreaId = cap.ClearListAreaId,
                            PolygonId = cap.PolygonId,
                            ZipPolygonId = cap.ZipPolygonId,
                            ChannelId = cla.ChannelId
                        })
                    .ToListAsync(cancellationToken: cancellationToken);
            }) ?? [];
    }

    /// <summary>
    /// Query 7: Check whether any area filters exist for total remaining calculation.
    /// </summary>
    private async Task<bool> HasAreaFiltersAsync(IReadOnlyList<ClearListAreaDto> clearLists,
        CancellationToken cancellationToken = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var clearListNames = clearLists.Select(cl => cl.AreaName);

        return await context.TblDespatchViews
            .Where(v => v.ShowOnAssistDespatch == true &&
                        clearListNames.Contains(v.Name) &&
                        v.WhereCondition != null && v.WhereCondition != string.Empty)
            .TagWith("GetClearLists - Wave 2: Has Area Filters")
            .AnyAsync(cancellationToken);
    }

    /// <summary>
    /// Query 4b: Get display orders for couriers.
    /// </summary>
    private async Task<IReadOnlyList<DisplayOrderDto>> GetDisplayOrdersAsync(List<int> courierIds,
        CancellationToken cancellationToken = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        return await context.TblClearListAreaOrders
            .Where(cao => courierIds.Contains(cao.CourierId))
            .Select(cao => new DisplayOrderDto
            {
                CourierId = cao.CourierId,
                Status = cao.Status,
                OrderTime = cao.OrderTime
            })
            .TagWith("GetClearLists - Wave 2: Display Orders")
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Query 5: Get all jobs for couriers.
    /// </summary>
    private async Task<IReadOnlyList<CourierJobSuburbDto>> GetAllJobsAsync(
        List<int> courierIds, DateTime startDate, DateTime endDate, CancellationToken cancellationToken = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        return await context.TucJobs
            .Where(job => !job.UcjbJobDone &&
                          !job.UcjbVoid &&
                          job.UcjbDate >= startDate &&
                          job.UcjbDate < endDate &&
                          job.UcjbCourierId.HasValue &&
                          courierIds.Contains(job.UcjbCourierId.Value))
            .Select(job => new CourierJobSuburbDto
            {
                CourierId = job.UcjbCourierId.Value,
                ToSuburbId = job.UcjbTo,
                DeliveryLatitude = job.DeliveryLatitude,
                DeliveryLongitude = job.DeliveryLongitude,
                DeliveryPostCode = job.DeliveryAddressLine7
            })
            .TagWith("GetClearLists - Wave 2: All Jobs")
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Query 6: Get suburb to clear list area mappings.
    /// </summary>
    private async Task<Dictionary<int, List<SuburbClearListAreaDto>>> GetSuburbMappingsAsync(HashSet<int> allSuburbIds,
        CancellationToken cancellationToken = default)
    {
        if (allSuburbIds.Count == 0)
        {
            return [];
        }

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var suburbClearListAreas = await context.TblPolygonSuburbs
            .Where(ps => allSuburbIds.Contains(ps.SuburbId))
            .Join(context.TblPolygons,
                ps => ps.PolygonId,
                p => p.PolygonId,
                (ps, p) => new { ps.SuburbId, p.PolygonId })
            .Join(context.TblClearListAreaPolygons,
                p => p.PolygonId,
                cap => cap.PolygonId,
                (p, cap) => new { p.SuburbId, cap.ClearListAreaId })
            .Join(context.TblClearListAreas,
                cap => cap.ClearListAreaId,
                cla => cla.ClearListAreaId,
                (cap, cla) => new SuburbClearListAreaDto
                {
                    SuburbId = cap.SuburbId,
                    ClearListAreaId = cla.ClearListAreaId,
                    Code = cla.Code,
                    ChannelId = cla.ChannelId
                })
            .TagWith("GetClearLists - Wave 3: Suburb Mappings")
            .ToListAsync(cancellationToken);

        return suburbClearListAreas
            .GroupBy(sca => sca.SuburbId)
            .ToDictionary(g => g.Key, g => g.ToList());
    }

    /// <summary>
    /// Query 6b (US): Map delivery coordinates → ZipPolygon → ClearListArea.
    /// </summary>
    private async Task<Dictionary<(decimal, decimal), List<SuburbClearListAreaDto>>>
        GetCoordinateMappingsAsync(HashSet<(decimal lat, decimal lng)> coordinates,
            CancellationToken cancellationToken = default)
    {
        if (coordinates.Count == 0)
        {
            return [];
        }

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var latitudes = coordinates.Select(c => c.lat).Distinct().ToList();
        var longitudes = coordinates.Select(c => c.lng).Distinct().ToList();

        var results = await context.ZipPolygons
            .Where(zp => zp.Latitude.HasValue && zp.Longitude.HasValue &&
                         latitudes.Contains(zp.Latitude.Value) &&
                         longitudes.Contains(zp.Longitude.Value))
            .Join(context.TblClearListAreaPolygons,
                zp => zp.ZipPolygonId,
                cap => cap.ZipPolygonId,
                (zp, cap) => new { zp.Latitude, zp.Longitude, cap.ClearListAreaId })
            .Join(context.TblClearListAreas,
                x => x.ClearListAreaId,
                cla => cla.ClearListAreaId,
                (x, cla) => new
                {
                    Lat = x.Latitude!.Value,
                    Lng = x.Longitude!.Value,
                    cla.ClearListAreaId,
                    cla.Code,
                    cla.ChannelId
                })
            .TagWith("GetClearLists - Wave 3: Coordinate Mappings (US)")
            .ToListAsync(cancellationToken);

        return results
            .Where(r => coordinates.Contains((r.Lat, r.Lng)))
            .GroupBy(r => (r.Lat, r.Lng))
            .ToDictionary(
                g => g.Key,
                g => g.Select(r => new SuburbClearListAreaDto
                {
                    SuburbId = 0,
                    ClearListAreaId = r.ClearListAreaId,
                    Code = r.Code,
                    ChannelId = r.ChannelId
                }).ToList());
    }

    /// <summary>
    /// AU postcodes are 4 digits. Jobs booked while the zip padding still treated AU like the US were stored as
    /// 5 digits with a leading zero (2000 as 02000); ZipPolygon.Zip holds the 4-digit form.
    /// </summary>
    internal static string NormaliseAuPostcode(string postcode)
    {
        var trimmed = postcode.Trim();
        return trimmed.Length == 5 && trimmed[0] == '0' ? trimmed[1..] : trimmed;
    }

    /// <summary>
    /// AU: postcode (ZipPolygon.Zip) to the clear list areas that include it.
    /// </summary>
    private async Task<Dictionary<string, List<SuburbClearListAreaDto>>> GetPostcodeMappingsAsync(
        HashSet<string> postcodes, CancellationToken cancellationToken = default)
    {
        if (postcodes.Count == 0)
        {
            return new Dictionary<string, List<SuburbClearListAreaDto>>(StringComparer.OrdinalIgnoreCase);
        }

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var wanted = postcodes.ToList();

        var results = await context.ZipPolygons
            .Where(zp => wanted.Contains(zp.Zip))
            .Join(context.TblClearListAreaPolygons,
                zp => zp.ZipPolygonId,
                cap => cap.ZipPolygonId,
                (zp, cap) => new { zp.Zip, cap.ClearListAreaId })
            .Join(context.TblClearListAreas,
                x => x.ClearListAreaId,
                cla => cla.ClearListAreaId,
                (x, cla) => new { x.Zip, cla.ClearListAreaId, cla.Code, cla.ChannelId })
            .TagWith("GetClearLists - Wave 3: Postcode Mappings (AU)")
            .ToListAsync(cancellationToken);

        return results
            .GroupBy(r => r.Zip, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => g.Select(r => new SuburbClearListAreaDto
                {
                    SuburbId = 0,
                    ClearListAreaId = r.ClearListAreaId,
                    Code = r.Code,
                    ChannelId = r.ChannelId
                }).ToList(),
                StringComparer.OrdinalIgnoreCase);
    }

    internal readonly record struct AreaCountScope(int? NpAgentId, string CacheKey);

    // GetAreaRemainingCounts is tenant-wide unless given @NpAgentId: staff get it unscoped, a network
    // partner or client driver its own jobs only, and anyone else (customers, unlinked partners) no counts.
    internal static AreaCountScope? AreaCountScopeFor(DespatchContext context)
    {
        const string cacheKey = "ClearList:AreaRemainingCounts";
        if (context.CurrentBypassFilters)
        {
            return new AreaCountScope(null, cacheKey);
        }

        return context is { CurrentIsAgentScoped: true, CurrentNpAgentId: { } npAgentId }
            ? new AreaCountScope(npAgentId, $"{cacheKey}:np:{npAgentId}")
            : null;
    }

    private async Task<Dictionary<string, int>> GetTotalRemainingForAllAreasAsync(
        bool hasAreaFilters, CancellationToken cancellationToken = default)
    {
        var scope = AreaCountScopeFor(Context);
        if (!hasAreaFilters || scope is not { } areaScope)
        {
            return new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        }

        return await cache.GetOrCreateAsync($"{infoService.GetCurrentTenantId()}:{areaScope.CacheKey}", async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(30);

            Log.Information("AreaRemainingCounts cache MISS - calling stored procedure");

            await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);

            var results = areaScope.NpAgentId is { } npAgentId
                ? await context.Database
                    .SqlQuery<AreaRemainingCountDto>($"EXEC dbo.GetAreaRemainingCounts @NpAgentId = {npAgentId}")
                    .ToListAsync(cancellationToken)
                : await context.Database
                    .SqlQueryRaw<AreaRemainingCountDto>("EXEC dbo.GetAreaRemainingCounts")
                    .ToListAsync(cancellationToken);

            return results
                .Where(r => r.Remaining >= 0)
                .ToDictionary(r => r.AreaName.ToLower(), r => r.Remaining, StringComparer.OrdinalIgnoreCase);
        }) ?? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    }

    private static List<ClearListSection> BuildClearListSection(
        List<ClearListResult> data,
        Dictionary<int, CourierClearListDto> courierLookup,
        int displayOrder
    )
    {
        if (data == null)
        {
            return [];
        }

        return
        [
            .. data
                .Where(c => c.DisplayOrder == displayOrder)
                .Select(x =>
                {
                    var courier = x.CourierId.HasValue
                        ? courierLookup.GetValueOrDefault(x.CourierId.Value)
                        : null;
                    return new ClearListSection
                    {
                        CourierNumber = x.Code,
                        CourierData = BuildCourierData(x, courierLookup),
                        Destinations = BuildDestinations(x.Deliver),
                        JobCount = courier?.JobCount ?? 0
                    };
                })
        ];
    }

    private static CourierData BuildCourierData(
        ClearListResult result,
        Dictionary<int, CourierClearListDto> courierLookup
    )
    {
        var courier = result?.CourierId.HasValue == true
            ? courierLookup.GetValueOrDefault(result.CourierId.Value)
            : null;

        return new CourierData
        {
            Courier = $"{courier?.Code} {courier?.Name}".Trim(),
            Location = "Unknown",
            Pu = "Unknown",
            Del = result?.Deliver ?? "Unknown",
            Lrm = "Unknown",
            Eta2Lrm = "Unknown",
            CourierId = result?.CourierId,
            EarningsBehindBy = courier?.EarningsBehindBy,
            MinimumEndsAt = courier?.MinimumEndsAt,
            MinimumAlertMinutes = courier?.MinimumAlertMinutes
        };
    }

    private static List<Destination> BuildDestinations(string deliver) =>
        deliver
            ?.Split(',')
            .Select((d, index) => new Destination { Id = index + 1, Label = d.Trim() })
            .Where(y => !string.IsNullOrWhiteSpace(y.Label))
            .ToList() ?? [];

    private static string CalculateDuration(DateTime startTime, DateTime endTime)
    {
        // Extract only the time components
        var startTimeOnly = startTime.TimeOfDay;
        var endTimeOnly = endTime.TimeOfDay;

        // If end time is earlier than start time, assume it's the next day
        if (endTimeOnly < startTimeOnly)
        {
            endTimeOnly = endTimeOnly.Add(TimeSpan.FromDays(1));
        }

        var duration = endTimeOnly - startTimeOnly;
        return (int)duration.TotalHours + "h " + duration.Minutes + "m";
    }

    private static string CourierActiveDuration(DateTime loginTime, DateTime? logoutTime)
    {
        if (!logoutTime.HasValue)
        {
            return "Currently Active";
        }

        var duration = logoutTime.Value - loginTime;

        // If logout time is before login time, assume it's the next day
        if (duration.TotalMinutes < 0)
        {
            logoutTime = logoutTime.Value.AddDays(1);
            duration = logoutTime.Value - loginTime;
        }

        var hours = (int)duration.TotalHours;
        var minutes = duration.Minutes;

        return hours + "h " + minutes.ToString().PadLeft(2, '0') + "m";
    }

    private static int GetDayOfWeekAsInt(string dayOfWeek) => DayOfWeekHelper.DayNameToSqlInt(dayOfWeek);


    /// <summary>
    /// Maps full vehicle type names to single character abbreviations
    /// Based on DESWEB_stpMapEnvelope stored procedure logic
    /// </summary>
    private static string MapVehicleTypeToAbbreviation(string vehicleType)
    {
        if (string.IsNullOrEmpty(vehicleType))
        {
            return null;
        }

        return vehicleType switch
        {
            "Hatchback" or "Sedan" => "C",
            "MotorBike" => "M",
            "Pushbike" => "B",
            "Station Wagon" => "W",
            "StationWagon" => "W",
            "Truck" => "T",
            "Utility" or "Van" => "V",
            _ => vehicleType // Return original if no match
        };
    }

    private static string BuildDebugExplanation(
        string code, int? gpsPolygonId, string polygonName,
        List<string> suburbs, List<PolygonAreaMapping> allMappings,
        List<PolygonAreaMapping> matchingAreas, int? channelId,
        double? gpsAge, string assignedAreaName, string polygonKind = "polygon")
    {
        var lines = new List<string>();

        if (gpsPolygonId == null)
        {
            lines.Add($"Driver {code} has NO GPS {polygonKind} — they won't appear in any clear list area.");
            return string.Join(" ", lines);
        }

        var suburbList = suburbs.Count > 0 ? string.Join(", ", suburbs) : polygonName ?? "unknown";
        lines.Add($"Driver {code}'s GPS places them in {polygonKind} {gpsPolygonId} ({suburbList}).");

        if (gpsAge is > 3)
        {
            lines.Add($"WARNING: GPS is {gpsAge:F0} minutes old — location may be stale.");
        }

        if (allMappings.Count == 0)
        {
            lines.Add("This polygon is NOT mapped to any clear list area — driver won't appear on the board.");
        }
        else
        {
            var areaNames = allMappings.Select(m => $"{m.ClearListAreaName} (ch:{m.AreaChannelId})");
            lines.Add($"This polygon is mapped to: {string.Join(", ", areaNames)}.");

            if (matchingAreas.Count == 0)
            {
                lines.Add(
                    $"NONE of those areas match the driver's channel ({channelId}) — driver won't appear.");
            }
            else
            {
                var matched = string.Join(", ", matchingAreas.Select(m => m.ClearListAreaName));
                lines.Add($"Channel match found — driver appears in: {matched}.");
            }
        }

        if (assignedAreaName != null)
        {
            lines.Add(
                $"Admin assigned this driver to \"{assignedAreaName}\" via TblClearListAreaOrder (this controls the row position, not which area column they appear in).");
        }

        return string.Join(" ", lines);
    }

    private const int MaxExportRows = 10_000;

    public async Task<IReadOnlyList<CourierEmailViewModel>> GetCourierEmailsForExportAsync(PaginatedRequest request)
    {
        var query = Context.TucCouriers
            .Where(c => c.UccrEmail != null);

        if (!string.IsNullOrWhiteSpace(request.SearchTerm))
        {
            var searchPattern = $"%{request.SearchTerm}%";
            query = query.WithSearchFilter(searchPattern);
        }

        return await query
            .OrderBy(c => c.UccrName)
            .ThenBy(c => c.UccrSurname)
            .Take(MaxExportRows)
            .Select(c => new CourierEmailViewModel
            {
                CourierId = c.UccrId,
                Code = c.Code,
                Name = c.UccrName + " " + c.UccrSurname,
                Email = c.UccrEmail,
                Phone = c.UccrMobile,
                Fleet = c.CourierFleet != null ? c.CourierFleet.UccfName : "Not Available"
            })
            .TagWith("GetCourierEmailsForExport")
            .ToListAsync();
    }
}
