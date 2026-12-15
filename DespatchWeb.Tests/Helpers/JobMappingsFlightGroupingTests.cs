using DespatchWeb.EntityClasses;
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
        var result = JobMappings.JobMappingCore().Compile()(LiveJob(Speed(groupingId, name)));

        Assert.Equal(expectedFlight, result.IsFlightJob);
        Assert.Equal(!expectedFlight, result.IsAgentJob);
    }

    [Theory]
    [MemberData(nameof(FlightCases))]
    public void JobRecurringMapping_DecidesFlightByGroupingName_NotId(int groupingId, string name, bool expectedFlight)
    {
        var booking = new TucJobBooking { UcbkId = 1, UcbkSpeedNavigation = Speed(groupingId, name) };

        var result = JobMappings.JobRecurringMapping().Compile()(booking);

        Assert.Equal(expectedFlight, result.IsFlightJob);
        Assert.Equal(!expectedFlight, result.IsAgentJob);
    }

    [Theory]
    [MemberData(nameof(FlightCases))]
    public void JobDispatchMapping_DecidesFlightByGroupingName_NotId(int groupingId, string name, bool expectedFlight)
    {
        var result = JobMappings.JobDispatchMapping().Compile()(LiveJob(Speed(groupingId, name)));

        Assert.Equal(expectedFlight, result.IsFlightJob);
    }

    [Theory]
    [MemberData(nameof(FlightCases))]
    public void PodSearchMapping_DecidesFlightByGroupingName_NotId(int groupingId, string name, bool expectedFlight)
    {
        var result = JobMappings.PodSearchMapping().Compile()(LiveJob(Speed(groupingId, name)));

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

        var result = JobMappings.PodSearchArchivedMapping().Compile()(archived);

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

    public static TheoryData<int, string, bool> AgentCases => new()
    {
        { 3, "Agent", true },                    // Crisis (US numbering)
        { 6, "Nationwide Agent", true },         // Urgent NZ
        { 3, "P2P Regional", false },            // Urgent NZ id 3 is not an agent grouping
        { 2, "Flight", false }
    };

    [Theory]
    [MemberData(nameof(AgentCases))]
    public void AgentMappings_DecideAgentByGroupingName_NotId(int groupingId, string name, bool expectedAgent)
    {
        var job = LiveJob(Speed(groupingId, name));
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

        Assert.Equal(expectedAgent, JobMappings.PodSearchMapping().Compile()(job).IsAgentJob);
        Assert.Equal(expectedAgent, JobMappings.PodSearchArchivedMapping().Compile()(archived).IsAgentJob);
        Assert.Equal(expectedAgent, JobMappings.JobArchiveMapping.Compile()(archived).IsAgentJob);
    }
}
