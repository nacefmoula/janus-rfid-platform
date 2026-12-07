namespace Janus.Api.Common;

/// <summary>
/// Pagination par numéro de page (<c>page</c>, <c>pageSize</c>), lue depuis la chaîne de requête.
/// Valeurs absentes ou non numériques : valeurs par défaut ; valeurs hors bornes : ramenées dans les bornes.
/// </summary>
public readonly record struct PageRequest(int Page, int PageSize)
{
    /// <summary>Taille de page par défaut.</summary>
    public const int DefaultPageSize = 25;

    /// <summary>Taille de page maximale acceptée.</summary>
    public const int MaxPageSize = 100;

    /// <summary>Nombre d'éléments à sauter (borné à <see cref="int.MaxValue"/>).</summary>
    public int Offset => (int)Math.Min((long)(Page - 1) * PageSize, int.MaxValue);

    /// <summary>Lit <c>page</c> (≥ 1, défaut 1) et <c>pageSize</c> (1..100, défaut 25).</summary>
    public static PageRequest FromQuery(IQueryCollection query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var page = Math.Max(1, QueryInt(query, "page") ?? 1);
        var pageSize = Math.Clamp(QueryInt(query, "pageSize") ?? DefaultPageSize, 1, MaxPageSize);
        return new PageRequest(page, pageSize);
    }

    /// <summary>Nombre de pages pour <paramref name="totalCount"/> éléments (toujours au moins 1).</summary>
    public int TotalPages(int totalCount) =>
        totalCount == 0 ? 1 : (int)((totalCount + (long)PageSize - 1) / PageSize);

    /// <summary>Construit la page de résultats.</summary>
    public PagedResult<T> ToResult<T>(IReadOnlyList<T> items, int totalCount) =>
        new(items, Page, PageSize, totalCount, TotalPages(totalCount));

    internal static int? QueryInt(IQueryCollection query, string name) =>
        query.TryGetValue(name, out var raw) && int.TryParse(raw, out var value) ? value : null;
}

/// <summary>
/// Pagination par décalage (<c>limit</c>, <c>offset</c>), lue depuis la chaîne de requête.
/// Utilisée par le détail de carte et la liste du simulateur.
/// </summary>
public readonly record struct OffsetRequest(int Limit, int Offset)
{
    /// <summary>Lit <c>limit</c> (1..<paramref name="maxLimit"/>, défaut <paramref name="defaultLimit"/>) et <c>offset</c> (≥ 0, défaut 0).</summary>
    public static OffsetRequest FromQuery(IQueryCollection query, int defaultLimit, int maxLimit)
    {
        ArgumentNullException.ThrowIfNull(query);
        var limit = Math.Clamp(PageRequest.QueryInt(query, "limit") ?? defaultLimit, 1, maxLimit);
        var offset = Math.Max(0, PageRequest.QueryInt(query, "offset") ?? 0);
        return new OffsetRequest(limit, offset);
    }
}
