namespace DespatchWeb.Models;

public class AgentViewModel
{
    public int AgentId { get; init; }
    public string AgentName { get; init; }
    public decimal AgentRate { get; init; }
    public string AgentRanking { get; init; }
    public string AgentNotes { get; init; }
    public string AgentPhone { get; init; }
    public string AgentEmail { get; init; }
    public AgentComplianceBadge Badge { get; init; }
}
