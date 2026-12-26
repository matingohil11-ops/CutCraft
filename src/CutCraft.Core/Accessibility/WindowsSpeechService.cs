using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using CutCraft.Core.Diagnostics;

namespace CutCraft.Core.Accessibility;

public interface INvdaClient
{
    bool SpeakText(string text);
    bool CancelSpeech();
}

public interface ISapiVoice
{
    bool Speak(string text, bool interrupt);
    bool Cancel();
}

/// <summary>
/// Windows P/Invoke wrapper for nvdaControllerClient (nvdaController_speakText / nvdaController_cancelSpeech).
/// Returns false cleanly when the client DLL is absent or NVDA is not running.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class NvdaControllerClient : INvdaClient
{
    private const string Dll64 = "nvdaControllerClient64.dll";
    private const string Dll32 = "nvdaControllerClient32.dll";

    [DllImport(Dll64, EntryPoint = "nvdaController_speakText", CharSet = CharSet.Unicode, CallingConvention = CallingConvention.StdCall)]
    private static extern int SpeakText64([MarshalAs(UnmanagedType.LPWStr)] string text);

    [DllImport(Dll64, EntryPoint = "nvdaController_cancelSpeech", CallingConvention = CallingConvention.StdCall)]
    private static extern int CancelSpeech64();

    [DllImport(Dll32, EntryPoint = "nvdaController_speakText", CharSet = CharSet.Unicode, CallingConvention = CallingConvention.StdCall)]
    private static extern int SpeakText32([MarshalAs(UnmanagedType.LPWStr)] string text);

    [DllImport(Dll32, EntryPoint = "nvdaController_cancelSpeech", CallingConvention = CallingConvention.StdCall)]
    private static extern int CancelSpeech32();

    public bool SpeakText(string text)
    {
        try
        {
            int status = Environment.Is64BitProcess ? SpeakText64(text) : SpeakText32(text);
            return status == 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    public bool CancelSpeech()
    {
        try
        {
            int status = Environment.Is64BitProcess ? CancelSpeech64() : CancelSpeech32();
            return status == 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            return false;
        }
    }
}

/// <summary>
/// Late-bound Windows SAPI (SAPI.SpVoice) fallback when NVDA is unavailable.
/// Avoids any extra NuGet dependency so non-Windows builds remain clean.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class SapiSpVoice : ISapiVoice
{
    private const int SvsFlagsAsync = 1;
    private const int SvsfPurgeBeforeSpeak = 2;

    private readonly object _gate = new();
    private object? _voice;
    private bool _initFailed;

    public bool Speak(string text, bool interrupt)
    {
        var voice = GetOrCreateVoice();
        if (voice == null)
        {
            return false;
        }

        try
        {
            int flags = interrupt ? (SvsFlagsAsync | SvsfPurgeBeforeSpeak) : SvsFlagsAsync;
            voice.GetType().InvokeMember(
                "Speak",
                BindingFlags.InvokeMethod,
                binder: null,
                target: voice,
                args: [text, flags]);
            return true;
        }
        catch (Exception ex)
        {
            CrashLogger.LogWarning($"[Speech] SAPI Speak failed: {ex.Message}");
            return false;
        }
    }

    public bool Cancel()
    {
        object? voice;
        lock (_gate)
        {
            voice = _voice;
        }

        if (voice == null)
        {
            return false;
        }

        try
        {
            voice.GetType().InvokeMember(
                "Speak",
                BindingFlags.InvokeMethod,
                binder: null,
                target: voice,
                args: [string.Empty, SvsfPurgeBeforeSpeak]);
            return true;
        }
        catch (Exception ex)
        {
            CrashLogger.LogWarning($"[Speech] SAPI Cancel failed: {ex.Message}");
            return false;
        }
    }

    private object? GetOrCreateVoice()
    {
        lock (_gate)
        {
            if (_voice != null)
            {
                return _voice;
            }

            if (_initFailed)
            {
                return null;
            }

            try
            {
                var progIdType = Type.GetTypeFromProgID("SAPI.SpVoice");
                if (progIdType == null)
                {
                    _initFailed = true;
                    return null;
                }

                _voice = Activator.CreateInstance(progIdType);
                if (_voice == null)
                {
                    _initFailed = true;
                }
                return _voice;
            }
            catch (Exception ex)
            {
                _initFailed = true;
                CrashLogger.LogWarning($"[Speech] Failed to initialize SAPI.SpVoice: {ex.Message}");
                return null;
            }
        }
    }
}

/// <summary>
/// Windows speech service: prefers NVDA via nvdaControllerClient and falls back to SAPI when NVDA is not running.
/// </summary>
public sealed class WindowsSpeechService : ISpeechService
{
    private readonly INvdaClient _nvdaClient;
    private readonly ISapiVoice _sapiVoice;
    private bool _sapiUsed;

    [SupportedOSPlatform("windows")]
    public WindowsSpeechService()
        : this(new NvdaControllerClient(), new SapiSpVoice())
    {
    }

    public WindowsSpeechService(INvdaClient nvdaClient, ISapiVoice sapiVoice)
    {
        _nvdaClient = nvdaClient ?? throw new ArgumentNullException(nameof(nvdaClient));
        _sapiVoice = sapiVoice ?? throw new ArgumentNullException(nameof(sapiVoice));
    }

    public SpeechResult Speak(string text, bool interrupt = false)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return SpeechResult.Unavailable("No text to speak.");
        }

        if (interrupt)
        {
            _nvdaClient.CancelSpeech();
            if (_sapiUsed)
            {
                _sapiVoice.Cancel();
            }
        }

        if (_nvdaClient.SpeakText(text))
        {
            return SpeechResult.Spoken("NVDA");
        }

        if (_sapiVoice.Speak(text, interrupt))
        {
            _sapiUsed = true;
            return SpeechResult.Spoken("SAPI");
        }

        return SpeechResult.Unavailable("Neither NVDA nor Windows SAPI is available to speak.");
    }

    public SpeechResult Stop()
    {
        bool nvdaStopped = _nvdaClient.CancelSpeech();
        bool sapiStopped = _sapiUsed && _sapiVoice.Cancel();

        if (nvdaStopped)
        {
            return SpeechResult.Cancelled("NVDA");
        }

        if (sapiStopped)
        {
            return SpeechResult.Cancelled("SAPI");
        }

        return SpeechResult.Unavailable("No active speech backend was available to cancel.");
    }
}

public static class PlatformSpeechServiceFactory
{
    public static ISpeechService Create()
    {
        if (OperatingSystem.IsWindows())
        {
            return new WindowsSpeechService();
        }

        return LinuxSpeechService.Instance;
    }
}
