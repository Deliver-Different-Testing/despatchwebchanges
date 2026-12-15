namespace DespatchWeb.Helpers;

/// <summary>
/// Grouping ids are seeded per tenant (Crisis uses 1 Ground / 2 Flight / 3 Agent, Urgent NZ numbers
/// the same table differently), so a speed is recognised by its grouping name, never its id.
/// </summary>
public static class SpeedGroupingNames
{
    public const string Flight = "Flight";

    /// <summary>Urgent NZ seeds its flight grouping (id 5) under this name.</summary>
    public const string NationwideFlight = "Nationwide Flight";

    public const string Agent = "Agent";

    /// <summary>Urgent NZ seeds its agent grouping (id 6) under this name.</summary>
    public const string NationwideAgent = "Nationwide Agent";
}
