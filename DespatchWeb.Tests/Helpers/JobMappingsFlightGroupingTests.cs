using DespatchWeb.EntityClasses;
using DespatchWeb.Enums;
using DespatchWeb.Helpers;

namespace DespatchWeb.Tests.Helpers;

public class JobMappingsFlightGroupingTests
{
    // Crisis is an AU tenant seeded with US grouping numbering: 1 Ground, 2 Flight, 3 Agent.
    // Urgent NZ numbers the same table differently: 2 = P2P Truck Auckland, 5 = Flight.
    private static TucJobType Speed(int groupingId, string groupingName) => new()
    {
        GroupingId = groupingId,
        UcjtName = "Speed",
        Grouping = new TucJobTypeGrouping { GroupingId = groupingId, GroupingName = groupingName }
    };

    public static TheoryData<int, string, bool> FlightCases => new()
    {
        { 2, "Flight", true },              // Crisis Domestic Flight
        { 5, "Nationwide Flight", true },   // Urgent NZ Flight
        { 2, "P2P Truck Auckland", false }, // Urgent NZ id 2 must not look like a flight
        { 3, "Agent", false }
    };

    private static TucJob LiveJob(TucJobType speed) => new()
    {
        UcjbId = 1,
        UcjbNumber = "JOB-1",
        UcjbDate = new DateTime(2024, 1, 15),
        UcjbTime = new DateTime(2024, 1, 15, 10, 0, 0),
        UcjbSpeedNavigation = speed,
        PricingBreakdownJobs = new List<PricingBreakdown>(),
        TucJobItemJobs = new List<TucJobItem>(),
        TucJobItemChildJobs = new List<TucJobItem>(),
        TucJobNationwides = new List<TucJobNationwide>(),
        TucJobChangeRequests = new List<TucJobChangeRequest>()
    };

    [Theory]
    [MemberData(nameof(FlightCases))]
    public void JobMappingCore_DecidesFlightByGroupingName_NotId(int groupingId, string name, bool expectedFlight)
    {
        var result = JobMappings.JobMappingCore(isUsCustomer: false).Compile()(LiveJob(Speed(groupingId, name)));

        Assert.Equal(expectedFlight, result.IsFlightJob);
        Assert.Equal(!expectedFlight, result.IsAgentJob);
    }

    [Theory]
    [MemberData(nameof(FlightCases))]
    public void JobRecurringMapping_DecidesFlightByGroupingName_NotId(int groupingId, string name, bool expectedFlight)
    {
        var booking = new TucJobBooking { UcbkId = 1, UcbkSpeedNavigation = Speed(groupingId, name) };

        var result = JobMappings.JobRecurringMapping(isUsCustomer: false).Compile()(booking);

        Assert.Equal(expectedFlight, result.IsFlightJob);
        Assert.Equal(!expectedFlight, result.IsAgentJob);
    }

    [Theory]
    [MemberData(nameof(FlightCases))]
    public void JobDispatchMapping_DecidesFlightByGroupingName_NotId(int groupingId, string name, bool expectedFlight)
    {
        var result = JobMappings.JobDispatchMapping(isUsCustomer: false).Compile()(LiveJob(Speed(groupingId, name)));

        Assert.Equal(expectedFlight, result.IsFlightJob);
    }

    [Theory]
    [MemberData(nameof(FlightCases))]
    public void PodSearchMapping_DecidesFlightByGroupingName_NotId(int groupingId, string name, bool expectedFlight)
    {
        var result = JobMappings.PodSearchMapping(isUsCustomer: false).Compile()(LiveJob(Speed(groupingId, name)));

        Assert.Equal(expectedFlight, result.IsFlightJob);
    }

    [Theory]
    [MemberData(nameof(FlightCases))]
    public void PodSearchArchivedMapping_DecidesFlightByGroupingName_NotId(int groupingId, string name, bool expectedFlight)
    {
        var archived = new TucJobArchive
        {
            UcjbId = 1,
            UcjbNumber = "ARCH-1",
            UcjbDate = new DateTime(2024, 1, 15),
            UcjbTime = new DateTime(2024, 1, 15, 10, 0, 0),
            SpeedNavigation = Speed(groupingId, name)
        };

        var result = JobMappings.PodSearchArchivedMapping(isUsCustomer: false).Compile()(archived);

        Assert.Equal(expectedFlight, result.IsFlightJob);
    }

    [Theory]
    [MemberData(nameof(FlightCases))]
    public void JobArchiveMapping_DecidesFlightByGroupingName_NotId(int groupingId, string name, bool expectedFlight)
    {
        var archived = new TucJobArchive
        {
            UcjbId = 1,
            UcjbNumber = "ARCH-1",
            UcjbDate = new DateTime(2024, 1, 15),
            UcjbTime = new DateTime(2024, 1, 15, 10, 0, 0),
            SpeedNavigation = Speed(groupingId, name),
            PricingBreakdowns = new List<PricingBreakdownArchive>(),
            TucJobItemsArchives = new List<TucJobItemsArchive>()
        };

        var result = JobMappings.JobArchiveMapping.Compile()(archived);

        Assert.Equal(expectedFlight, result.IsFlightJob);
    }

    public static TheoryData<byte?, string, bool, bool> RoleCases => new()
    {
        { (byte)NationwideLegRole.Flight, "Agent", true, false },     // role wins over a non-flight speed
        { (byte)NationwideLegRole.Pickup, "Flight", false, true },    // role wins over a flight-named speed
        { (byte)NationwideLegRole.Delivery, "Flight", false, true },
        { null, "Flight", true, false },                              // no role: name fallback
        { null, "Agent", false, true }
    };

    [Theory]
    [MemberData(nameof(RoleCases))]
    public void JobMappingCore_LegRoleDecidesFlightAndAgent_FallingBackToGroupingName(
        byte? role, string groupingName, bool expectedFlight, bool expectedAgent)
    {
        var job = LiveJob(Speed(2, groupingName));
        job.NationwideLegRole = role;

        var result = JobMappings.JobMappingCore(isUsCustomer: false).Compile()(job);

        Assert.Equal(expectedFlight, result.IsFlightJob);
        Assert.Equal(expectedAgent, result.IsAgentJob);
    }

    [Theory]
    [MemberData(nameof(RoleCases))]
    public void JobRecurringMapping_LegRoleDecidesFlightAndAgent_FallingBackToGroupingName(
        byte? role, string groupingName, bool expectedFlight, bool expectedAgent)
    {
        var booking = new TucJobBooking { UcbkId = 1, UcbkSpeedNavigation = Speed(2, groupingName), NationwideLegRole = role };

        var result = JobMappings.JobRecurringMapping(isUsCustomer: false).Compile()(booking);

        Assert.Equal(expectedFlight, result.IsFlightJob);
        Assert.Equal(expectedAgent, result.IsAgentJob);
    }

    [Theory]
    [MemberData(nameof(RoleCases))]
    public void JobDispatchMapping_LegRoleDecidesFlight_FallingBackToGroupingName(
        byte? role, string groupingName, bool expectedFlight, bool _)
    {
        var job = LiveJob(Speed(2, groupingName));
        job.NationwideLegRole = role;

        Assert.Equal(expectedFlight, JobMappings.JobDispatchMapping(isUsCustomer: false).Compile()(job).IsFlightJob);
        Assert.Equal(expectedFlight, JobMappings.PodSearchMapping(isUsCustomer: false).Compile()(job).IsFlightJob);
    }

    [Theory]
    [MemberData(nameof(RoleCases))]
    public void ArchiveMappings_LegRoleDecidesFlight_FallingBackToGroupingName(
        byte? role, string groupingName, bool expectedFlight, bool _)
    {
        var archived = new TucJobArchive
        {
            UcjbId = 1,
            UcjbNumber = "ARCH-1",
            UcjbDate = new DateTime(2024, 1, 15),
            UcjbTime = new DateTime(2024, 1, 15, 10, 0, 0),
            SpeedNavigation = Speed(2, groupingName),
            NationwideLegRole = role,
            PricingBreakdowns = new List<PricingBreakdownArchive>(),
            TucJobItemsArchives = new List<TucJobItemsArchive>()
        };

        Assert.Equal(expectedFlight, JobMappings.JobArchiveMapping.Compile()(archived).IsFlightJob);
        Assert.Equal(expectedFlight, JobMappings.PodSearchArchivedMapping(isUsCustomer: false).Compile()(archived).IsFlightJob);
    }
}
