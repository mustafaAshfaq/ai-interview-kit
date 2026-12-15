using InterviewKit.Bff;
using Npgsql;

namespace InterviewKit.Bff.Tests;

public sealed class PostgresInterviewRepositoryTests
{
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

            var paused = await afterRestart.SetTimerRunningAsync(
                interview.Id,
                "owner-1",
                false,
                default);
            Assert.Equal(3583, paused?.RemainingSeconds);
            Assert.False(paused?.TimerRunning);
            clock.Advance(TimeSpan.FromMinutes(1));
            Assert.Equal(
                3583,
                (await afterRestart.GetAsync(interview.Id, "owner-1", default))?.RemainingSeconds);

            await afterRestart.SetTimerRunningAsync(interview.Id, "owner-1", true, default);
            clock.Advance(TimeSpan.FromSeconds(3583));
            var expired = await afterRestart.GetAsync(interview.Id, "owner-1", default);
            Assert.Equal(0, expired?.RemainingSeconds);
            Assert.False(expired?.TimerRunning);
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
