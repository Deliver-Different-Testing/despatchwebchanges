using DespatchWeb.Services;

namespace DespatchWeb.Tests.Services;

public class JobChainExtrasServiceTests
{
    private static readonly IReadOnlyList<JobChainExtrasService.ToteRow> NoTotes = [];
    private static readonly IReadOnlyList<JobChainExtrasService.AutomationRow> NoRuns = [];
    private static readonly IReadOnlyList<JobChainExtrasService.CountRow> NoCounts = [];

    [Fact]
    public void Combine_skips_legs_with_nothing_to_show()
    {
        var result = JobChainExtrasService.Combine([1, 2], NoTotes, NoRuns, NoCounts, NoCounts);

        Assert.Empty(result);
    }

    [Fact]
    public void Combine_counts_distinct_totes_and_every_active_item()
    {
        JobChainExtrasService.ToteRow[] totes =
        [
            new() { JobId = 2, ToteId = 10, Barcode = "T-B" },
            new() { JobId = 2, ToteId = 10, Barcode = "T-B" },
            new() { JobId = 2, ToteId = 11, Barcode = "T-A" },
        ];

        var leg = Assert.Single(JobChainExtrasService.Combine([1, 2], totes, NoRuns, NoCounts, NoCounts));

        Assert.Equal(2, leg.JobId);
        Assert.Equal(2, leg.Tote!.Totes);
        Assert.Equal(3, leg.Tote.Items);
        Assert.Equal(["T-A", "T-B"], leg.Tote.Labels);
    }

    [Fact]
    public void Combine_reports_automation_names_once_and_counts_failures()
    {
        JobChainExtrasService.AutomationRow[] runs =
        [
            new() { JobId = 3, RuleName = "Notify depot", Success = true },
            new() { JobId = 3, RuleName = "Notify depot", Success = false },
        ];
        JobChainExtrasService.CountRow[] steps = [new() { JobId = 3, Total = 4 }];
        JobChainExtrasService.CountRow[] sent = [new() { JobId = 3, Total = 2 }];

        var leg = Assert.Single(JobChainExtrasService.Combine([3], NoTotes, runs, steps, sent));

        Assert.Equal(["Notify depot"], leg.Automations);
        Assert.Equal(1, leg.AutomationFailures);
        Assert.Equal(4, leg.WorkflowStepsDone);
        Assert.Equal(2, leg.NotificationsSent);
        Assert.Null(leg.Tote);
    }
}
