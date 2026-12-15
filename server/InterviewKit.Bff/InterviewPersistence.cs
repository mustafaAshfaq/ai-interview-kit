using System.Data;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Npgsql;
using NpgsqlTypes;

namespace InterviewKit.Bff;

public sealed class InterviewCatalog
{
    private readonly Dictionary<string, JsonElement> snapshots = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, string>> itemJsonByVersion =
        new(StringComparer.Ordinal);

    public InterviewCatalog()
    {
        var assembly = Assembly.GetExecutingAssembly();
        foreach (var resourceName in assembly.GetManifestResourceNames()
                     .Where(name => name.StartsWith("InterviewKit.Bff.catalog-v", StringComparison.Ordinal)
                         && name.EndsWith(".json", StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(resourceName)
                ?? throw new InvalidOperationException($"Template resource '{resourceName}' is missing.");
            using var document = JsonDocument.Parse(stream);
            var snapshot = document.RootElement.Clone();
            var version = snapshot.GetProperty("version").GetString()
                ?? throw new InvalidOperationException($"Template resource '{resourceName}' has no version.");
            if (!resourceName.EndsWith($"catalog-{version}.json", StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Template resource '{resourceName}' has an invalid filename.");
            }

            var items = snapshot.GetProperty("sections").EnumerateArray()
                .SelectMany(section => section.GetProperty("items").EnumerateArray())
                .ToDictionary(item => item.GetProperty("id").GetString()!, item => item.GetRawText());
            snapshots.Add(version, snapshot);
            itemJsonByVersion.Add(version, items);
        }

        if (snapshots.Count == 0)
        {
            throw new InvalidOperationException("The interview template catalog is missing.");
        }

        Version = snapshots.Keys.OrderBy(ParseVersion).Last();
    }

    public string Version { get; }
    public IEnumerable<string> Versions => snapshots.Keys;
    public string FirstItemId => GetFirstItemId(Version);
    public JsonElement Snapshot => GetSnapshot(Version);

    public string GetFirstItemId(string version) =>
        GetSnapshot(version).GetProperty("sections")[0].GetProperty("items")[0]
            .GetProperty("id").GetString()
        ?? throw new InvalidOperationException($"Template '{version}' has no starting item.");

    public JsonElement GetSnapshot(string version) => snapshots[version];
    public IEnumerable<KeyValuePair<string, string>> GetItems(string version) =>
        itemJsonByVersion[version];
    public bool ContainsItem(string version, string itemId) =>
        itemJsonByVersion.TryGetValue(version, out var items) && items.ContainsKey(itemId);
    public string GetItemJson(string version, string itemId) => itemJsonByVersion[version][itemId];

    private static int ParseVersion(string version) =>
        int.TryParse(version.AsSpan(1), out var number)
            ? number
            : throw new InvalidOperationException($"Template version '{version}' is invalid.");
}

public static class LegacyInterviewItemMapping
{
    private static readonly IReadOnlyDictionary<string, string> ReviewedV1Items =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["profile-ownership"] = "profile-ownership",
            ["fundamentals-types"] = "fundamentals-types",
            ["fundamentals-runtime"] = "fundamentals-runtime",
            ["fundamentals-async"] = "fundamentals-async",
            ["fundamentals-oop-solid"] = "fundamentals-oop-solid",
            ["backend-api"] = "backend-api",
            ["backend-events"] = "backend-events",
            ["backend-saga-data"] = "backend-saga-data",
            ["frontend-react"] = "frontend-react",
            ["frontend-angular"] = "frontend-angular",
            ["frontend-quality"] = "frontend-quality",
            ["cloud-platform"] = "cloud-platform",
            ["cloud-data-messaging"] = "cloud-data-messaging",
            ["cloud-delivery"] = "cloud-delivery",
            ["ai-rag-pipeline"] = "ai-rag-pipeline",
            ["ai-langchain-langgraph"] = "ai-langchain-langgraph",
            ["ai-autonomous-agents"] = "ai-autonomous-agents",
            ["coding-idempotency"] = "coding-idempotency",
            ["coding-solid-refactor"] = "coding-solid-refactor",
            ["coding-async-resources"] = "coding-async-resources",
            ["design-claims-platform"] = "design-claims-platform",
            ["decision-summary"] = "decision-summary",
        };

    public static bool TryMap(string? legacyItemId, out string? currentItemId)
    {
        if (legacyItemId is not null
            && ReviewedV1Items.TryGetValue(legacyItemId, out var mappedItemId))
        {
            currentItemId = mappedItemId;
            return true;
        }

        currentItemId = null;
        return false;
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record InterviewAnswer(string Notes, int? Score);

public sealed record InterviewListItem(
    Guid Id,
    string CandidateName,
    string InterviewerName,
    DateTimeOffset StartedAt,
    string TemplateVersion,
    long Revision);

public sealed record InterviewDetails(
    Guid Id,
    string CandidateName,
    string InterviewerName,
    DateTimeOffset StartedAt,
    string TemplateVersion,
    string ActiveItemId,
    int RemainingSeconds,
    bool TimerRunning,
    long Revision,
    Dictionary<string, InterviewAnswer> Answers,
    JsonElement Template);

public sealed record CreateInterviewRequest(string? CandidateName, string? InterviewerName);

public sealed record SetInterviewTimerRequest(bool? Running);

public sealed record InterviewTimerState(int RemainingSeconds, bool TimerRunning);

public static class InterviewTimer
{
    public static InterviewTimerState Calculate(
        int remainingSeconds,
        DateTimeOffset? startedAt,
        DateTimeOffset now)
    {
        var elapsed = startedAt is null || now <= startedAt.Value
            ? 0
            : (int)Math.Min(int.MaxValue, Math.Floor((now - startedAt.Value).TotalSeconds));
        var remaining = remainingSeconds <= 0 || elapsed >= remainingSeconds
            ? 0
            : remainingSeconds - elapsed;
        return new InterviewTimerState(remaining, startedAt is not null && remaining > 0);
    }
}

public sealed record SaveInterviewRequest(
    string? CandidateName,
    string? InterviewerName,
    string? ActiveItemId,
    long ExpectedRevision,
    Dictionary<string, InterviewAnswer>? Answers);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ImportInterviewRequest(
    Guid ImportId,
    string? SourceFingerprint,
    string? CandidateName,
    string? InterviewerName,
    DateTimeOffset? StartedAt,
    string? ActiveItemId,
    int? RemainingSeconds,
    bool? TimerRunning,
    double? LastTickAtMilliseconds,
    int? CorrectedRemainingSeconds,
    bool? TimerCorrectionConfirmed,
    DateTimeOffset? TimerCorrectionConfirmedAt,
    DateTimeOffset? PreviewedAt,
    Dictionary<string, InterviewAnswer>? Answers);

public sealed record ImportInterviewData(
    Guid ImportId,
    string SourceFingerprint,
    string CandidateName,
    string InterviewerName,
    DateTimeOffset StartedAt,
    string ActiveItemId,
    int RemainingSecondsAtPreview,
    bool TimerRunningAtPreview,
    DateTimeOffset PreviewedAt,
    Dictionary<string, InterviewAnswer> Answers);

public sealed record InterviewImportResult(
    InterviewDetails? Interview,
    bool Replayed,
    bool SourceChanged = false);

public enum InterviewUpdateResult
{
    Updated,
    NotFound,
    Conflict,
}

public interface IInterviewRepository
{
    Task<IReadOnlyList<InterviewListItem>> ListAsync(string ownerId, CancellationToken cancellationToken);
    Task<InterviewDetails?> GetAsync(Guid id, string ownerId, CancellationToken cancellationToken);
    Task<bool> DeleteAsync(Guid id, string ownerId, CancellationToken cancellationToken);
    Task<InterviewDetails> CreateAsync(
        string ownerId,
        string candidateName,
        string interviewerName,
        CancellationToken cancellationToken);
    Task<InterviewImportResult> ImportAsync(
        string ownerId,
        ImportInterviewData request,
        CancellationToken cancellationToken);
    Task<InterviewUpdateResult> UpdateAsync(
        Guid id,
        string ownerId,
        SaveInterviewRequest request,
        CancellationToken cancellationToken);
    Task<InterviewTimerState?> SetTimerRunningAsync(
        Guid id,
        string ownerId,
        bool running,
        CancellationToken cancellationToken);
    Task<Guid> RepairOwnershipAsync(
        string oldOwnerId,
        string newOwnerId,
        IReadOnlyCollection<Guid> interviewIds,
        string performedBy,
        CancellationToken cancellationToken);
}

public sealed class PostgresInterviewRepository(
    NpgsqlDataSource dataSource,
    InterviewCatalog catalog,
    TimeProvider? timeProvider = null) : IInterviewRepository
{
    private readonly SemaphoreSlim initializationLock = new(1, 1);
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private bool initialized;

    public async Task<IReadOnlyList<InterviewListItem>> ListAsync(
        string ownerId,
        CancellationToken cancellationToken)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT id, candidate_name, interviewer_name, started_at, template_version, revision
            FROM interviews
            WHERE owner_id = @owner_id
            ORDER BY started_at DESC, id
            """,
            connection);
        command.Parameters.AddWithValue("owner_id", ownerId);
        var interviews = new List<InterviewListItem>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            interviews.Add(new InterviewListItem(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetFieldValue<DateTimeOffset>(3),
                reader.GetString(4),
                reader.GetInt64(5)));
        }

        return interviews;
    }

    public async Task<InterviewDetails?> GetAsync(
        Guid id,
        string ownerId,
        CancellationToken cancellationToken)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT i.id, i.candidate_name, i.interviewer_name, i.started_at,
                   i.template_version, i.active_item_id, i.remaining_seconds, i.revision,
                   i.timer_started_at,
                   t.snapshot
            FROM interviews i
            JOIN interview_templates t USING (template_version)
            WHERE i.id = @id AND i.owner_id = @owner_id
            """,
            connection);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("owner_id", ownerId);

        InterviewDetails? interview;
        int storedRemainingSeconds;
        DateTimeOffset? timerStartedAt;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }

            using var template = JsonDocument.Parse(reader.GetString(9));
            storedRemainingSeconds = reader.GetInt32(6);
            timerStartedAt = reader.IsDBNull(8)
                ? null
                : reader.GetFieldValue<DateTimeOffset>(8);
            var timer = InterviewTimer.Calculate(
                storedRemainingSeconds,
                timerStartedAt,
                clock.GetUtcNow());
            interview = new InterviewDetails(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetFieldValue<DateTimeOffset>(3),
                reader.GetString(4),
                reader.GetString(5),
                timer.RemainingSeconds,
                timer.TimerRunning,
                reader.GetInt64(7),
                new Dictionary<string, InterviewAnswer>(StringComparer.Ordinal),
                template.RootElement.Clone());
        }

        if (timerStartedAt is not null && interview!.RemainingSeconds == 0)
        {
            await using var expire = new NpgsqlCommand(
                """
                UPDATE interviews
                SET remaining_seconds = 0, timer_started_at = NULL
                WHERE id = @id AND owner_id = @owner_id
                  AND remaining_seconds = @remaining_seconds
                  AND timer_started_at = @timer_started_at
                """,
                connection);
            expire.Parameters.AddWithValue("id", id);
            expire.Parameters.AddWithValue("owner_id", ownerId);
            expire.Parameters.AddWithValue("remaining_seconds", storedRemainingSeconds);
            expire.Parameters.Add("timer_started_at", NpgsqlDbType.TimestampTz).Value = timerStartedAt.Value;
            await expire.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var evidenceCommand = new NpgsqlCommand(
            """
            SELECT item_id, notes, score
            FROM interview_evidence
            WHERE interview_id = @id
            """,
            connection);
        evidenceCommand.Parameters.AddWithValue("id", id);
        await using var evidenceReader = await evidenceCommand.ExecuteReaderAsync(cancellationToken);
        var answers = new Dictionary<string, InterviewAnswer>(StringComparer.Ordinal);
        while (await evidenceReader.ReadAsync(cancellationToken))
        {
            answers.Add(
                evidenceReader.GetString(0),
                new InterviewAnswer(
                    evidenceReader.GetString(1),
                    evidenceReader.IsDBNull(2) ? null : evidenceReader.GetInt16(2)));
        }

        return interview with { Answers = answers };
    }

    public async Task<bool> DeleteAsync(
        Guid id,
        string ownerId,
        CancellationToken cancellationToken)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "DELETE FROM interviews WHERE id = @id AND owner_id = @owner_id",
            connection);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("owner_id", ownerId);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    public async Task<InterviewDetails> CreateAsync(
        string ownerId,
        string candidateName,
        string interviewerName,
        CancellationToken cancellationToken)
    {
        await EnsureInitializedAsync(cancellationToken);
        var id = Guid.NewGuid();
        var startedAt = DateTimeOffset.UtcNow;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO interviews
                (id, owner_id, template_version, candidate_name, interviewer_name,
                 started_at, active_item_id)
            VALUES
                (@id, @owner_id, @template_version, @candidate_name, @interviewer_name,
                 @started_at, @active_item_id)
            """,
            connection);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("owner_id", ownerId);
        command.Parameters.AddWithValue("template_version", catalog.Version);
        command.Parameters.AddWithValue("candidate_name", candidateName);
        command.Parameters.AddWithValue("interviewer_name", interviewerName);
        command.Parameters.AddWithValue("started_at", startedAt);
        command.Parameters.AddWithValue("active_item_id", catalog.FirstItemId);
        await command.ExecuteNonQueryAsync(cancellationToken);
        return new InterviewDetails(
            id,
            candidateName,
            interviewerName,
            startedAt,
            catalog.Version,
            catalog.FirstItemId,
            3600,
            false,
            1,
            new Dictionary<string, InterviewAnswer>(StringComparer.Ordinal),
            catalog.Snapshot);
    }

    public async Task<InterviewImportResult> ImportAsync(
        string ownerId,
        ImportInterviewData request,
        CancellationToken cancellationToken)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        await using (var claim = new NpgsqlCommand(
            """
            INSERT INTO interview_import_receipts (owner_id, import_id, source_fingerprint)
            VALUES (@owner_id, @import_id, @source_fingerprint)
            ON CONFLICT (owner_id, import_id) DO NOTHING
            """,
            connection,
            transaction))
        {
            claim.Parameters.AddWithValue("owner_id", ownerId);
            claim.Parameters.AddWithValue("import_id", request.ImportId);
            claim.Parameters.AddWithValue("source_fingerprint", request.SourceFingerprint);
            if (await claim.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                await using var receipt = new NpgsqlCommand(
                    """
                    SELECT source_fingerprint, interview_id
                    FROM interview_import_receipts
                    WHERE owner_id = @owner_id AND import_id = @import_id
                    """,
                    connection,
                    transaction);
                receipt.Parameters.AddWithValue("owner_id", ownerId);
                receipt.Parameters.AddWithValue("import_id", request.ImportId);
                await using var reader = await receipt.ExecuteReaderAsync(cancellationToken);
                if (!await reader.ReadAsync(cancellationToken))
                {
                    throw new InvalidOperationException("The import receipt is missing.");
                }

                var existingFingerprint = reader.GetString(0);
                var existingId = reader.GetGuid(1);
                await reader.DisposeAsync();
                await transaction.CommitAsync(cancellationToken);
                if (!string.Equals(
                    existingFingerprint,
                    request.SourceFingerprint,
                    StringComparison.Ordinal))
                {
                    return new InterviewImportResult(null, true, true);
                }

                var existing = await GetAsync(existingId, ownerId, cancellationToken)
                    ?? throw new InvalidOperationException("The imported interview is missing.");
                return new InterviewImportResult(existing, true);
            }
        }

        var id = Guid.NewGuid();
        await using (var interview = new NpgsqlCommand(
            """
            INSERT INTO interviews
                (id, owner_id, template_version, candidate_name, interviewer_name,
                 started_at, active_item_id, remaining_seconds, timer_started_at)
            VALUES
                (@id, @owner_id, @template_version, @candidate_name, @interviewer_name,
                 @started_at, @active_item_id, @remaining_seconds, @timer_started_at)
            """,
            connection,
            transaction))
        {
            interview.Parameters.AddWithValue("id", id);
            interview.Parameters.AddWithValue("owner_id", ownerId);
            interview.Parameters.AddWithValue("template_version", catalog.Version);
            interview.Parameters.AddWithValue("candidate_name", request.CandidateName);
            interview.Parameters.AddWithValue("interviewer_name", request.InterviewerName);
            interview.Parameters.AddWithValue("started_at", request.StartedAt);
            interview.Parameters.AddWithValue("active_item_id", request.ActiveItemId);
            interview.Parameters.AddWithValue("remaining_seconds", request.RemainingSecondsAtPreview);
            interview.Parameters.Add(
                "timer_started_at",
                NpgsqlDbType.TimestampTz).Value = request.TimerRunningAtPreview
                && request.RemainingSecondsAtPreview > 0
                    ? request.PreviewedAt
                    : DBNull.Value;
            await interview.ExecuteNonQueryAsync(cancellationToken);
        }

        foreach (var (itemId, answer) in request.Answers)
        {
            await using var evidence = new NpgsqlCommand(
                """
                INSERT INTO interview_evidence
                    (interview_id, template_version, item_id, notes, score)
                VALUES
                    (@id, @template_version, @item_id, @notes, @score)
                """,
                connection,
                transaction);
            evidence.Parameters.AddWithValue("id", id);
            evidence.Parameters.AddWithValue("template_version", catalog.Version);
            evidence.Parameters.AddWithValue("item_id", itemId);
            evidence.Parameters.AddWithValue("notes", answer.Notes);
            evidence.Parameters.AddWithValue(
                "score",
                answer.Score is null ? DBNull.Value : answer.Score.Value);
            await evidence.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var receipt = new NpgsqlCommand(
            """
            UPDATE interview_import_receipts
            SET interview_id = @interview_id
            WHERE owner_id = @owner_id AND import_id = @import_id
            """,
            connection,
            transaction))
        {
            receipt.Parameters.AddWithValue("interview_id", id);
            receipt.Parameters.AddWithValue("owner_id", ownerId);
            receipt.Parameters.AddWithValue("import_id", request.ImportId);
            await receipt.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        var imported = await GetAsync(id, ownerId, cancellationToken)
            ?? throw new InvalidOperationException("The imported interview is missing.");
        return new InterviewImportResult(imported, false);
    }

    public async Task<InterviewUpdateResult> UpdateAsync(
        Guid id,
        string ownerId,
        SaveInterviewRequest request,
        CancellationToken cancellationToken)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            UPDATE interviews
            SET candidate_name = @candidate_name,
                interviewer_name = @interviewer_name,
                active_item_id = @active_item_id,
                revision = revision + 1
            WHERE id = @id AND owner_id = @owner_id AND revision = @expected_revision
            RETURNING revision
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("candidate_name", request.CandidateName!);
        command.Parameters.AddWithValue("interviewer_name", request.InterviewerName!);
        command.Parameters.AddWithValue("active_item_id", request.ActiveItemId!);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("owner_id", ownerId);
        command.Parameters.AddWithValue("expected_revision", request.ExpectedRevision);
        var revision = await command.ExecuteScalarAsync(cancellationToken);
        if (revision is null)
        {
            await using var check = new NpgsqlCommand(
                "SELECT 1 FROM interviews WHERE id = @id AND owner_id = @owner_id",
                connection,
                transaction);
            check.Parameters.AddWithValue("id", id);
            check.Parameters.AddWithValue("owner_id", ownerId);
            var exists = await check.ExecuteScalarAsync(cancellationToken);
            await transaction.RollbackAsync(cancellationToken);
            return exists is null ? InterviewUpdateResult.NotFound : InterviewUpdateResult.Conflict;
        }

        await using (var delete = new NpgsqlCommand(
            "DELETE FROM interview_evidence WHERE interview_id = @id",
            connection,
            transaction))
        {
            delete.Parameters.AddWithValue("id", id);
            await delete.ExecuteNonQueryAsync(cancellationToken);
        }

        foreach (var (itemId, answer) in request.Answers!)
        {
            await using var insert = new NpgsqlCommand(
                """
                INSERT INTO interview_evidence
                    (interview_id, template_version, item_id, notes, score)
                SELECT @id, template_version, @item_id, @notes, @score
                FROM interviews WHERE id = @id AND owner_id = @owner_id
                """,
                connection,
                transaction);
            insert.Parameters.AddWithValue("id", id);
            insert.Parameters.AddWithValue("owner_id", ownerId);
            insert.Parameters.AddWithValue("item_id", itemId);
            insert.Parameters.AddWithValue("notes", answer.Notes);
            insert.Parameters.AddWithValue(
                "score",
                answer.Score is null ? DBNull.Value : answer.Score.Value);
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return InterviewUpdateResult.Updated;
    }

    public async Task<InterviewTimerState?> SetTimerRunningAsync(
        Guid id,
        string ownerId,
        bool running,
        CancellationToken cancellationToken)
    {
        await EnsureInitializedAsync(cancellationToken);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);
        int remainingSeconds;
        DateTimeOffset? startedAt;
        await using (var read = new NpgsqlCommand(
            """
            SELECT remaining_seconds, timer_started_at
            FROM interviews
            WHERE id = @id AND owner_id = @owner_id
            FOR UPDATE
            """,
            connection,
            transaction))
        {
            read.Parameters.AddWithValue("id", id);
            read.Parameters.AddWithValue("owner_id", ownerId);
            await using var reader = await read.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                await transaction.RollbackAsync(cancellationToken);
                return null;
            }

            remainingSeconds = reader.GetInt32(0);
            startedAt = reader.IsDBNull(1) ? null : reader.GetFieldValue<DateTimeOffset>(1);
        }

        var now = clock.GetUtcNow();
        var current = InterviewTimer.Calculate(remainingSeconds, startedAt, now);
        var shouldRun = running && current.RemainingSeconds > 0;
        var changed = false;
        if (startedAt is not null && (!shouldRun || !current.TimerRunning))
        {
            remainingSeconds = current.RemainingSeconds;
            startedAt = null;
            changed = true;
        }
        else if (startedAt is null && shouldRun)
        {
            startedAt = now;
            changed = true;
        }

        if (changed)
        {
            await using var update = new NpgsqlCommand(
                """
                UPDATE interviews
                SET remaining_seconds = @remaining_seconds,
                    timer_started_at = @timer_started_at
                WHERE id = @id AND owner_id = @owner_id
                """,
                connection,
                transaction);
            update.Parameters.AddWithValue("remaining_seconds", remainingSeconds);
            update.Parameters.Add("timer_started_at", NpgsqlDbType.TimestampTz).Value =
                startedAt is null ? DBNull.Value : startedAt.Value;
            update.Parameters.AddWithValue("id", id);
            update.Parameters.AddWithValue("owner_id", ownerId);
            await update.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return InterviewTimer.Calculate(remainingSeconds, startedAt, now);
    }

    public async Task<Guid> RepairOwnershipAsync(
        string oldOwnerId,
        string newOwnerId,
        IReadOnlyCollection<Guid> interviewIds,
        string performedBy,
        CancellationToken cancellationToken)
    {
        if (!IsValidOwnerId(oldOwnerId)
            || !IsValidOwnerId(newOwnerId)
            || string.Equals(oldOwnerId, newOwnerId, StringComparison.Ordinal)
            || interviewIds.Count == 0
            || interviewIds.Any(id => id == Guid.Empty)
            || interviewIds.Distinct().Count() != interviewIds.Count
            || string.IsNullOrWhiteSpace(performedBy)
            || performedBy.Length > 255)
        {
            throw new ArgumentException("Ownership repair identifiers are invalid.");
        }

        await EnsureInitializedAsync(cancellationToken);
        var selectedIds = interviewIds.ToArray();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        var selectedOwners = new Dictionary<Guid, string>();
        await using (var read = new NpgsqlCommand(
            """
            SELECT id, owner_id
            FROM interviews
            WHERE id = ANY(@interview_ids)
            FOR UPDATE
            """,
            connection,
            transaction))
        {
            read.Parameters.Add("interview_ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid)
                .Value = selectedIds;
            await using var reader = await read.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                selectedOwners.Add(reader.GetGuid(0), reader.GetString(1));
            }
        }

        if (selectedOwners.Count != selectedIds.Length
            || selectedOwners.Values.Any(owner =>
                !string.Equals(owner, oldOwnerId, StringComparison.Ordinal)))
        {
            throw new InterviewOwnershipRepairException(
                "Every selected interview must exist and belong to the verified old identity; no records were changed.");
        }

        await using (var update = new NpgsqlCommand(
            """
            UPDATE interviews
            SET owner_id = @new_owner_id
            WHERE id = ANY(@interview_ids) AND owner_id = @old_owner_id
            """,
            connection,
            transaction))
        {
            update.Parameters.AddWithValue("new_owner_id", newOwnerId);
            update.Parameters.AddWithValue("old_owner_id", oldOwnerId);
            update.Parameters.Add("interview_ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid)
                .Value = selectedIds;
            if (await update.ExecuteNonQueryAsync(cancellationToken) != selectedIds.Length)
            {
                throw new InterviewOwnershipRepairException(
                    "The selected interviews changed during repair; no records were changed.");
            }
        }

        var repairId = Guid.NewGuid();
        await using (var audit = new NpgsqlCommand(
            """
            INSERT INTO interview_owner_repair_events
                (repair_id, old_owner_id, new_owner_id, interview_ids, performed_by)
            VALUES
                (@repair_id, @old_owner_id, @new_owner_id, @interview_ids, @performed_by)
            """,
            connection,
            transaction))
        {
            audit.Parameters.AddWithValue("repair_id", repairId);
            audit.Parameters.AddWithValue("old_owner_id", oldOwnerId);
            audit.Parameters.AddWithValue("new_owner_id", newOwnerId);
            audit.Parameters.Add("interview_ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid)
                .Value = selectedIds;
            audit.Parameters.AddWithValue("performed_by", performedBy);
            await audit.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return repairId;
    }

    private async Task EnsureInitializedAsync(CancellationToken cancellationToken)
    {
        if (initialized)
        {
            return;
        }

        await initializationLock.WaitAsync(cancellationToken);
        try
        {
            if (initialized)
            {
                return;
            }

            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            await using (var lockCommand = new NpgsqlCommand(
                """
                CREATE TABLE IF NOT EXISTS schema_migrations (
                    version integer PRIMARY KEY,
                    applied_at timestamptz NOT NULL DEFAULT now()
                );
                """,
                connection,
                transaction))
            {
                await lockCommand.ExecuteNonQueryAsync(cancellationToken);
            }
            await using (var advisoryLock = new NpgsqlCommand(
                "SELECT pg_advisory_xact_lock(783210, 1)",
                connection,
                transaction))
            {
                await advisoryLock.ExecuteScalarAsync(cancellationToken);
            }

            await using var migrationCheck = new NpgsqlCommand(
                "SELECT EXISTS (SELECT 1 FROM schema_migrations WHERE version = 1)",
                connection,
                transaction);
            var initialMigrationApplied = (bool)(await migrationCheck.ExecuteScalarAsync(cancellationToken))!;
            if (!initialMigrationApplied)
            {
                await using (var migration = new NpgsqlCommand(
                    ReadResource("InterviewKit.Bff.Migrations.001_initial.sql"),
                    connection,
                    transaction))
                {
                    await migration.ExecuteNonQueryAsync(cancellationToken);
                }

                await using var markMigration = new NpgsqlCommand(
                    "INSERT INTO schema_migrations (version) VALUES (1)",
                    connection,
                    transaction);
                await markMigration.ExecuteNonQueryAsync(cancellationToken);
            }

            await using var timerMigrationCheck = new NpgsqlCommand(
                "SELECT EXISTS (SELECT 1 FROM schema_migrations WHERE version = 2)",
                connection,
                transaction);
            var timerMigrationApplied =
                (bool)(await timerMigrationCheck.ExecuteScalarAsync(cancellationToken))!;
            if (!timerMigrationApplied)
            {
                await using (var migration = new NpgsqlCommand(
                    ReadResource("InterviewKit.Bff.Migrations.002_interview_timer.sql"),
                    connection,
                    transaction))
                {
                    await migration.ExecuteNonQueryAsync(cancellationToken);
                }

                await using var markMigration = new NpgsqlCommand(
                    "INSERT INTO schema_migrations (version) VALUES (2)",
                    connection,
                    transaction);
                await markMigration.ExecuteNonQueryAsync(cancellationToken);
            }

            await using var importMigrationCheck = new NpgsqlCommand(
                "SELECT EXISTS (SELECT 1 FROM schema_migrations WHERE version = 3)",
                connection,
                transaction);
            var importMigrationApplied =
                (bool)(await importMigrationCheck.ExecuteScalarAsync(cancellationToken))!;
            if (!importMigrationApplied)
            {
                await using (var migration = new NpgsqlCommand(
                    ReadResource("InterviewKit.Bff.Migrations.003_legacy_import_receipts.sql"),
                    connection,
                    transaction))
                {
                    await migration.ExecuteNonQueryAsync(cancellationToken);
                }

                await using var markMigration = new NpgsqlCommand(
                    "INSERT INTO schema_migrations (version) VALUES (3)",
                    connection,
                    transaction);
                await markMigration.ExecuteNonQueryAsync(cancellationToken);
            }

            await using var repairMigrationCheck = new NpgsqlCommand(
                "SELECT EXISTS (SELECT 1 FROM schema_migrations WHERE version = 4)",
                connection,
                transaction);
            var repairMigrationApplied =
                (bool)(await repairMigrationCheck.ExecuteScalarAsync(cancellationToken))!;
            if (!repairMigrationApplied)
            {
                await using (var migration = new NpgsqlCommand(
                    ReadResource("InterviewKit.Bff.Migrations.004_ownership_repair.sql"),
                    connection,
                    transaction))
                {
                    await migration.ExecuteNonQueryAsync(cancellationToken);
                }

                await using var markMigration = new NpgsqlCommand(
                    "INSERT INTO schema_migrations (version) VALUES (4)",
                    connection,
                    transaction);
                await markMigration.ExecuteNonQueryAsync(cancellationToken);
            }

            foreach (var version in catalog.Versions)
            {
                var versionSnapshot = catalog.GetSnapshot(version).GetRawText();
                await using (var template = new NpgsqlCommand(
                    """
                    INSERT INTO interview_templates (template_version, snapshot)
                    VALUES (@version, @snapshot)
                    ON CONFLICT (template_version) DO NOTHING
                    """,
                    connection,
                    transaction))
                {
                    template.Parameters.AddWithValue("version", version);
                    template.Parameters.Add("snapshot", NpgsqlDbType.Jsonb).Value = versionSnapshot;
                    await template.ExecuteNonQueryAsync(cancellationToken);
                }

                foreach (var (itemId, itemJson) in catalog.GetItems(version))
                {
                    await using var item = new NpgsqlCommand(
                        """
                        INSERT INTO interview_template_items (template_version, item_id, item)
                        VALUES (@version, @item_id, @item)
                        ON CONFLICT (template_version, item_id) DO NOTHING
                        """,
                        connection,
                        transaction);
                    item.Parameters.AddWithValue("version", version);
                    item.Parameters.AddWithValue("item_id", itemId);
                    item.Parameters.Add("item", NpgsqlDbType.Jsonb).Value = itemJson;
                    await item.ExecuteNonQueryAsync(cancellationToken);
                }
            }

            await transaction.CommitAsync(cancellationToken);
            initialized = true;
        }
        finally
        {
            initializationLock.Release();
        }
    }

    private static string ReadResource(string resourceName)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Required resource '{resourceName}' is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static bool IsValidOwnerId(string ownerId) =>
        !string.IsNullOrWhiteSpace(ownerId)
        && ownerId.Length <= 255
        && !ownerId.Any(character => char.IsControl(character) || char.IsWhiteSpace(character));
}
