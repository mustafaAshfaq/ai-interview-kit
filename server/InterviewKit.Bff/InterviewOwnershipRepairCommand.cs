using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;

namespace InterviewKit.Bff;

public static class InterviewOwnershipRepairCommand
{
    private const string CommandName = "repair-interview-ownership";

    public static bool IsRequested(string[] args) =>
        args.Length > 0 && string.Equals(args[0], CommandName, StringComparison.Ordinal);

    public static async Task<int> RunAsync(
        string[] args,
        IServiceProvider services,
        TextReader input,
        TextWriter output,
        CancellationToken cancellationToken = default)
    {
        if (!TryParse(args, out var request))
        {
            await output.WriteLineAsync("Invalid repair arguments. See the local ownership-repair instructions.");
            return 2;
        }

        var authorization = services.GetRequiredService<IKeycloakAuthorization>();
        var authorizationResult = await authorization.CheckAsync(
            request.NewSubject,
            cancellationToken);
        if (authorizationResult != AccessCheck.Allowed)
        {
            await output.WriteLineAsync(authorizationResult == AccessCheck.Denied
                ? "The new identity is not an enabled, authorized interview-kit user."
                : "The new identity could not be verified; no ownership was changed.");
            return 3;
        }

        await output.WriteLineAsync($"Verified new identity: {request.NewSubject}");
        await output.WriteLineAsync($"Verified old identity: {request.OldSubject}");
        await output.WriteLineAsync($"Selected interview IDs: {string.Join(", ", request.InterviewIds)}");
        var confirmation = $"TRANSFER {request.NewSubject} {request.InterviewIds.Count}";
        await output.WriteLineAsync($"Type '{confirmation}' to reassign only these records:");
        if (!string.Equals(
                await input.ReadLineAsync(cancellationToken),
                confirmation,
                StringComparison.Ordinal))
        {
            await output.WriteLineAsync("Confirmation did not match; no ownership was changed.");
            return 4;
        }

        authorizationResult = await authorization.CheckAsync(
            request.NewSubject,
            cancellationToken);
        if (authorizationResult != AccessCheck.Allowed)
        {
            await output.WriteLineAsync(
                "The new identity is no longer verified as an enabled, authorized user; no ownership was changed.");
            return 3;
        }

        var actor = Environment.UserName;
        if (string.IsNullOrWhiteSpace(actor))
        {
            await output.WriteLineAsync("The local operator identity is unavailable; no ownership was changed.");
            return 5;
        }

        var repository = services.GetRequiredService<IInterviewRepository>();
        Guid repairId;
        try
        {
            repairId = await repository.RepairOwnershipAsync(
                request.OldSubject,
                request.NewSubject,
                request.InterviewIds,
                actor,
                cancellationToken);
        }
        catch (InterviewOwnershipRepairException exception)
        {
            await output.WriteLineAsync(exception.Message);
            return 6;
        }

        await output.WriteLineAsync(
            $"Ownership repair audit event {repairId:D} recorded for {request.InterviewIds.Count} selected interview(s).");
        return 0;
    }

    private static bool TryParse(string[] args, [NotNullWhen(true)] out RepairRequest? request)
    {
        request = null;
        if (!IsRequested(args))
        {
            return false;
        }

        string? oldSubject = null;
        string? newSubject = null;
        var interviewIds = new List<Guid>();
        var uniqueIds = new HashSet<Guid>();
        for (var index = 1; index < args.Length; index += 2)
        {
            if (index + 1 >= args.Length)
            {
                return false;
            }

            var option = args[index];
            var value = args[index + 1];
            if (value.StartsWith("--", StringComparison.Ordinal))
            {
                return false;
            }

            switch (option)
            {
                case "--verified-old-subject" when oldSubject is null:
                    oldSubject = value;
                    break;
                case "--verified-new-subject" when newSubject is null:
                    newSubject = value;
                    break;
                case "--interview-id":
                    if (!Guid.TryParseExact(value, "D", out var interviewId)
                        || interviewId == Guid.Empty
                        || !uniqueIds.Add(interviewId))
                    {
                        return false;
                    }

                    interviewIds.Add(interviewId);
                    break;
                default:
                    return false;
            }
        }

        if (!IsValidSubject(oldSubject)
            || !IsValidSubject(newSubject)
            || string.Equals(oldSubject, newSubject, StringComparison.Ordinal)
            || interviewIds.Count == 0)
        {
            return false;
        }

        request = new RepairRequest(oldSubject, newSubject, interviewIds);
        return true;
    }

    private static bool IsValidSubject([NotNullWhen(true)] string? subject) =>
        !string.IsNullOrWhiteSpace(subject)
        && subject.Length <= 255
        && !subject.Any(character => char.IsControl(character) || char.IsWhiteSpace(character));

    private sealed record RepairRequest(
        string OldSubject,
        string NewSubject,
        IReadOnlyList<Guid> InterviewIds);
}

public sealed class InterviewOwnershipRepairException(string message) : Exception(message);
