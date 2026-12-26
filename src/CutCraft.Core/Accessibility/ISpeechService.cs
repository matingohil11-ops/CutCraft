namespace CutCraft.Core.Accessibility;

public enum SpeechStatus
{
    Spoken,
    Cancelled,
    NotImplemented,
    Unavailable,
    Failed
}

public sealed record SpeechResult(SpeechStatus Status, string? Backend = null, string? Message = null)
{
    public bool Succeeded => Status is SpeechStatus.Spoken or SpeechStatus.Cancelled;

    public static SpeechResult Spoken(string backend) =>
        new(SpeechStatus.Spoken, backend);

    public static SpeechResult Cancelled(string backend) =>
        new(SpeechStatus.Cancelled, backend);

    public static SpeechResult NotImplemented(string reason) =>
        new(SpeechStatus.NotImplemented, "None", reason);

    public static SpeechResult Unavailable(string reason) =>
        new(SpeechStatus.Unavailable, "None", reason);

    public static SpeechResult Failed(string backend, string reason) =>
        new(SpeechStatus.Failed, backend, reason);
}

public interface ISpeechService
{
    SpeechResult Speak(string text, bool interrupt = false);
    SpeechResult Stop();
    string GetActiveBackend() => "Unknown";
}

public sealed class NoOpSpeechService : ISpeechService
{
    public static NoOpSpeechService Instance { get; } = new();

    public SpeechResult Speak(string text, bool interrupt = false) =>
        SpeechResult.NotImplemented("Speech output is not implemented.");

    public SpeechResult Stop() =>
        SpeechResult.NotImplemented("Speech cancellation is not implemented.");

    public string GetActiveBackend() => "None (not implemented)";
}

/// <summary>
/// Explicit Linux stub. Does not pretend to speak and always reports NotImplemented.
/// </summary>
public sealed class LinuxSpeechService : ISpeechService
{
    public static LinuxSpeechService Instance { get; } = new();

    public SpeechResult Speak(string text, bool interrupt = false) =>
        SpeechResult.NotImplemented("Speech output is not implemented on Linux.");

    public SpeechResult Stop() =>
        SpeechResult.NotImplemented("Speech cancellation is not implemented on Linux.");

    public string GetActiveBackend() => "Linux stub (not implemented)";
}

public sealed class SpeechServiceAnnouncer : IAccessibilityAnnouncer
{
    private readonly ISpeechService _speechService;

    public SpeechServiceAnnouncer(ISpeechService speechService)
    {
        _speechService = speechService ?? throw new ArgumentNullException(nameof(speechService));
    }

    public void Announce(string message)
    {
        _speechService.Speak(message);
    }
}
