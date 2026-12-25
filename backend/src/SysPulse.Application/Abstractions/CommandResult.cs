namespace SysPulse.Application.Abstractions;

/// <summary>
/// Outcome status returned by application commands without throwing for expected business conditions.
/// </summary>
public enum CommandStatus
{
    /// <summary>Operation completed successfully.</summary>
    Ok,

    /// <summary>Target resource was not found.</summary>
    NotFound,

    /// <summary>Operation conflicts with the current resource state.</summary>
    Conflict
}

/// <summary>
/// Typed result envelope returned by CQRS command handlers.
/// </summary>
/// <typeparam name="T">Payload type on success.</typeparam>
public sealed record CommandResult<T>(CommandStatus Status, T? Value = default, string? Error = null)
{
    /// <summary>Creates a successful result carrying <paramref name="value"/>.</summary>
    public static CommandResult<T> Success(T value) => new(CommandStatus.Ok, value);

    /// <summary>Creates a not-found result.</summary>
    public static CommandResult<T> NotFound(string error) => new(CommandStatus.NotFound, default, error);

    /// <summary>Creates a conflict result.</summary>
    public static CommandResult<T> Conflict(string error) => new(CommandStatus.Conflict, default, error);
}
