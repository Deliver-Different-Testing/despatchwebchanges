using DespatchWeb.EntityClasses;
using DespatchWeb.Enums;
using DespatchWeb.Interfaces;
using DespatchWeb.Models;
using Microsoft.EntityFrameworkCore;
using NSubstitute;

namespace DespatchWeb.Tests.Helpers;

/// <summary>Scope, context and seed-row helpers shared by the network partner scope tests.</summary>
internal static class NetworkPartnerScopeTestHelpers
{
    internal const int NpAgentId = 77;

    internal static ScopeContext NpScope() =>
        new(ClientTypeId: (int)ClientType.NetworkPartner, ClientId: null, NpAgentId: NpAgentId);

    internal static ScopeContext TenantScope() =>
        new(ClientTypeId: (int)ClientType.Tenant, ClientId: null, NpAgentId: null);

    internal static DespatchContext CreateContextFor(this SqliteTestDatabase db, ScopeContext scope)
    {
        var provider = Substitute.For<IScopeProvider>();
        provider.Scope.Returns(scope);
        return new DespatchContext(db.Options, provider);
    }

    internal static IDbContextFactory<DespatchContext> ScopedFactory(this SqliteTestDatabase db, ScopeContext scope)
    {
        var factory = Substitute.For<IDbContextFactory<DespatchContext>>();
        factory.CreateDbContext().Returns(_ => db.CreateContextFor(scope));
        factory.CreateDbContextAsync(Arg.Any<CancellationToken>()).Returns(_ => db.CreateContextFor(scope));
        return factory;
    }

    internal static TucCourier Courier(int id, int agentId) => new()
    {
        UccrId = id, Code = $"C{id}", UccrName = $"N{id}", UccrSurname = "S", UccrEmail = "c@t.com", UccrMobile = "1",
        Created = TestDates.Now, CreatedBy = "T", LastModified = TestDates.Now, LastModifiedBy = "T",
        NpAgentId = agentId
    };
}