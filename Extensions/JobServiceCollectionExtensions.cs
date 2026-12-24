using DespatchWeb.Interfaces;
using DespatchWeb.Services;

namespace DespatchWeb.Extensions;

public static class JobServiceCollectionExtensions
{
    public static IServiceCollection AddJobServices(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<ICreateJobService, CreateJobService>();
        services.AddScoped<ISplitJobService, SplitJobService>();
        services.AddScoped<ISplitPricingPreviewService, SplitPricingPreviewService>();
        services.AddScoped<IPricingBreakdownAllocationService, PricingBreakdownAllocationService>();
        services.AddScoped<IAddStopJobService, AddStopJobService>();
        services.AddScoped<IReturnJobService, ReturnJobService>();
        services.AddScoped<ILinkedStopMilesService, LinkedStopMilesService>();
        services.AddScoped<IDispatchJobService, DispatchJobService>();
        services.AddScoped<IDeliveryJourneyService, DeliveryJourneyService>();
        services.AddScoped<DespatchWeb.Services.AgentCost.ILineCostStore, DespatchWeb.Services.AgentCost.SqlLineCostStore>();
        services.AddScoped<DespatchWeb.Services.AgentCost.IAgreedAgentCostRecorder, DespatchWeb.Services.AgentCost.AgreedAgentCostRecorder>();
        services.AddScoped<IAddAgentRecoveryJobService, AddAgentRecoveryJobService>();
        services.AddScoped<IClearListEnvelopeService, ClearListEnvelopeService>();
        services.AddScoped<IClientAccessValidatorService, ClientAccessValidatorService>();
        services.AddScoped<ISendToPartnerService, SendToPartnerService>();
        services.AddScoped<IJobChangePolicyService, JobChangePolicyService>();
        services.AddScoped<IJobChangeRequestService, JobChangeRequestService>();
        services.AddScoped<IQuoteService, QuoteService>();
        services.Configure<DespatchWeb.Services.Quotes.BookingApiOptions>(configuration.GetSection(DespatchWeb.Services.Quotes.BookingApiOptions.SectionName));
        services.AddHttpClient<DespatchWeb.Services.Quotes.IBookingQuoteClient, DespatchWeb.Services.Quotes.BookingQuoteClient>();
        services.AddScoped<IPartnerJobLinkService, PartnerJobLinkService>();
        services.AddScoped<IJobChangeRequestPartnerClient, JobChangeRequestPartnerClient>();
        services.AddScoped<IPartnerJobGate, PartnerJobGate>();
        services.AddScoped<IArrivalWaitRerateService, ArrivalWaitRerateService>();
        services.AddScoped<ISuburbResolver, SuburbResolver>();

        return services;
    }
}
