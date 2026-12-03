namespace DespatchWeb.Constants;

/// <summary>
/// Values of <c>tucAgents.AgentKind</c> (NOT NULL, default 'Agent'; CHECK in 'Agent', 'ClientDriver').
/// A ClientDriver agent is the one agent row behind a Client Driver account (ClientType 7): its couriers are the
/// customer's own drivers and never take tenant work.
/// </summary>
public static class AgentKinds
{
    public const string Agent = "Agent";
    public const string ClientDriver = "ClientDriver";
}
