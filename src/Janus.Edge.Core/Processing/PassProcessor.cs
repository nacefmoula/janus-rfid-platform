using Janus.Domain.EdgeSync;
using Janus.Domain.Passes;
using Janus.Domain.Subscriptions;
using Janus.Edge.Hardware;

namespace Janus.Edge.Processing;

/// <summary>Issue d'un code présenté à la borne.</summary>
/// <param name="Result">Réponse de la règle.</param>
/// <param name="Signal">Feu allumé.</param>
/// <param name="EquipmentFault">Le journal a refusé une lecture ou une écriture.</param>
public sealed record PassOutcome(PassInspectionResult? Result, PassengerSignal Signal, bool EquipmentFault);

/// <summary>
/// Traitement d'un titre numérique à la montée (ADR-022), sans réseau : règle du contrôleur, refus d'un second passage, journal, puis feu.
/// Sans journal, pas de feu vert : le même téléphone pourrait servir à tout le bus.
/// </summary>
public sealed class PassProcessor(IPassJournal journal, IPassengerSignal signal, TimeProvider timeProvider)
{
    private static readonly TimeSpan MaxListAge = SubscriptionRuleSettings.Default().MaxListAge;

    private (EquipmentLists Lists, PassInspectionMaterial Material)? _current;

    /// <summary>Traite un code lu.</summary>
    /// <param name="code">Texte lu.</param>
    /// <param name="boarding">Ligne et section du bus.</param>
    /// <param name="lists">Listes en service ; null si la borne n'en a pas.</param>
    public PassOutcome Process(string code, BoardingRequest boarding, EquipmentLists? lists)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(boarding);
        // Sans clé publique, tout titre passerait pour un faux : la borne dit qu'elle n'est pas prête.
        if (lists is not { PassKeys.Count: > 0 })
            return Answer(null, new PassengerSignal(false, EdgeSignalReasons.TerminalNotReady));
        if (!ReferenceEquals(_current?.Lists, lists))
            _current = (lists, lists.ToPassMaterial());

        var now = timeProvider.GetUtcNow();
        PassInspectionResult result;
        try
        {
            result = PassPassageRules.Decide(code, _current!.Value.Material, boarding.LineId, boarding.SectionId, now, journal.AcceptedBetween);
            journal.Append(new PassJournalEntry
            {
                EventId = Guid.CreateVersion7(now),
                OccurredAt = now,
                PassId = result.Ticket?.PassId,
                CredentialCode = result.Ticket?.CredentialCode,
                Accepted = result.Accepted,
                Reason = result.Reason,
                LineId = boarding.LineId,
                SectionId = boarding.SectionId,
                SectionSource = boarding.SectionSource,
                ListVersion = lists.Version,
                ListsStale = now - DateTimeOffset.FromUnixTimeSeconds(lists.IssuedAt) > MaxListAge
            });
        }
        catch (JournalUnavailableException)
        {
            return Answer(null, new PassengerSignal(false, EdgeSignalReasons.JournalUnavailable), equipmentFault: true);
        }
        return Answer(result, new PassengerSignal(result.Accepted, result.Reason) { CheckPhoto = result.Accepted && result.Ticket!.Kind == PassKinds.Paper });
    }

    private PassOutcome Answer(PassInspectionResult? result, PassengerSignal answer, bool equipmentFault = false)
    {
        signal.Show(answer);
        return new PassOutcome(result, answer, equipmentFault);
    }
}
