using Microsoft.Data.Sqlite;
using Zakira.Retrace.Core.Storage;

namespace Zakira.Retrace.Sources.OpenCode;

/// <summary>
/// The session metadata available in the installed OpenCode database.
/// </summary>
/// <remarks>
/// OpenCode 2 leaves the original tables in place after copying sessions into <c>session_v2</c>.
/// Expose one row per native id, preferring the migrated row before applying any filters. The same
/// view must drive freshness, pruning, listings and transcript lookup, or an old table can make a
/// refresh look complete while the newest conversations are invisible.
/// </remarks>
internal sealed record OpenCodeSchema(string Sessions, bool HasProject)
{
    // Only these columns are read, in OpenCodeColumns order. Migrations added the optional
    // fields at different times, so the two tables need not have identical schemas.
    private static readonly string[] SessionColumns =
    [
        "id", "project_id", "parent_id", "slug", "directory", "title", "version",
        "summary_additions", "summary_deletions", "summary_files", "time_created", "time_updated",
        "time_archived", "agent", "model", "cost", "tokens_input", "tokens_output", "tokens_reasoning"
    ];

    public static async Task<OpenCodeSchema> DiscoverAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        var v2 = await connection.TableExistsAsync("session_message", cancellationToken).ConfigureAwait(false)
            ? await ProjectAsync(connection, "session_v2", isV2: true, cancellationToken).ConfigureAwait(false)
            : null;
        var legacy = await ProjectAsync(connection, "session", isV2: false, cancellationToken).ConfigureAwait(false);
        var sessions = (v2, legacy) switch
        {
            (not null, not null) => $"""
                {v2}
                UNION ALL
                {legacy} WHERE NOT EXISTS (SELECT 1 FROM session_v2 v WHERE v.id = session.id)
                """,
            _ => v2 ?? legacy ?? throw new InvalidDataException("No OpenCode session tables found.")
        };
        return new OpenCodeSchema($"({sessions})", await connection.TableExistsAsync("project", cancellationToken).ConfigureAwait(false));
    }

    private static async Task<string?> ProjectAsync(SqliteConnection connection, string table, bool isV2, CancellationToken cancellationToken)
    {
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var command = connection.CreateCommand($"PRAGMA table_info({table});");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            columns.Add(reader.GetString(1));
        }

        if (columns.Count == 0)
        {
            return null;
        }

        var projection = SessionColumns.Select(name => columns.Contains(name) ? name : $"NULL AS {name}");
        return $"SELECT {string.Join(", ", projection)}, {(isV2 ? 1 : 0)} AS is_v2 FROM {table}";
    }

    public string BuildSessionProjection() => HasProject ? "s.*, p.worktree, p.name" : "s.*, NULL, NULL";

    public string BuildFromClause() => HasProject
        ? $"FROM {Sessions} s LEFT JOIN project p ON p.id = s.project_id"
        : $"FROM {Sessions} s";
}

/// <summary>Fixed column ordinals for the projection above.</summary>
internal static class OpenCodeColumns
{
    public const int Id = 0;
    public const int ProjectId = 1;
    public const int ParentId = 2;
    public const int Slug = 3;
    public const int Directory = 4;
    public const int Title = 5;
    public const int Version = 6;
    public const int SummaryAdditions = 7;
    public const int SummaryDeletions = 8;
    public const int SummaryFiles = 9;
    public const int TimeCreated = 10;
    public const int TimeUpdated = 11;
    public const int TimeArchived = 12;
    public const int Agent = 13;
    public const int Model = 14;
    public const int Cost = 15;
    public const int TokensInput = 16;
    public const int TokensOutput = 17;
    public const int TokensReasoning = 18;
    public const int IsV2 = 19;
    public const int Worktree = 20;
    public const int ProjectName = 21;
}
