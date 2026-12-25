using Janus.Api.Configuration;
using Janus.Api.Infrastructure.Persistence;
using Janus.Domain.Holders;
using Janus.Domain.Network;
using Janus.Domain.Passes;
using Janus.Domain.Subscriptions;
using Microsoft.EntityFrameworkCore;

namespace Janus.Api.Features.Passes;

/// <summary>Titre signé, remis à un téléphone ou à une imprimante.</summary>
/// <param name="Ticket">Texte signé (<see cref="PassTicketFormat"/>).</param>
/// <param name="ExpiresAt">Fin de validité de ce support.</param>
/// <param name="KeyId">Clé du serveur qui l'a signé.</param>
public sealed record IssuedTicket(string Ticket, DateTimeOffset ExpiresAt, string KeyId);

/// <summary>Remise des supports d'un titre (ADR-017, décisions 4, 5 et 10). L'appelant tient la transaction et le verrou du titre.</summary>
public sealed class PassIssuer(JanusDbContext db, PassSigner signer, OnlineSalesSettings settings, ServiceDayClock clock)
{
    /// <summary>Titre verrouillé jusqu'à la fin de la transaction ; null s'il n'existe pas.</summary>
    public async Task<DigitalPass?> LockAsync(long passId, CancellationToken cancellationToken) =>
        (await db.DigitalPasses.FromSqlInterpolated($"SELECT * FROM \"DigitalPasses\" WHERE \"Id\" = {passId} FOR UPDATE").ToListAsync(cancellationToken)).SingleOrDefault();

    /// <summary>Remet le titre à un téléphone, ou prolonge celui qu'il a déjà. Null s'il y a eu trop de changements de téléphone.</summary>
    public async Task<IssuedTicket?> ToPhoneAsync(DigitalPass pass, string deviceKey, string actor, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pass);
        var phones = await db.PassCredentials.Where(c => c.PassId == pass.Id && c.Kind == PassKinds.Mobile).OrderBy(c => c.Id).ToListAsync(cancellationToken);
        var expiresAt = Earliest(now.AddHours(settings.PassHours), EndOf(pass));
        var current = phones.SingleOrDefault(c => c.RevokedAt is null);
        if (current is null || current.DeviceKey != deviceKey)
        {
            if (phones.Count > 0 && !PassCredentialRules.CanChangeDevice(phones.Select(c => c.IssuedAt), now))
                return null;
            if (current is not null)
            {
                current.RevokedAt = now;
                await db.SaveChangesAsync(cancellationToken);
            }
            current = Add(pass, PassKinds.Mobile, deviceKey, actor, now, expiresAt);
        }
        current.ExpiresAt = expiresAt;
        await db.SaveChangesAsync(cancellationToken);
        return await SignAsync(pass, current, cancellationToken);
    }

    /// <summary>Imprime le titre : la feuille précédente ne vaut plus rien.</summary>
    public async Task<IssuedTicket> ToPaperAsync(DigitalPass pass, string actor, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pass);
        await db.PassCredentials.Where(c => c.PassId == pass.Id && c.Kind == PassKinds.Paper && c.RevokedAt == null)
            .ExecuteUpdateAsync(c => c.SetProperty(x => x.RevokedAt, now), cancellationToken);
        var sheet = Add(pass, PassKinds.Paper, null, actor, now, EndOf(pass));
        await db.SaveChangesAsync(cancellationToken);
        return await SignAsync(pass, sheet, cancellationToken);
    }

    /// <summary>Ce qu'il faut à un contrôleur pour vérifier un titre, tel que c'était à l'instant <paramref name="at"/>.</summary>
    public async Task<PassInspectionMaterial> MaterialAsync(int organizationId, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var code = await db.Organizations.AsNoTracking().Where(o => o.Id == organizationId).Select(o => o.Code).SingleAsync(cancellationToken);
        // Un support retiré puis périmé est déjà refusé par sa date : la liste reste courte.
        var blocked = await db.PassCredentials.AsNoTracking().Where(c => c.OrganizationId == organizationId && c.RevokedAt != null && c.RevokedAt <= at && c.ExpiresAt > at)
            .OrderBy(c => c.Code).Select(c => c.Code).ToListAsync(cancellationToken);
        var holidays = HolidaySchedule.ToCalendar(await db.PublicHolidayEvents.AsNoTracking().Where(h => h.OrganizationId == organizationId).OrderBy(h => h.Id).ToListAsync(cancellationToken));
        return new PassInspectionMaterial(code, signer.PublicKeys, blocked.ToHashSet(StringComparer.Ordinal), holidays, clock);
    }

    private PassCredential Add(DigitalPass pass, string kind, string? deviceKey, string actor, DateTimeOffset now, DateTimeOffset expiresAt)
    {
        var credential = new PassCredential
        {
            OrganizationId = pass.OrganizationId, PassId = pass.Id, Code = PassTicketFormat.NewCredentialCode(), Kind = kind, DeviceKey = deviceKey, IssuedAt = now, IssuedBy = actor, ExpiresAt = expiresAt
        };
        db.PassCredentials.Add(credential);
        return credential;
    }

    private async Task<IssuedTicket> SignAsync(DigitalPass pass, PassCredential credential, CancellationToken cancellationToken)
    {
        var holder = await db.Holders.AsNoTracking().SingleAsync(h => h.Id == pass.HolderId, cancellationToken);
        var organization = await db.Organizations.AsNoTracking().Where(o => o.Id == pass.OrganizationId).Select(o => o.Code).SingleAsync(cancellationToken);
        var ticket = signer.Sign(new PassTicket
        {
            OrganizationCode = organization, CredentialCode = credential.Code, PassId = pass.Id, Kind = credential.Kind, ProfileNature = pass.ProfileNature, Variant = pass.Variant,
            FirstServiceDay = pass.FirstServiceDay, LastServiceDay = pass.LastServiceDay, ExpiresAt = credential.ExpiresAt,
            DisplayName = PassTicketFormat.DisplayNameOf(new HolderIdentity(holder.LastName!, holder.FirstName!, holder.BirthDate!.Value)), BirthYear = holder.BirthDate!.Value.Year,
            Perimeter = pass.Perimeter, DeviceKey = credential.DeviceKey ?? ""
        });
        return new IssuedTicket(ticket, credential.ExpiresAt, signer.KeyId);
    }

    // Le titre vaut jusqu'à la fin de sa dernière journée de service, au milieu de la nuit suivante.
    private DateTimeOffset EndOf(DigitalPass pass) => clock.StartOf(pass.LastServiceDay.AddDays(1)).ToUniversalTime();

    private static DateTimeOffset Earliest(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;
}
