namespace DespatchWeb.Services.IntegrationManager;

/// <summary>Integration Manager can't be called because its URL or an access token isn't available.</summary>
public sealed class IntegrationManagerUnavailableException(string message) : InvalidOperationException(message);
