using InterviewKit.Bff;
using Npgsql;

namespace InterviewKit.Bff.Tests;

public sealed class PostgresInterviewRepositoryTests
{
    [PostgresFact]
    public async Task OwnershipRepairIsExplicitAtomicAndAudited()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable(
            "INTERVIEW_TEST_CONNECTION_STRING")!;
        var schema = $"interview_test_{Guid.NewGuid():N}";
        await using var admin = NpgsqlDataSource.Create(baseConnectionString);
        await using (var connection = await admin.OpenConnectionAsync())
        await using (var createSchema = new NpgsqlCommand($"CREATE SCHEMA \"{schema}\"", connection))
        {
            await createSchema.ExecuteNonQueryAsync();
        }

        try
        {
            var connectionString = new NpgsqlConnectionStringBuilder(baseConnectionString)
            {
                SearchPath = schema,
            }.ConnectionString;
            await using var dataSource = NpgsqlDataSource.Create(connectionString);
            var repository = new PostgresInterviewRepository(
                dataSource,
                new InterviewCatalog());
            var selected = await repository.CreateAsync(
                "old-subject",
                "Same Candidate",
                "Interviewer",
                default);
            var sameNameButUnselected = await repository.CreateAsync(
                "old-subject",
                "Same Candidate",
                "Interviewer",
                default);
            var unrelatedNewOwnerRecord = await repository.CreateAsync(
                "new-subject",
                "Other Candidate",
                "Interviewer",
                default);

            await using (var connection = await dataSource.OpenConnectionAsync())
            await using (var trigger = new NpgsqlCommand(
                """
                CREATE FUNCTION reject_owner_repair_audit() RETURNS trigger
                LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'audit unavailable';
                END;
                $$;
                CREATE TRIGGER reject_owner_repair_audit
                BEFORE INSERT ON interview_owner_repair_events
                FOR EACH ROW EXECUTE FUNCTION reject_owner_repair_audit();
                """,
                connection))
            {
                await trigger.ExecuteNonQueryAsync();
            }

            await Assert.ThrowsAsync<PostgresException>(() =>
                repository.RepairOwnershipAsync(
                    "old-subject",
                    "new-subject",
                    [selected.Id],
                    "local-admin",
                    default));
            Assert.NotNull(await repository.GetAsync(selected.Id, "old-subject", default));
            Assert.Null(await repository.GetAsync(selected.Id, "new-subject", default));

            await using (var connection = await dataSource.OpenConnectionAsync())
            await using (var dropTrigger = new NpgsqlCommand(
                """
                DROP TRIGGER reject_owner_repair_audit ON interview_owner_repair_events;
                DROP FUNCTION reject_owner_repair_audit();
                """,
                connection))
            {
                await dropTrigger.ExecuteNonQueryAsync();
            }

            await Assert.ThrowsAsync<InterviewOwnershipRepairException>(() =>
                repository.RepairOwnershipAsync(
                    "old-subject",
                    "new-subject",
                    [sameNameButUnselected.Id, Guid.NewGuid()],
                    "local-admin",
                    default));
            Assert.NotNull(await repository.GetAsync(sameNameButUnselected.Id, "old-subject", default));

            var repairId = await repository.RepairOwnershipAsync(
                "old-subject",
                "new-subject",
                [selected.Id],
                "local-admin",
                default);

            Assert.Null(await repository.GetAsync(selected.Id, "old-subject", default));
            Assert.NotNull(await repository.GetAsync(selected.Id, "new-subject", default));
            Assert.NotNull(await repository.GetAsync(sameNameButUnselected.Id, "old-subject", default));
            Assert.Null(await repository.GetAsync(sameNameButUnselected.Id, "new-subject", default));
            Assert.NotNull(await repository.GetAsync(unrelatedNewOwnerRecord.Id, "new-subject", default));
            Assert.Equal(
                [sameNameButUnselected.Id],
                (await repository.ListAsync("old-subject", default)).Select(item => item.Id));
            Assert.Equal(
                2,
                (await repository.ListAsync("new-subject", default)).Count);

            await using var auditConnection = await dataSource.OpenConnectionAsync();
            await using var audit = new NpgsqlCommand(
                """
                SELECT old_owner_id, new_owner_id, interview_ids, performed_by
                FROM interview_owner_repair_events
                WHERE repair_id = @repair_id
                """,
                auditConnection);
            audit.Parameters.AddWithValue("repair_id", repairId);
            await using var reader = await audit.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal("old-subject", reader.GetString(0));
            Assert.Equal("new-subject", reader.GetString(1));
            Assert.Equal([selected.Id], reader.GetFieldValue<Guid[]>(2));
            Assert.Equal("local-admin", reader.GetString(3));
            Assert.False(await reader.ReadAsync());
        }
        finally
        {
            await using var connection = await admin.OpenConnectionAsync();
            await using var dropSchema = new NpgsqlCommand($"DROP SCHEMA \"{schema}\" CASCADE", connection);
            await dropSchema.ExecuteNonQueryAsync();
        }
    }

    [PostgresFact]
    public async Task WritesAreOwnerScopedAtomicAndRevisionChecked()
    {
        var baseConnectionString = Environment.GetEnvironmentVariable(
            "INTERVIEW_TEST_CONNECTION_STRING")!;
        var schema = $"interview_test_{Guid.NewGuid():N}";
        await using var admin = NpgsqlDataSource.Create(baseConnectionString);
        await using (var connection = await admin.OpenConnectionAsync())
        await using (var createSchema = new NpgsqlCommand($"CREATE SCHEMA \"{schema}\"", connection))
        {
            await createSchema.ExecuteNonQueryAsync();
        }

        try
        {
            var connectionString = new NpgsqlConnectionStringBuilder(baseConnectionString)
            {
                SearchPath = schema,
            }.ConnectionString;
            await using var dataSource = NpgsqlDataSource.Create(connectionString);
            var catalog = new InterviewCatalog();
            var clock = new TestTimeProvider(DateTimeOffset.Parse("2026-12-15T12:00:00Z"));
            var repository = new PostgresInterviewRepository(dataSource, catalog, clock);

            var interview = await repository.CreateAsync("owner-1", "Candidate", "Interviewer", default);
            Assert.Empty(await repository.ListAsync("owner-2", default));
            Assert.Null(await repository.GetAsync(interview.Id, "owner-2", default));

            var firstItem = catalog.GetFirstItemId(interview.TemplateVersion);
            var secondItem = catalog.GetItems(interview.TemplateVersion)
                .Select(pair => pair.Key)
                .First(itemId => itemId != firstItem);
            var firstWrite = new SaveInterviewRequest(
                "Candidate",
                "Interviewer",
                firstItem,
                1,
                new Dictionary<string, InterviewAnswer>
                {
                    [firstItem] = new("Original evidence", 4),
                });
            Assert.Equal(
                InterviewUpdateResult.Updated,
                await repository.UpdateAsync(interview.Id, "owner-1", firstWrite, default));
            Assert.Equal(
                InterviewUpdateResult.Conflict,
                await repository.UpdateAsync(interview.Id, "owner-1", firstWrite, default));

            var invalidSecondWrite = firstWrite with
            {
                CandidateName = "Changed name",
                ExpectedRevision = 2,
                Answers = new Dictionary<string, InterviewAnswer>
                {
                    [firstItem] = new("Should roll back", 5),
                    [secondItem] = new("Invalid score", 9),
                },
            };
            await Assert.ThrowsAsync<PostgresException>(
                () => repository.UpdateAsync(interview.Id, "owner-1", invalidSecondWrite, default));

            var saved = await repository.GetAsync(interview.Id, "owner-1", default);
            Assert.Equal(2, saved?.Revision);
            Assert.Equal("Candidate", saved?.CandidateName);
            Assert.Equal("Original evidence", saved?.Answers[firstItem].Notes);

            var restartedRepository = new PostgresInterviewRepository(dataSource, catalog, clock);
            Assert.Single(await restartedRepository.ListAsync("owner-1", default));
            Assert.Equal(
                "Original evidence",
                (await restartedRepository.GetAsync(interview.Id, "owner-1", default))!
                    .Answers[firstItem].Notes);

            var running = await restartedRepository.SetTimerRunningAsync(
                interview.Id,
                "owner-1",
                true,
                default);
            Assert.Equal(3600, running?.RemainingSeconds);
            Assert.True(running?.TimerRunning);
            Assert.Equal(
                InterviewUpdateResult.Updated,
                await restartedRepository.UpdateAsync(
                    interview.Id,
                    "owner-1",
                    new SaveInterviewRequest(
                        "Candidate",
                        "Interviewer",
                        firstItem,
                        2,
                        new Dictionary<string, InterviewAnswer>
                        {
                            [firstItem] = new("Saved while timer runs", 4),
                        }),
                    default));
            clock.Advance(TimeSpan.FromSeconds(17));

            var afterRestart = new PostgresInterviewRepository(dataSource, catalog, clock);
            var disconnectedRead = await afterRestart.GetAsync(interview.Id, "owner-1", default);
            Assert.Equal(3583, disconnectedRead?.RemainingSeconds);
            Assert.True(disconnectedRead?.TimerRunning);
            Assert.Equal(
                3,
                (await afterRestart.GetAsync(interview.Id, "owner-1", default))?.Revision);

            var importId = Guid.NewGuid();
            var previewedAt = clock.GetUtcNow().AddSeconds(-15);
            var import = new ImportInterviewData(
                importId,
                new string('a', 64),
                "Imported Candidate",
                "Interviewer",
                clock.GetUtcNow().AddMinutes(-20),
                firstItem,
                600,
                true,
                previewedAt,
                new Dictionary<string, InterviewAnswer>
                {
                    [firstItem] = new("Imported evidence", 5),
                });
            var imported = await afterRestart.ImportAsync("owner-1", import, default);
            Assert.False(imported.Replayed);
            var importedInterview = Assert.IsType<InterviewDetails>(imported.Interview);
            Assert.Equal(
                "Imported evidence",
                importedInterview.Answers[firstItem].Notes);
            Assert.Null(await afterRestart.GetAsync(importedInterview.Id, "owner-2", default));
            var remainingBeforeRetry = importedInterview.RemainingSeconds;
            var replay = await afterRestart.ImportAsync(
                "owner-1",
                import with
                {
                    CandidateName = "Changed on retry",
                    Answers = new Dictionary<string, InterviewAnswer>
                    {
                        [firstItem] = new("Changed evidence", 1),
                    },
                },
                default);
            Assert.True(replay.Replayed);
            var replayedInterview = Assert.IsType<InterviewDetails>(replay.Interview);
            Assert.Equal(importedInterview.Id, replayedInterview.Id);
            Assert.Equal("Imported Candidate", replayedInterview.CandidateName);
            Assert.Equal("Imported evidence", replayedInterview.Answers[firstItem].Notes);
            Assert.Equal(remainingBeforeRetry, replayedInterview.RemainingSeconds);

            clock.Advance(TimeSpan.FromSeconds(10));
            var continuingImport = await afterRestart.GetAsync(
                importedInterview.Id,
                "owner-1",
                default);
            Assert.Equal(remainingBeforeRetry - 10, continuingImport?.RemainingSeconds);
            Assert.True(continuingImport?.TimerRunning);

            var failedImportId = Guid.NewGuid();
            var invalidImport = import with
            {
                ImportId = failedImportId,
                Answers = new Dictionary<string, InterviewAnswer>
                {
                    [firstItem] = new("Must roll back", 9),
                },
            };
            await Assert.ThrowsAsync<PostgresException>(
                () => afterRestart.ImportAsync("owner-1", invalidImport, default));
            Assert.Equal(2, (await afterRestart.ListAsync("owner-1", default)).Count);
            var recovered = await afterRestart.ImportAsync(
                "owner-1",
                invalidImport with
                {
                    Answers = new Dictionary<string, InterviewAnswer>
                    {
                        [firstItem] = new("Retry succeeded", 3),
                    },
                },
                default);
            Assert.False(recovered.Replayed);
            Assert.Equal(3, (await afterRestart.ListAsync("owner-1", default)).Count);

            var paused = await afterRestart.SetTimerRunningAsync(
                interview.Id,
                "owner-1",
                false,
                default);
            Assert.Equal(3573, paused?.RemainingSeconds);
            Assert.False(paused?.TimerRunning);
            clock.Advance(TimeSpan.FromMinutes(1));
            Assert.Equal(
                3573,
                (await afterRestart.GetAsync(interview.Id, "owner-1", default))?.RemainingSeconds);

            await afterRestart.SetTimerRunningAsync(interview.Id, "owner-1", true, default);
            clock.Advance(TimeSpan.FromSeconds(3573));
            var expired = await afterRestart.GetAsync(interview.Id, "owner-1", default);
            Assert.Equal(0, expired?.RemainingSeconds);
            Assert.False(expired?.TimerRunning);

            var deletionTarget = await afterRestart.CreateAsync(
                "owner-1",
                "Delete candidate",
                "Interviewer",
                default);
            Assert.Equal(
                InterviewUpdateResult.Updated,
                await afterRestart.UpdateAsync(
                    deletionTarget.Id,
                    "owner-1",
                    new SaveInterviewRequest(
                        deletionTarget.CandidateName,
                        deletionTarget.InterviewerName,
                        deletionTarget.ActiveItemId,
                        deletionTarget.Revision,
                        new Dictionary<string, InterviewAnswer>
                        {
                            [deletionTarget.ActiveItemId] = new("Delete with interview", 3),
                        }),
                    default));
            Assert.False(await afterRestart.DeleteAsync(deletionTarget.Id, "owner-2", default));
            Assert.NotNull(await afterRestart.GetAsync(deletionTarget.Id, "owner-1", default));
            Assert.True(await afterRestart.DeleteAsync(deletionTarget.Id, "owner-1", default));
            Assert.Null(await afterRestart.GetAsync(deletionTarget.Id, "owner-1", default));
        }
        finally
        {
            await using var connection = await admin.OpenConnectionAsync();
            await using var dropSchema = new NpgsqlCommand($"DROP SCHEMA \"{schema}\" CASCADE", connection);
            await dropSchema.ExecuteNonQueryAsync();
        }
    }
}

internal sealed class TestTimeProvider(DateTimeOffset now) : TimeProvider
{
    private DateTimeOffset current = now;

    public override DateTimeOffset GetUtcNow() => current;

    public void Advance(TimeSpan duration) => current += duration;
}

public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(
                Environment.GetEnvironmentVariable("INTERVIEW_TEST_CONNECTION_STRING")))
        {
            Skip = "Set INTERVIEW_TEST_CONNECTION_STRING to run PostgreSQL integration tests.";
        }
    }
}
