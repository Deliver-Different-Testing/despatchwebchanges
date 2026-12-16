using DespatchWeb.EntityClasses;
using DespatchWeb.Enums;
using DespatchWeb.Helpers;
using DespatchWeb.Interfaces;
using DespatchWeb.Models.Dto;
using Microsoft.EntityFrameworkCore;
using Serilog;

namespace DespatchWeb.Repositories;

public partial class JobRepository
{
    /// <summary>
    /// Retrieves job details required for US tenant rating calculations from the active jobs table.
    /// </summary>
    public async Task<JobRatingDetailsDto> GetJobDetailsForRatingAsync(int jobId)
    {
        var jobDetails = await Context.TucJobs
            .Where(j => j.UcjbId == jobId)
            .Select(JobMappings.JobRatingUsMapping())
            .FirstOrDefaultAsync();

        ArgumentNullException.ThrowIfNull(jobDetails);
        return jobDetails with { ExtraStopOffs = await CountLinkedStopsAsync(Context, jobId) };
    }

    /// <summary>
    /// Retrieves job details required for NZ tenant rating calculations.
    /// Queries either active or archived jobs table based on the isArchived parameter.
    /// </summary>
    public async Task<JobRatingDetailsDtoNz> GetJobDetailsForRatingNzAsync(int jobId, bool isArchived)
    {
        var jobDetails = isArchived
            ? await Context.TucJobArchives
                .Where(j => j.UcjbId == jobId)
                .Select(JobMappings.JobRatingNzArchiveMapping())
                .FirstOrDefaultAsync()
            : await Context.TucJobs
                .Where(j => j.UcjbId == jobId)
                .Select(JobMappings.JobRatingNzMapping())
                .FirstOrDefaultAsync();

        ArgumentNullException.ThrowIfNull(jobDetails);
        return jobDetails;
    }

    private const int LinkedStopRelationshipTypeId = 13;

    private static Task<int> CountLinkedStopsAsync(DespatchContext context, int jobId) =>
        context.TucJobs.CountAsync(j =>
            j.ParentId == jobId && j.JobRelationshipTypeId == LinkedStopRelationshipTypeId && !j.UcjbVoid);

    /// <inheritdoc />
    public async Task<JobRatingDetailsDto> GetJobDetailsForRatingAsync(DespatchContext context, int jobId)
    {
        var jobDetails = await context.TucJobs
            .Where(j => j.UcjbId == jobId)
            .Select(JobMappings.JobRatingUsMapping())
            .FirstOrDefaultAsync();

        ArgumentNullException.ThrowIfNull(jobDetails);

        // Precompute the airport-match flags on the SAME connection. Without this, the
        // downstream rating path (CallRatingProcedureAsync) re-reads the job row via the
        // repository's own connection — which self-blocks against an open transaction that
        // holds locks on the (still-uncommitted) row, e.g. during a split re-rate.
        var isFromAirport = await context.DoesAddressMatchAirportAsync(jobId, true);
        var isToAirport = await context.DoesAddressMatchAirportAsync(jobId, false);

        return jobDetails with
        {
            PrecomputedIsFromAddressAirport = isFromAirport,
            PrecomputedIsToAddressAirport = isToAirport,
            ExtraStopOffs = await CountLinkedStopsAsync(context, jobId)
        };
    }

    /// <inheritdoc />
    public async Task<JobRatingDetailsDtoNz> GetJobDetailsForRatingNzAsync(
        DespatchContext context, int jobId, bool isArchived)
    {
        var jobDetails = isArchived
            ? await context.TucJobArchives
                .Where(j => j.UcjbId == jobId)
                .Select(JobMappings.JobRatingNzArchiveMapping())
                .FirstOrDefaultAsync()
            : await context.TucJobs
                .Where(j => j.UcjbId == jobId)
                .Select(JobMappings.JobRatingNzMapping())
                .FirstOrDefaultAsync();

        ArgumentNullException.ThrowIfNull(jobDetails);
        return jobDetails;
    }

    /// <summary>
    /// Retrieves prebook job details required for US tenant rating calculations.
    /// </summary>
    public async Task<JobRatingDetailsDto> GetJobBookingDetailsForRatingAsync(int jobId)
    {
        var jobDetails = await Context.TucJobBookings
            .Where(j => j.UcbkId == jobId)
            .Select(JobMappings.JobBookingRatingUsMapping())
            .FirstOrDefaultAsync();

        ArgumentNullException.ThrowIfNull(jobDetails);
        return jobDetails;
    }

    /// <summary>
    /// Retrieves prebook job details required for NZ tenant rating calculations.
    /// </summary>
    public async Task<JobRatingDetailsDtoNz> GetJobBookingDetailsForRatingNzAsync(int jobId)
    {
        var jobDetails = await Context.TucJobBookings
            .Where(j => j.UcbkId == jobId)
            .Select(JobMappings.JobBookingRatingNzMapping())
            .FirstOrDefaultAsync();

        ArgumentNullException.ThrowIfNull(jobDetails);
        return jobDetails;
    }

    internal async Task StoreMeasuredMilesAsync(RateJobUsDto dto) =>
        await Context.TucJobs
            .Where(j => j.UcjbId == dto.JobId && !j.TotalDistanceIsManual
                        && (j.ParentId == null || j.ParentId == j.UcjbId))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(j => j.TotalDistance, dto.TotalMiles)
                .SetProperty(j => j.TotalDistanceRouteKey, dto.MilesRouteKey));

    /// <summary>
    /// Rates a US tenant job by calling the rating stored procedure and saving the pricing breakdown.
    /// Skips update if the calculated price matches the previous rate.
    /// </summary>
    public async Task RateJobUsAsync(RateJobUsDto dto)
    {
        var isRatedManually = dto.IsPrebook
            ? await Context.TucJobBookings.Where(j => j.UcbkId == dto.JobId)
                .Select(j => j.RatedManually).FirstOrDefaultAsync()
            : await Context.TucJobs.Where(j => j.UcjbId == dto.JobId)
                .Select(j => j.RatedManually).FirstOrDefaultAsync();

        if (isRatedManually)
        {
            Log.Information("Job {Job} is manually rated. Skipping automatic rate update", dto.JobId);
            return;
        }

        var (rate, description, outsideDistance) = await CallRatingProcedureAsync(dto);

        if (dto.MilesMeasured && !dto.IsPrebook)
        {
            await StoreMeasuredMilesAsync(dto);
        }

        // No rate row came back for the job's service (e.g. Zone rates first now hides a mileage service on a zone trip).
        // A re-rate must never clear or zero a price for that: keep the price and breakdown, and tell the dispatcher.
        if (rate is null)
        {
            Log.Warning("Service {Speed} is no longer offered on this trip. Keeping the existing price for job {Job}", dto.Speed, dto.JobId);
            await SaveNoteAsync(dto.JobId,
                $"Re-rate skipped: this service is no longer offered on this trip, so the price ({dto.PreviousRate}) was kept. Change the service to re-price.",
                true, noteType: NoteType.PricingUpdate);
            return;
        }

        // Perimeter surcharge: keep the figure the rate was priced on, so the next re-rate reuses it while the route is unchanged.
        // Stored when the route was just measured (the old figure no longer applies) or when the job had none yet.
        if (!dto.IsPrebook && outsideDistance.HasValue && (dto.MilesMeasured || dto.StoredOutsideDistance is null))
        {
            await Context.TucJobs
                .Where(j => j.UcjbId == dto.JobId && (j.ParentId == null || j.ParentId == j.UcjbId))
                .ExecuteUpdateAsync(setters => setters.SetProperty(j => j.OutsidePerimeterDistance, outsideDistance));
        }

        if (dto.PreviousRate == rate)
        {
            Log.Information("Price is unchanged. Not updating job {Job}", dto.JobId);
            return;
        }

        Log.Information("Pricing breakdown is: {DescriptionValue}", description);

        if (dto.IsPrebook)
        {
            var effectiveJobBookingId = await Context.GetEffectiveJobBookingIdAsync(dto.JobId);
            var returnValue = new OutputParameter<int>();
            await Context.Procedures.DD_InsertPricingBreakdownAsync(
                jobID: null,
                prebookJobID: effectiveJobBookingId,
                pricingBreakdown: description,
                returnValue: returnValue
            );
        }
        else
        {
            var effectiveJobId = await Context.GetEffectiveJobIdAsync(dto.JobId);
            var returnValue = new OutputParameter<int>();
            await Context.Procedures.DD_InsertPricingBreakdownAsync(
                jobID: effectiveJobId,
                prebookJobID: null,
                pricingBreakdown: description,
                returnValue: returnValue
            );

            // DD_InsertPricingBreakdown deletes and re-inserts every non-accessorial row for this
            // job, so a split parent's PricingBreakdownAllocation rows cascade away with the old
            // items and must be reseeded against the new ones — otherwise every leg's header keeps
            // showing figures derived from the pre-re-rate breakdown.
            if (await IsLiveSplitParentAsync(effectiveJobId, isArchived: false))
            {
                await PricingBreakdownAllocation.RewriteAllocationsForParentAsync(Context, effectiveJobId);
            }
        }

        var printableRate = rate ?? 0;
        await SaveNoteAsync(dto.JobId, $"Repriced from {dto.PreviousRate} to {printableRate}", true,
            noteType: NoteType.PricingUpdate);
    }

    /// <inheritdoc cref="IJobCommandRepository.ResolvePricingBreakdownTypeIdAsync" />
    public Task<int?> ResolvePricingBreakdownTypeIdAsync(string chargeName, bool isAccessorial) =>
        PricingBreakdownTypes.ResolveAsync(Context, chargeName, isAccessorial);

    /// <inheritdoc cref="IJobCommandRepository.SetJobRatedManuallyAsync" />
    public async Task SetJobRatedManuallyAsync(int jobId, bool isBooking, bool ratedManually)
    {
        // Client Driver jobs are zero-rated by a DB trigger and must never be re-priced from tenant rate cards,
        // so a re-rate must not clear the flag that makes the rating paths skip them.
        var clearingFlag = !ratedManually;
        var clientDriverType = (int)ClientType.ClientDriver;

        if (isBooking)
        {
            await Context.TucJobBookings
                .Where(j => j.UcbkId == jobId)
                .Where(j => !clearingFlag
                    || !Context.TucClients.Any(c => c.UcclId == j.UcbkClientId && c.ClientTypeId == clientDriverType))
                .ExecuteUpdateAsync(setters => setters.SetProperty(j => j.RatedManually, ratedManually));
            return;
        }

        var jobRowExists = await Context.TucJobs.AnyAsync(j => j.UcjbId == jobId);

        if (jobRowExists)
        {
            await Context.TucJobs
                .Where(j => j.UcjbId == jobId)
                .Where(j => !clearingFlag
                    || !Context.TucClients.Any(c => c.UcclId == j.UcjbClientId && c.ClientTypeId == clientDriverType))
                .ExecuteUpdateAsync(setters => setters.SetProperty(j => j.RatedManually, ratedManually));
            return;
        }

        await Context.TucJobArchives
            .Where(j => j.UcjbId == jobId)
            .Where(j => !clearingFlag
                || !Context.TucClients.Any(c => c.UcclId == j.UcjbClientId && c.ClientTypeId == clientDriverType))
            .ExecuteUpdateAsync(setters => setters.SetProperty(j => j.RatedManually, ratedManually));
    }

    /// <inheritdoc cref="IJobCommandRepository.SetManualMilesAsync" />
    public async Task SetManualMilesAsync(int jobId, decimal? miles, string reason)
    {
        var isManual = miles.HasValue;
        var strategy = Context.Database.CreateExecutionStrategy();

        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await Context.Database.BeginTransactionAsync();

            var live = await Context.TucJobs
                .Where(j => j.UcjbId == jobId)
                .Select(j => new { j.TotalDistance, j.TotalDistanceIsManual, j.ParentId })
                .FirstOrDefaultAsync();

            var archived = live is null
                ? await Context.TucJobArchives
                    .Where(j => j.UcjbId == jobId)
                    .Select(j => new { j.TotalDistance, j.TotalDistanceIsManual, j.ParentId })
                    .FirstOrDefaultAsync()
                : null;

            var current = live ?? archived ?? throw new InvalidOperationException($"Job {jobId} not found");

            if (current.ParentId != null && current.ParentId != jobId)
            {
                throw new InvalidOperationException("Miles on a split leg come from the split and can't be set here");
            }

            // The route key is cleared either way: while manual it is unused, and on revert it forces the next
            // re-rate to measure the route again.
            if (live is not null)
            {
                await Context.TucJobs
                    .Where(j => j.UcjbId == jobId)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(j => j.TotalDistance, miles)
                        .SetProperty(j => j.TotalDistanceIsManual, isManual)
                        .SetProperty(j => j.TotalDistanceRouteKey, (string?)null)
                        .SetProperty(j => j.OutsidePerimeterDistance, (decimal?)null));
            }
            else
            {
                await Context.TucJobArchives
                    .Where(j => j.UcjbId == jobId)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(j => j.TotalDistance, j => miles ?? j.TotalDistance)
                        .SetProperty(j => j.TotalDistanceIsManual, isManual)
                        .SetProperty(j => j.TotalDistanceRouteKey, (string?)null)
                        .SetProperty(j => j.OutsidePerimeterDistance, (decimal?)null));
            }

            var oldValue = FormatMilesJourneyValue(current.TotalDistance, current.TotalDistanceIsManual);
            var newValue = isManual
                ? FormatMilesJourneyValue(miles, true)
                : "Calculated";
            StagePricingJourneyRow(jobId, live is null, "PricingMiles", oldValue, newValue, reason);

            await Context.SaveChangesAsync();
            await transaction.CommitAsync();
        });
    }

    /// <inheritdoc cref="IJobCommandRepository.SetStopMilesAsync" />
    public async Task<int> SetStopMilesAsync(int stopJobId, decimal? miles, bool forDriverPay, string reason)
    {
        var strategy = Context.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await Context.Database.BeginTransactionAsync();

            var stop = await Context.TucJobs
                .Where(j => j.UcjbId == stopJobId && j.JobRelationshipTypeId == LinkedStopType)
                .Select(j => new { j.TotalDistance, j.TotalDistanceIsManual, j.DriverPayDistance, j.ParentId })
                .FirstOrDefaultAsync();

            if (stop?.ParentId is not { } parentId)
            {
                throw new InvalidOperationException($"Job {stopJobId} is not a live linked stop");
            }

            string fieldName;
            string oldValue;
            string newValue;
            if (forDriverPay)
            {
                await Context.TucJobs
                    .Where(j => j.UcjbId == stopJobId)
                    .ExecuteUpdateAsync(s => s.SetProperty(j => j.DriverPayDistance, miles));
                fieldName = "StopDriverPayMiles";
                oldValue = stop.DriverPayDistance.HasValue ? FormatMilesJourneyValue(stop.DriverPayDistance, true) : "Same as billed";
                newValue = miles.HasValue ? FormatMilesJourneyValue(miles, true) : "Same as billed";
            }
            else
            {
                var isManual = miles.HasValue;
                await Context.TucJobs
                    .Where(j => j.UcjbId == stopJobId)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(j => j.TotalDistance, j => miles ?? j.TotalDistance)
                        .SetProperty(j => j.TotalDistanceIsManual, isManual)
                        .SetProperty(j => j.TotalDistanceRouteKey, (string?)null)
                        .SetProperty(j => j.OutsidePerimeterDistance, (decimal?)null));
                fieldName = "StopMiles";
                oldValue = FormatMilesJourneyValue(stop.TotalDistance, stop.TotalDistanceIsManual);
                newValue = isManual ? FormatMilesJourneyValue(miles, true) : "Calculated";
            }

            StagePricingJourneyRow(stopJobId, false, fieldName, oldValue, newValue, reason);

            await Context.SaveChangesAsync();
            await transaction.CommitAsync();
            return parentId;
        });
    }

    private void StagePricingJourneyRow(int jobId, bool archived, string fieldName, string oldValue, string newValue,
        string reason) =>
        PricingJourney.Stage(Context, _infoService.GetStaffIdOrNull(), jobId, archived, fieldName, oldValue, newValue, reason);

    private static string FormatAmountJourneyValue(decimal? amount) =>
        (amount ?? 0m).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    private static string FormatMilesJourneyValue(decimal? miles, bool isManual) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{(miles ?? 0m):0.##} ({(isManual ? "manual" : "calculated")})");

    /// <summary>
    /// Updates the rate amount for an NZ urgent job in the appropriate table based on job type.
    /// </summary>
    public async Task UpdateUrgentJobRateAsync(int jobId, decimal rate, JobType jobType, string pricingBreakdown = null)
    {
        try
        {
            var isRatedManually = jobType switch
            {
                JobType.Active => await Context.TucJobs.Where(j => j.UcjbId == jobId)
                    .Select(j => j.RatedManually).FirstOrDefaultAsync(),
                JobType.Recurring => await Context.TucJobBookings.Where(j => j.UcbkId == jobId)
                    .Select(j => j.RatedManually).FirstOrDefaultAsync(),
                JobType.Archived => await Context.TucJobArchives.Where(j => j.UcjbId == jobId)
                    .Select(j => j.RatedManually).FirstOrDefaultAsync(),
                _ => false
            };

            if (isRatedManually)
            {
                Log.Information("Job {JobId} is manually rated. Skipping automatic rate update", jobId);
                return;
            }

            var previousRate = jobType switch
            {
                JobType.Active => await Context.TucJobs.Where(j => j.UcjbId == jobId)
                    .Select(j => j.UcjbAmount).FirstOrDefaultAsync(),
                JobType.Recurring => await Context.TucJobBookings.Where(j => j.UcbkId == jobId)
                    .Select(j => j.UcbkAmount).FirstOrDefaultAsync(),
                JobType.Archived => await Context.TucJobArchives.Where(j => j.UcjbId == jobId)
                    .Select(j => j.UcjbAmount).FirstOrDefaultAsync(),
                _ => null
            };

            if (previousRate == rate)
            {
                Log.Information("Price is unchanged. Not updating job {JobId}", jobId);
                return;
            }

            var rowsUpdated = jobType switch
            {
                JobType.Active => await Context.TucJobs.Where(j => j.UcjbId == jobId)
                    .ExecuteUpdateAsync(setter => setter.SetProperty(x => x.UcjbAmount, rate)),
                JobType.Recurring => await Context.TucJobBookings.Where(j => j.UcbkId == jobId)
                    .ExecuteUpdateAsync(setter => setter.SetProperty(x => x.UcbkAmount, rate)),
                JobType.Archived => await Context.TucJobArchives.Where(j => j.UcjbId == jobId)
                    .ExecuteUpdateAsync(setter => setter.SetProperty(x => x.UcjbAmount, rate)),
                _ => 0
            };

            if (rowsUpdated == 0)
            {
                throw new KeyNotFoundException($"Job with ID {jobId} not found");
            }

            if (!string.IsNullOrEmpty(pricingBreakdown))
            {
                var effectiveJobId = await Context.GetEffectiveJobIdAsync(jobId);
                var isPrebook = jobType == JobType.Recurring;

                // Read existing breakdown rows so we can carry over ChildJobId associations.
                // The SP overwrites all rows, so without this a split job's per-leg ChildJobIds
                // would be lost (e.g. Pickup/LH1/LH2/Delivery each linked to their child job).
                var existingChildJobIds = await Context.PricingBreakdowns
                    .Where(pb => pb.JobId == effectiveJobId && pb.ChildJobId != null)
                    .Select(pb => new { pb.ChargeName, pb.ChildJobId })
                    .ToListAsync();

                var breakdown = pricingBreakdown;
                if (existingChildJobIds.Count > 0)
                {
                    var jobSpeed = jobType switch
                    {
                        JobType.Active    => await Context.TucJobs.Where(j => j.UcjbId == jobId).Select(j => j.UcjbSpeed).FirstOrDefaultAsync(),
                        JobType.Recurring => await Context.TucJobBookings.Where(j => j.UcbkId == jobId).Select(j => j.UcbkSpeed).FirstOrDefaultAsync(),
                        JobType.Archived  => await Context.TucJobArchives.Where(j => j.UcjbId == jobId).Select(j => j.UcjbSpeed).FirstOrDefaultAsync(),
                        _ => null
                    };

                    var isFlightGrouping = false;
                    if (jobSpeed.HasValue)
                    {
                        var groupingName = await Context.TucJobTypes
                            .Where(jt => jt.UcjtId == jobSpeed.Value)
                            .Select(jt => jt.Grouping.GroupingName)
                            .FirstOrDefaultAsync();
                        isFlightGrouping = groupingName?.Contains("Flight", StringComparison.OrdinalIgnoreCase) == true;
                    }

                    var lines = breakdown.Split('\r', StringSplitOptions.RemoveEmptyEntries);
                    IEnumerable<string> modifiedLines;

                    if (isFlightGrouping && lines.Length == existingChildJobIds.Count)
                    {
                        // Flight speed changes cause charge names to change completely
                        // (e.g. "Domestic Flight" → "Nationwide Flight Priority"), so match by position.
                        var orderedChildJobIds = existingChildJobIds
                            .Select(pb => pb.ChildJobId!.Value)
                            .ToList();

                        modifiedLines = lines.Select((line, i) =>
                        {
                            var childJobId = orderedChildJobIds[i];
                            return line.Count(c => c == '~') switch
                            {
                                0 => $"{line}~0~{childJobId}",
                                1 => $"{line}~{childJobId}",
                                _ => line
                            };
                        });
                    }
                    else
                    {
                        var childJobLookup = existingChildJobIds
                            .GroupBy(pb => pb.ChargeName.Trim())
                            .ToDictionary(g => g.Key, g => g.First().ChildJobId!.Value);

                        modifiedLines = lines.Select(line =>
                        {
                            // API format is "ChargeName=Amount" — extract name before the '='
                            var chargeName = line.Contains('=') ? line[..line.IndexOf('=')].Trim() : line.Trim();
                            if (!childJobLookup.TryGetValue(chargeName, out var childJobId))
                            {
                                return line;
                            }

                            return line.Count(c => c == '~') switch
                            {
                                0 => $"{line}~0~{childJobId}",
                                1 => $"{line}~{childJobId}",
                                _ => line
                            };
                        });
                    }

                    breakdown = string.Join("\r", modifiedLines);
                }

                await Context.Procedures.DD_InsertPricingBreakdownAsync(
                    jobID: isPrebook ? null : effectiveJobId,
                    prebookJobID: isPrebook ? effectiveJobId : null,
                    pricingBreakdown: breakdown,
                    returnValue: new OutputParameter<int>()
                );
            }

            var noteText = previousRate.HasValue
                ? $"Rate updated to {rate} from {previousRate.Value}"
                : $"Rate updated to {rate}";
            await SaveNoteAsync(jobId, noteText, true, JobType.Recurring == jobType,
                NoteType.PricingUpdate);
        }
        catch (Exception e)
        {
            Log.Error(e, "{Message}",
                ErrorMessageStringFormatter.FormatForLogging(e, nameof(JobRepository),
                    nameof(UpdateUrgentJobRateAsync)));
            throw;
        }
    }

    /// <summary>
    /// Calculates a US tenant job rate without persisting it to the database.
    /// Used for rate preview functionality.
    /// </summary>
    public async Task<decimal> GetJobRateUsAsync(RateJobUsDto dto)
    {
        var (rate, description, _) = await CallRatingProcedureAsync(dto);

        Log.Information("Calculated price: {Rate}. Pricing breakdown: {DescriptionValue}",
            rate ?? 0,
            description);

        return rate ?? 0;
    }

    /// <summary>
    /// Calls the rating stored procedure with the given parameters and returns the rate and description.
    /// </summary>
    private async Task<(decimal? rate, string description, decimal? outsideDistance)> CallRatingProcedureAsync(RateJobUsDto dto)
    {
        var outsideDistance = new OutputParameter<decimal?>();
        var rate = new OutputParameter<decimal?>();
        var description = new OutputParameter<string>();
        var returnValue = new OutputParameter<int>();

        bool isFromAirport, isToAirport;
        if (dto.PrecomputedIsFromAddressAirport.HasValue && dto.PrecomputedIsToAddressAirport.HasValue)
        {
            isFromAirport = dto.PrecomputedIsFromAddressAirport.Value;
            isToAirport = dto.PrecomputedIsToAddressAirport.Value;
        }
        else
        {
            // Run sequentially — both are tiny PK lookups and DbContext is not thread-safe
            isFromAirport = await Context.DoesAddressMatchAirportAsync(dto.JobId, true);
            isToAirport = await Context.DoesAddressMatchAirportAsync(dto.JobId, false);
        }

        var cubicList = await GetCubicListAsync(dto.JobId);

        await Context.Procedures.DD_stpJob_Rate_DescribedAsync(
            clientID: dto.ClientId,
            speedID: dto.Speed,
            fromZipCode: int.TryParse(dto.FromZip, out var fromZip) ? fromZip : null,
            fromState: null,
            fromLat: dto.FromLat,
            fromLong: dto.FromLong,
            toZipCode: int.TryParse(dto.ToZip, out var toZip) ? toZip : null,
            toState: null,
            toLat: dto.ToLat,
            toLong: dto.ToLong,
            totalDistance: dto.TotalMiles,
            fromMiles: dto.FromMiles,
            toMiles: dto.ToMiles,
            totalWeight: dto.Weight,
            quantity: dto.Quantity,
            cubic: dto.Cubic,
            totalPallets: dto.TotalPallets,
            extraStopOffs: dto.ExtraStopOffs,
            booked: dto.Booked,
            vehicleSizeID: dto.Size,
            dangerousGoods: dto.DangerousGoods,
            dryIceWeight: dto.DryIceWeight,
            pickupWaitTime: dto.PickupWaitTime,
            deliveryWaitTime: dto.DeliveryWaitTime,
            fromAgentId: dto.FromAgentId,
            fromAirportId: dto.FromAirportId,
            toAgentId: dto.ToAgentId,
            toAirportId: dto.ToAirportId,
            isFromAddressAirport: isFromAirport,
            isToAddressAirport: isToAirport,
            dimensionsType: dto.CalculateDimsOncePerJob ? 2 : 0,
            cubicList: cubicList,
            description: description,
            rate: rate,
            outsideDistanceIn: dto.StoredOutsideDistance,
            outsideDistance: outsideDistance,
            returnValue: returnValue
        );

        return (rate.Value, description.Value, outsideDistance.Value);
    }
}
