namespace Dishonored.Archipelago;

/// <summary>
/// The client's console log. Every line starts with the time, so it can be matched with what happened in the game.
/// All logging goes through here, so moving to a log file or <c>Microsoft.Extensions.Logging</c> later changes only this file.
/// </summary>
public static class Log
{
    /// <summary>Normal progress, such as an item given.</summary>
    public static void Info(string message) => Write("", message);

    /// <summary>Something went wrong but the client carries on, such as a grant to retry later.</summary>
    public static void Warning(string message) => Write("WARN ", message);

    /// <summary>Something the client cannot recover from by itself, or a bug.</summary>
    public static void Error(string message) => Write("ERROR ", message);

    /// <summary>The first 8 characters of a save marker, enough to tell markers apart in the log. "none" for no marker.</summary>
    public static string Short(Guid? marker) => marker?.ToString("N")[..8] ?? "none";

    private static void Write(string level, string message) =>
        Console.WriteLine($"{DateTime.Now:HH:mm:ss} {level}{message}");
}
