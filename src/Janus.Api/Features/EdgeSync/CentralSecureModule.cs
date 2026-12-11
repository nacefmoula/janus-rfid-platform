using Janus.CardSecurity;

namespace Janus.Api.Features.EdgeSync;

/// <summary>
/// SAM central de la plateforme (ADR-009 §5) : vérifie le sceau de transaction v2 des passages remontés (ADR-010 §7.1).
/// Le code de la borne scellé est toujours celui du principal authentifié, jamais celui du JSON.
/// </summary>
public interface ICentralSecureModule
{
    /// <summary>Des clés de sceau sont configurées.</summary>
    bool IsAvailable { get; }

    /// <summary>Vérifie un sceau de transaction v2 ; faux si la version de clé est inconnue ou le sceau incorrect.</summary>
    bool VerifyTransactionSeal(string cardUid, SealedPassage passage, byte keyVersion, string transactionSeal);

    /// <summary>Vérifie le sceau d'une écriture au guichet (lot 7.2a) ; faux si la version de clé est inconnue ou le sceau incorrect.</summary>
    bool VerifyCardWriteSeal(string cardUid, SealedCardWrite write, byte keyVersion, string seal);
}

/// <summary>Modes de <c>CardSecurity:Mode</c>.</summary>
public static class CardSecurityModes
{
    /// <summary>Clés de test publiques (<see cref="SimulationKeySet.Test"/>) : Development uniquement.</summary>
    public const string Simulation = "Simulation";

    /// <summary>Lit le mode ; null si absent (aucune clé : la réception des lots répond 503).</summary>
    /// <exception cref="InvalidOperationException">Mode inconnu, ou clés de test hors Development.</exception>
    public static string? Read(IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);
        var mode = configuration["CardSecurity:Mode"];
        if (string.IsNullOrWhiteSpace(mode))
            return null;
        if (!string.Equals(mode, Simulation, StringComparison.Ordinal))
            throw new InvalidOperationException($"Configuration error: 'CardSecurity:Mode' must be empty or '{Simulation}'.");
        // Les clés de test sont dérivées de libellés publics : une carte scellée avec elles n'a aucune valeur en production.
        if (!environment.IsDevelopment())
            throw new InvalidOperationException("Configuration error: 'CardSecurity:Mode=Simulation' uses public test keys and is refused outside Development.");
        return mode;
    }
}

/// <summary>SAM central logiciel sur un jeu de clés de simulation.</summary>
public sealed class SoftwareCentralSecureModule(SimulationKeySet keys) : ICentralSecureModule
{
    private readonly SimulationKeySet _keys = keys ?? throw new ArgumentNullException(nameof(keys));

    /// <inheritdoc />
    public bool IsAvailable => true;

    /// <inheritdoc />
    public bool VerifyTransactionSeal(string cardUid, SealedPassage passage, byte keyVersion, string transactionSeal) =>
        keyVersion == _keys.KeyVersion && JanusCardSeals.VerifyTransactionSealV2(_keys.MacMasterKey(), cardUid, passage, transactionSeal);

    /// <inheritdoc />
    public bool VerifyCardWriteSeal(string cardUid, SealedCardWrite write, byte keyVersion, string seal) =>
        keyVersion == _keys.KeyVersion && JanusCardSeals.VerifyCardWriteSeal(_keys.MacMasterKey(), cardUid, write, seal);
}

/// <summary>Aucune clé configurée : aucun sceau n'est vérifiable.</summary>
public sealed class UnavailableCentralSecureModule : ICentralSecureModule
{
    /// <inheritdoc />
    public bool IsAvailable => false;

    /// <inheritdoc />
    public bool VerifyTransactionSeal(string cardUid, SealedPassage passage, byte keyVersion, string transactionSeal) => false;

    /// <inheritdoc />
    public bool VerifyCardWriteSeal(string cardUid, SealedCardWrite write, byte keyVersion, string seal) => false;
}
