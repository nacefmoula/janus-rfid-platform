using Janus.Api.Features.Accounting;
using Janus.Api.Features.Accounts;
using Janus.Api.Features.Cards;
using Janus.Api.Features.Catalog;
using Janus.Api.Features.Dashboard;
using Janus.Api.Features.EdgeSync;
using Janus.Api.Features.Field;
using Janus.Api.Features.Health;
using Janus.Api.Features.Holders;
using Janus.Api.Features.Journal;
using Janus.Api.Features.Network;
using Janus.Api.Features.OnlineSales;
using Janus.Api.Features.OnlineSales.Payments;
using Janus.Api.Features.Organizations;
using Janus.Api.Features.Passages;
using Janus.Api.Features.Passes;
using Janus.Api.Features.Sales;
using Janus.Api.Features.Simulator;
using Janus.Api.Features.Terminals;
using Janus.Api.Features.Tills;
using Janus.Api.Features.Travellers;
using Janus.Api.Features.Wallet;

namespace Janus.Api.Features;

/// <summary>Point d'entrée unique d'enregistrement des routes métier.</summary>
public static class EndpointRouteBuilderExtensions
{
    /// <summary>Enregistre toutes les fonctionnalités (une classe d'endpoints par dossier Features/*).</summary>
    public static IEndpointRouteBuilder MapJanusEndpoints(this IEndpointRouteBuilder endpoints, IHostEnvironment environment, IConfiguration configuration)
    {
        endpoints.MapHealthEndpoints(environment, configuration);
        endpoints.MapSessionEndpoints();
        endpoints.MapMobileSessionEndpoints();
        endpoints.MapAccountEndpoints();
        endpoints.MapDemoAccountEndpoints(environment);
        endpoints.MapCardsEndpoints();
        endpoints.MapCardLossEndpoints();
        endpoints.MapSimulatorEndpoints();
        endpoints.MapCounterSimulatorEndpoints(environment, configuration);
        endpoints.MapTerminalSimulatorEndpoints(environment, configuration);
        endpoints.MapPassSimulatorEndpoints(environment, configuration);
        endpoints.MapSimulatedCardEndpoints(environment, configuration);
        endpoints.MapDashboardEndpoints();
        endpoints.MapWalletEndpoints();
        endpoints.MapOrganizationEndpoints();
        endpoints.MapTerminalEndpoints();
        endpoints.MapEquipmentCredentialEndpoints();
        endpoints.MapEquipmentListsEndpoints();
        endpoints.MapEdgeBatchEndpoints();
        endpoints.MapEdgeAnomalyEndpoints();
        endpoints.MapPassPassageEndpoints();
        endpoints.MapPassageEndpoints();
        endpoints.MapNetworkEndpoints();
        endpoints.MapHolidayEndpoints();
        endpoints.MapArabicNameEndpoints();
        endpoints.MapProfileEndpoints();
        endpoints.MapProductEndpoints();
        endpoints.MapPriceGridEndpoints();
        endpoints.MapHolderEndpoints();
        endpoints.MapSaleBatchEndpoints();
        endpoints.MapCounterCatalogEndpoints();
        endpoints.MapCounterReplacementPlanEndpoints();
        endpoints.MapCounterCardCheckEndpoints();
        endpoints.MapSaleEndpoints();
        endpoints.MapInspectionEndpoints();
        endpoints.MapFieldEndpoints();
        endpoints.MapPlatformEndpoints();
        endpoints.MapTravellerEndpoints();
        endpoints.MapTravellerAccessEndpoints();
        endpoints.MapJournalEndpoints();
        endpoints.MapTillEndpoints();
        endpoints.MapCounterPassSaleEndpoints();
        endpoints.MapAccountingMonthEndpoints();
        endpoints.MapTillReviewEndpoints();
        endpoints.MapBankEndpoints();
        endpoints.MapAccountingSettingsEndpoints();
        endpoints.MapJournalVerificationEndpoints();
        endpoints.MapSignUpEndpoints();
        endpoints.MapTravellerApplicationEndpoints();
        endpoints.MapApplicationReviewEndpoints();
        endpoints.MapCounterApplicationEndpoints();
        endpoints.MapPaymentEndpoints(environment);
        endpoints.MapTravellerPassEndpoints();
        endpoints.MapPassInspectionEndpoints();
        endpoints.MapPassAdministrationEndpoints();
        return endpoints;
    }
}
