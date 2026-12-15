using InterviewKit.Bff;

namespace InterviewKit.Bff.Tests;

public sealed class InterviewOwnershipRepairCommandTests(
    BffApplicationFactory factory) : IClassFixture<BffApplicationFactory>
{
    [Fact]
    public async Task RepairsOnlyExplicitlySelectedInterviewsAfterVerifyingNewOwner()
    {
        factory.Interviews.Reset();
        factory.Authorization.Result = AccessCheck.Allowed;
        var first = await factory.Interviews.CreateAsync(
            "old-subject",
            "Same Candidate",
            "Interviewer",
            default);
        var second = await factory.Interviews.CreateAsync(
            "old-subject",
            "Same Candidate",
            "Interviewer",
            default);
        var args = Arguments(first.Id);
        using var confirmation = new StringReader($"TRANSFER new-subject 1{Environment.NewLine}");
        using var output = new StringWriter();

        var exitCode = await InterviewOwnershipRepairCommand.RunAsync(
            args,
            factory.Services,
            confirmation,
            output);

        Assert.Equal(0, exitCode);
        Assert.DoesNotContain(
            await factory.Interviews.ListAsync("old-subject", default),
            item => item.Id == first.Id);
        Assert.Contains(
            await factory.Interviews.ListAsync("old-subject", default),
            item => item.Id == second.Id);
        Assert.Contains(
            await factory.Interviews.ListAsync("new-subject", default),
            item => item.Id == first.Id);
        Assert.DoesNotContain(
            await factory.Interviews.ListAsync("new-subject", default),
            item => item.Id == second.Id);
        Assert.Contains("audit event", output.ToString(), StringComparison.OrdinalIgnoreCase);
        var audit = Assert.Single(factory.Interviews.OwnershipRepairs);
        Assert.Equal("old-subject", audit.OldOwner);
        Assert.Equal("new-subject", audit.NewOwner);
        Assert.Equal([first.Id], audit.InterviewIds);
        Assert.False(string.IsNullOrWhiteSpace(audit.PerformedBy));
    }

    [Fact]
    public async Task DoesNotRepairWhenNewIdentityIsNotAuthorized()
    {
        factory.Interviews.Reset();
        factory.Authorization.Result = AccessCheck.Denied;
        var interview = await factory.Interviews.CreateAsync(
            "old-subject",
            "Candidate",
            "Interviewer",
            default);
        using var confirmation = new StringReader($"TRANSFER new-subject 1{Environment.NewLine}");
        using var output = new StringWriter();

        var exitCode = await InterviewOwnershipRepairCommand.RunAsync(
            Arguments(interview.Id),
            factory.Services,
            confirmation,
            output);

        Assert.NotEqual(0, exitCode);
        Assert.Contains(
            await factory.Interviews.ListAsync("old-subject", default),
            item => item.Id == interview.Id);
        Assert.Empty(await factory.Interviews.ListAsync("new-subject", default));
    }

    [Fact]
    public async Task RechecksNewIdentityAfterExplicitConfirmation()
    {
        factory.Interviews.Reset();
        factory.Authorization.NextResults.Clear();
        factory.Authorization.NextResults.Enqueue(AccessCheck.Allowed);
        factory.Authorization.NextResults.Enqueue(AccessCheck.Denied);
        var interview = await factory.Interviews.CreateAsync(
            "old-subject",
            "Candidate",
            "Interviewer",
            default);
        using var confirmation = new StringReader($"TRANSFER new-subject 1{Environment.NewLine}");
        using var output = new StringWriter();

        var exitCode = await InterviewOwnershipRepairCommand.RunAsync(
            Arguments(interview.Id),
            factory.Services,
            confirmation,
            output);

        Assert.NotEqual(0, exitCode);
        Assert.Contains(
            await factory.Interviews.ListAsync("old-subject", default),
            item => item.Id == interview.Id);
        Assert.Contains("no ownership was changed", output.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("same-owner")]
    [InlineData("whitespace")]
    [InlineData("duplicate-interview")]
    [InlineData("invalid-interview")]
    public async Task RejectsInvalidOrAmbiguousRepairIdentifiers(string invalidCase)
    {
        factory.Interviews.Reset();
        factory.Authorization.Result = AccessCheck.Allowed;
        var id = Guid.NewGuid();
        var args = Arguments(id);
        switch (invalidCase)
        {
            case "same-owner":
                args[4] = "old-subject";
                break;
            case "whitespace":
                args[2] = " old-subject";
                break;
            case "duplicate-interview":
                args = [.. args, "--interview-id", id.ToString("D")];
                break;
            case "invalid-interview":
                args[^1] = "not-a-guid";
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(invalidCase));
        }
        using var confirmation = new StringReader("TRANSFER new-subject 1");
        using var output = new StringWriter();

        var exitCode = await InterviewOwnershipRepairCommand.RunAsync(
            args,
            factory.Services,
            confirmation,
            output);

        Assert.NotEqual(0, exitCode);
        Assert.Contains("invalid", output.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RequiresExactInteractiveConfirmation()
    {
        factory.Interviews.Reset();
        factory.Authorization.Result = AccessCheck.Allowed;
        var interview = await factory.Interviews.CreateAsync(
            "old-subject",
            "Candidate",
            "Interviewer",
            default);
        using var confirmation = new StringReader($"TRANSFER old-subject 1{Environment.NewLine}");
        using var output = new StringWriter();

        var exitCode = await InterviewOwnershipRepairCommand.RunAsync(
            Arguments(interview.Id),
            factory.Services,
            confirmation,
            output);

        Assert.NotEqual(0, exitCode);
        Assert.Contains(
            await factory.Interviews.ListAsync("old-subject", default),
            item => item.Id == interview.Id);
    }

    private static string[] Arguments(Guid interviewId) =>
    [
        "repair-interview-ownership",
        "--verified-old-subject",
        "old-subject",
        "--verified-new-subject",
        "new-subject",
        "--interview-id",
        interviewId.ToString("D"),
    ];
}
