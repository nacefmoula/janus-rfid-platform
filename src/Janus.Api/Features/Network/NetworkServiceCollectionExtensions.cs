using Janus.Api.Configuration;

namespace Janus.Api.Features.Network;

/// <summary>Services du référentiel du réseau (lot 7.1a).</summary>
public static class NetworkServiceCollectionExtensions
{
    /// <summary>
    /// Ajoute l'horloge de la journée de service de la société (<c>ServiceDay:*</c>), qui fixe « aujourd'hui » pour les
    /// règles de modification du référentiel. L'heure de fin reste une variable d'environnement jusqu'au lot 7.4.
    /// </summary>
    public static IServiceCollection AddJanusNetwork(this IServiceCollection services)
    {
        services.AddSingleton(sp => ServiceDayConfiguration.Read(sp.GetRequiredService<IConfiguration>()));
        return services;
    }
}
