namespace Janus.Domain.Offline;

/// <summary>Origine de la zone de montée (DT §11.4).</summary>
public enum ZoneSource
{
    /// <summary>Position GPS du calculateur.</summary>
    Gps = 0,
    /// <summary>Saisie au pupitre conducteur.</summary>
    Driver = 1,
    /// <summary>Aucune zone connue : zone de départ de la ligne, passage marqué.</summary>
    LineDefault = 2
}

/// <summary>Contexte d'un passage, fourni par le véhicule.</summary>
public sealed record PassageContext
{
    /// <summary>Crée un contexte de passage.</summary>
    /// <param name="occurredAt">Heure du passage selon l'horloge du véhicule.</param>
    /// <param name="equipmentId">Identifiant de l'équipement (borne) qui décide.</param>
    /// <param name="lineId">Ligne de montée.</param>
    /// <param name="lineTypeCode">Type de ligne (code opaque de la grille tarifaire).</param>
    /// <param name="zoneId">Zone de montée.</param>
    /// <param name="zoneSource">Origine de la zone.</param>
    public PassageContext(DateTimeOffset occurredAt, string equipmentId, string lineId, string lineTypeCode, string zoneId, ZoneSource zoneSource)
    {
        if (!Enum.IsDefined(zoneSource))
            throw new ArgumentOutOfRangeException(nameof(zoneSource), zoneSource, "Unknown zone source.");
        OccurredAt = occurredAt;
        EquipmentId = OfflineCodes.Require(equipmentId, nameof(equipmentId));
        LineId = OfflineCodes.Require(lineId, nameof(lineId));
        LineTypeCode = OfflineCodes.Require(lineTypeCode, nameof(lineTypeCode));
        ZoneId = OfflineCodes.Require(zoneId, nameof(zoneId));
        ZoneSource = zoneSource;
    }

    /// <summary>Heure du passage selon l'horloge du véhicule.</summary>
    public DateTimeOffset OccurredAt { get; }
    /// <summary>Équipement qui décide.</summary>
    public string EquipmentId { get; }
    /// <summary>Ligne de montée.</summary>
    public string LineId { get; }
    /// <summary>Type de ligne.</summary>
    public string LineTypeCode { get; }
    /// <summary>Zone de montée.</summary>
    public string ZoneId { get; }
    /// <summary>Origine de la zone.</summary>
    public ZoneSource ZoneSource { get; }
}
