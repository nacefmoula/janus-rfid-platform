using System.Globalization;
using Janus.Edge.Hardware;
using Microsoft.Data.Sqlite;

namespace Janus.Edge.Storage;

/// <summary>
/// Mémoire durable d'une borne, dans un seul fichier SQLite (ADR-006 §6, lot 6C) : le journal des passages et sa file d'envoi, le
/// dernier compteur vu de chaque carte, et les dernières listes signées. Tout survit à une coupure de courant.
/// </summary>
/// <remarks>
/// <para><b>Durabilité.</b> Journal d'écriture anticipée (WAL) et <c>synchronous=FULL</c> : une écriture qui a rendu la main est sur le
/// disque. Une écriture interrompue est annulée en entier à la réouverture.</para>
/// <para><b>Un seul propriétaire.</b> Le fichier est verrouillé tant qu'il est ouvert, et il appartient à une seule borne : deux
/// programmes ne peuvent pas donner deux fois la même séquence, et la mémoire d'un bus ne se branche pas dans un autre.</para>
/// <para><b>Fichier abîmé.</b> L'ouverture est refusée. Rien n'est effacé ni recréé en silence : ce fichier peut contenir les
/// seules traces de passages pas encore envoyés.</para>
/// </remarks>
public sealed class SqliteEdgeStore : IDisposable
{
    private const int SchemaVersion = 2;

    // AUTOINCREMENT : une séquence n'est jamais réutilisée, même quand les événements qui la portaient ont été effacés.
    private const string Schema = """
        CREATE TABLE Meta (
            EquipmentId TEXT NOT NULL
        ) STRICT;
        CREATE TABLE Events (
            Sequence INTEGER PRIMARY KEY AUTOINCREMENT,
            EventId TEXT NOT NULL UNIQUE,
            Status INTEGER NOT NULL,
            OccurredAtMs INTEGER NOT NULL,
            Content TEXT NOT NULL,
            UploadResult TEXT
        ) STRICT;
        CREATE INDEX IX_Events_Unsent ON Events (Sequence) WHERE UploadResult IS NULL AND Status <> 1;
        CREATE INDEX IX_Events_Sent ON Events (OccurredAtMs) WHERE UploadResult IS NOT NULL;
        CREATE TABLE CardCounters (
            CardUid TEXT PRIMARY KEY,
            Counter INTEGER NOT NULL
        ) STRICT, WITHOUT ROWID;
        CREATE TABLE Lists (
            Id INTEGER PRIMARY KEY CHECK (Id = 1),
            Document TEXT NOT NULL
        ) STRICT;
        """;

    // Ajouté au format 2 (ADR-022) : une borne déjà en service garde tout ce que son fichier contient.
    private const string PassSchema = """
        CREATE TABLE Passes (
            Sequence INTEGER PRIMARY KEY AUTOINCREMENT,
            EventId TEXT NOT NULL UNIQUE,
            PassId INTEGER,
            Accepted INTEGER NOT NULL,
            OccurredAtMs INTEGER NOT NULL,
            Content TEXT NOT NULL,
            UploadResult TEXT
        ) STRICT;
        CREATE INDEX IX_Passes_Unsent ON Passes (Sequence) WHERE UploadResult IS NULL;
        CREATE INDEX IX_Passes_Sent ON Passes (OccurredAtMs) WHERE UploadResult IS NOT NULL;
        CREATE INDEX IX_Passes_Accepted ON Passes (PassId, OccurredAtMs) WHERE Accepted = 1;
        """;

    private readonly Lock _gate = new();
    private readonly SqliteConnection _connection;

    private SqliteEdgeStore(SqliteConnection connection)
    {
        _connection = connection;
        Journal = new SqliteEventJournal(this);
        Passes = new SqlitePassJournal(this);
        CounterHistory = new SqliteCardCounterHistory(this);
        Lists = new SqliteEquipmentListStore(this);
    }

    /// <summary>Journal des passages et file d'envoi.</summary>
    public SqliteEventJournal Journal { get; }

    /// <summary>Journal des titres numériques et file d'envoi.</summary>
    public SqlitePassJournal Passes { get; }

    /// <summary>Dernier compteur connu de chaque carte.</summary>
    public SqliteCardCounterHistory CounterHistory { get; }

    /// <summary>Dernières listes signées.</summary>
    public SqliteEquipmentListStore Lists { get; }

    /// <summary>Ouvre la mémoire d'une borne, et la crée au premier démarrage.</summary>
    /// <param name="path">Fichier ; son dossier est créé s'il manque.</param>
    /// <param name="equipmentId">Code de la borne.</param>
    /// <param name="resumeAfterSequence">
    /// Dernière séquence déjà reçue par la plateforme, si elle est connue : le journal continue juste après, sans jamais redescendre.
    /// </param>
    /// <exception cref="JournalUnavailableException">Fichier abîmé, déjà ouvert, d'une autre borne, ou disque inaccessible.</exception>
    public static SqliteEdgeStore Open(string path, string equipmentId, long resumeAfterSequence = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(equipmentId);
        ArgumentOutOfRangeException.ThrowIfNegative(resumeAfterSequence);
        SqliteConnection? connection = null;
        try
        {
            CreatePrivateFile(path);
            connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false, DefaultTimeout = 1 }.ToString());
            connection.Open();
            Prepare(connection, path, equipmentId, resumeAfterSequence);
            return new SqliteEdgeStore(connection);
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            connection?.Dispose();
            throw new JournalUnavailableException($"The terminal memory '{path}' cannot be opened: {ex.Message}", ex);
        }
        catch
        {
            connection?.Dispose();
            throw;
        }
    }

    /// <summary>
    /// La suite du journal ne descendra pas en dessous de cette séquence, déjà reçue par la plateforme. Un journal neuf saute un numéro :
    /// la plateforme voit un trou, et les passages perdus avec l'ancien disque ne passent pas inaperçus.
    /// </summary>
    /// <exception cref="JournalUnavailableException">Disque indisponible.</exception>
    public void ResumeAfter(long sequence)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sequence);
        Run(connection =>
        {
            using var transaction = connection.BeginTransaction();
            Resume(connection, sequence, skipped: 1);
            transaction.Commit();
            return sequence;
        });
    }

    /// <summary>
    /// Écrit pour de vrai, autant qu'un passage : un disque plein ou en lecture seule se découvre avant le voyageur suivant. Le contenu
    /// est tiré au hasard, car SQLite n'écrit rien quand une ligne ne change pas.
    /// </summary>
    /// <exception cref="JournalUnavailableException">Le disque refuse d'écrire.</exception>
    public void CheckWritable() => Run(connection =>
    {
        Execute(connection, "CREATE TABLE IF NOT EXISTS Probe (Id INTEGER PRIMARY KEY, Data BLOB NOT NULL) STRICT");
        return Execute(connection, "INSERT INTO Probe VALUES (1, randomblob(16384)) ON CONFLICT (Id) DO UPDATE SET Data = excluded.Data");
    });

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
            _connection.Dispose();
    }

    /// <summary>Exécute une lecture ou une écriture isolée ; toute panne du disque devient <see cref="JournalUnavailableException"/>.</summary>
    internal T Run<T>(Func<SqliteConnection, T> action)
    {
        lock (_gate)
        {
            try
            {
                return action(_connection);
            }
            catch (Exception ex) when (ex is SqliteException || (ex is InvalidOperationException && _connection.State != System.Data.ConnectionState.Open))
            {
                throw new JournalUnavailableException($"The terminal memory is unavailable: {ex.Message}", ex);
            }
        }
    }

    /// <summary>Commande avec ses paramètres.</summary>
    internal static SqliteCommand Command(SqliteConnection connection, string sql, params ReadOnlySpan<(string Name, object? Value)> parameters)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }

    /// <summary>Exécute une commande ; rend le nombre de lignes touchées.</summary>
    internal static int Execute(SqliteConnection connection, string sql, params ReadOnlySpan<(string Name, object? Value)> parameters)
    {
        using var command = Command(connection, sql, parameters);
        return command.ExecuteNonQuery();
    }

    /// <summary>Première valeur d'une lecture, ou null.</summary>
    internal static object? Scalar(SqliteConnection connection, string sql, params ReadOnlySpan<(string Name, object? Value)> parameters)
    {
        using var command = Command(connection, sql, parameters);
        return command.ExecuteScalar() is { } value and not DBNull ? value : null;
    }

    // Le fichier porte des numéros de carte : seul le compte de la borne le lit. SQLite donne les mêmes droits à ses fichiers annexes.
    private static void CreatePrivateFile(string path)
    {
        if (File.Exists(path))
            return;
        if (Path.GetDirectoryName(Path.GetFullPath(path)) is { Length: > 0 } directory)
            Directory.CreateDirectory(directory);
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using var file = new FileStream(path, options);
    }

    private static void Prepare(SqliteConnection connection, string path, string equipmentId, long resumeAfterSequence)
    {
        // Verrou gardé jusqu'à la fermeture, posé avant la première lecture.
        Scalar(connection, "PRAGMA locking_mode = EXCLUSIVE");
        Scalar(connection, "PRAGMA journal_mode = WAL");
        Execute(connection, "PRAGMA synchronous = FULL");
        if (Scalar(connection, "PRAGMA quick_check(1)") is not "ok")
            throw new JournalUnavailableException($"The terminal memory '{path}' is damaged. Keep the file: it may hold passages the platform has not received.");

        using var transaction = connection.BeginTransaction();
        var version = Convert.ToInt32(Scalar(connection, "PRAGMA user_version"), CultureInfo.InvariantCulture);
        if (version == 0)
        {
            Execute(connection, Schema);
            Execute(connection, PassSchema);
            Execute(connection, "INSERT INTO Meta (EquipmentId) VALUES ($equipment)", ("$equipment", equipmentId));
            Execute(connection, $"PRAGMA user_version = {SchemaVersion}");
        }
        else if (version == 1)
        {
            Execute(connection, PassSchema);
            Execute(connection, $"PRAGMA user_version = {SchemaVersion}");
        }
        else if (version != SchemaVersion)
        {
            throw new JournalUnavailableException($"The terminal memory '{path}' has format {version}; this software reads format {SchemaVersion}.");
        }

        if (Scalar(connection, "SELECT EquipmentId FROM Meta") is not string owner || !string.Equals(owner, equipmentId, StringComparison.Ordinal))
            throw new JournalUnavailableException($"The terminal memory '{path}' belongs to another terminal, not to {equipmentId}.");

        Resume(connection, resumeAfterSequence);
        transaction.Commit();
    }

    // sqlite_sequence n'a pas de contrainte d'unicité : la ligne est modifiée si elle existe, ajoutée sinon, avec les numéros à sauter.
    // Elle n'existe pas dans un journal qui n'a jamais rien numéroté.
    private static void Resume(SqliteConnection connection, long sequence, int skipped = 0)
    {
        if (sequence > 0 && Execute(connection, "UPDATE sqlite_sequence SET seq = max(seq, $sequence) WHERE name = 'Events'", ("$sequence", sequence)) == 0)
            Execute(connection, "INSERT INTO sqlite_sequence (name, seq) VALUES ('Events', $sequence)", ("$sequence", sequence + skipped));
    }
}
