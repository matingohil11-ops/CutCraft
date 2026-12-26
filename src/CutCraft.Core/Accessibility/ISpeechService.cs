namespace CutCraft.Core.Accessibility;

public interface ISpeechService
{
    void Speak(string text, bool interrupt = false);
    void Stop();
}

public sealed class NoOpSpeechService : ISpeechService
{
    public static NoOpSpeechService Instance { get; } = new();

    public void Speak(string text, bool interrupt = false)
    {
    }

    public void Stop()
    {
    }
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
