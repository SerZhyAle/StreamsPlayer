namespace StreamsPlayer.Core;

/// <summary>
/// Outcome of invoking the desktop native Simple MAPI composer.
/// </summary>
public enum NativeMailOutcome
{
    Sent,
    Cancelled,
    Unavailable
}

/// <summary>
/// Next step selected after the user responds to the pre-send review and native composer
/// (DIAGNOSTIC-REPORT 0.16 invariants 3 and 4).
/// </summary>
public enum DiagnosticHandoffAction
{
    Completed,
    DiscardedOnCancel,
    FallbackWithMailto,
    FallbackPathOnly
}

/// <summary>
/// Pure policy for the desktop native non-network send-logs handoff ladder
/// (DIAGNOSTIC-REPORT 0.16 invariants 3 and 4): Simple MAPI -> clipboard + reveal + handler-checked mailto,
/// skipping blind mailto when no handler is registered, and discarding temporary archives on cancel.
/// </summary>
public static class DiagnosticMailHandoff
{
    public const int MapiSuccess = 0;
    public const int MapiUserAbort = 1;
    public const int MapiNotSupported = 26;

    public static NativeMailOutcome ClassifyMapiResult(int returnCode) => returnCode switch
    {
        MapiSuccess => NativeMailOutcome.Sent,
        MapiUserAbort => NativeMailOutcome.Cancelled,
        _ => NativeMailOutcome.Unavailable
    };

    public static DiagnosticHandoffAction DecideAfterReview(
        bool confirmed,
        NativeMailOutcome nativeOutcome,
        bool mailHandlerRegistered)
    {
        if (!confirmed)
        {
            return DiagnosticHandoffAction.DiscardedOnCancel;
        }

        return nativeOutcome switch
        {
            NativeMailOutcome.Sent => DiagnosticHandoffAction.Completed,
            NativeMailOutcome.Cancelled => DiagnosticHandoffAction.DiscardedOnCancel,
            _ => mailHandlerRegistered
                ? DiagnosticHandoffAction.FallbackWithMailto
                : DiagnosticHandoffAction.FallbackPathOnly
        };
    }

    /// <summary>
    /// Determines whether Windows has a usable mailto handler from shell association and registry facts.
    /// Any valid indicator (current-user ProgId, existing associated executable, existing command target,
    /// or registered MAPI mail client) authorizes a mailto fallback; otherwise blind mailto is skipped.
    /// </summary>
    public static bool IsMailHandlerRegistered(
        string? userChoiceProgId,
        string? assocExecutable,
        string? openCommand,
        IEnumerable<string>? mapiClientNames,
        Func<string, bool> fileExists)
    {
        ArgumentNullException.ThrowIfNull(fileExists);

        if (!string.IsNullOrWhiteSpace(userChoiceProgId))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(assocExecutable) && fileExists(assocExecutable.Trim()))
        {
            return true;
        }

        var program = ExtractProgramFromCommand(openCommand);
        if (program.Length > 0 && fileExists(program))
        {
            return true;
        }

        if (mapiClientNames is not null)
        {
            foreach (var name in mapiClientNames)
            {
                if (!string.IsNullOrWhiteSpace(name))
                {
                    return true;
                }
            }
        }

        return false;
    }

    public static string ExtractProgramFromCommand(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return string.Empty;
        }

        var trimmed = command.Trim();
        string program;
        if (trimmed[0] == '"')
        {
            var closing = trimmed.IndexOf('"', 1);
            program = closing > 1 ? trimmed[1..closing] : trimmed[1..];
        }
        else
        {
            var space = trimmed.IndexOf(' ');
            program = space > 0 ? trimmed[..space] : trimmed;
        }

        var cleaned = program.Trim();
        return cleaned.Length == 0 ? string.Empty : Environment.ExpandEnvironmentVariables(cleaned);
    }
}
