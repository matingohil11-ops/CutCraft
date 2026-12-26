using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using CutCraft.Core.Diagnostics;

namespace CutCraft.Core.Accessibility;

public interface INvdaClient
{
    bool IsRunning();
    bool SpeakText(string text);
    bool CancelSpeech();
}

public interface ISapiVoice
{
    bool IsAvailable();
    bool Speak(string text, bool interrupt);
    bool Cancel();
}

/// <summary>
/// Windows P/Invoke wrapper for nvdaControllerClient (nvdaController_testIfRunning /
/// nvdaController_speakText / nvdaController_cancelSpeech).
/// Resolves the DLL directly from AppContext.BaseDirectory without requiring PATH.
/// Returns false cleanly when the client DLL is absent or NVDA is not running.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class NvdaControllerClient : INvdaClient
{
    private const string Dll64 = "nvdaControllerClient64.dll";
    private const string Dll32 = "nvdaControllerClient32.dll";

    static NvdaControllerClient()
    {
        try
        {
            NativeLibrary.SetDllImportResolver(typeof(NvdaControllerClient).Assembly, ResolveNvdaLibrary);
        }
        catch (InvalidOperationException)
        {
            // Resolver already registered for this assembly.
        }
    }

    private static IntPtr ResolveNvdaLibrary(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!string.Equals(libraryName, Dll64, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(libraryName, Dll32, StringComparison.OrdinalIgnoreCase))
        {
            return IntPtr.Zero;
        }

        var localPath = Path.Combine(AppContext.BaseDirectory, libraryName);
        if (File.Exists(localPath) && NativeLibrary.TryLoad(localPath, out var handle))
        {
            return handle;
        }

        return IntPtr.Zero;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    [DllImport(Dll64, EntryPoint = "nvdaController_testIfRunning", CallingConvention = CallingConvention.StdCall)]
    private static extern int TestIfRunning64();

    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    [DllImport(Dll64, EntryPoint = "nvdaController_speakText", CharSet = CharSet.Unicode, CallingConvention = CallingConvention.StdCall)]
    private static extern int SpeakText64([MarshalAs(UnmanagedType.LPWStr)] string text);

    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    [DllImport(Dll64, EntryPoint = "nvdaController_cancelSpeech", CallingConvention = CallingConvention.StdCall)]
    private static extern int CancelSpeech64();

    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    [DllImport(Dll32, EntryPoint = "nvdaController_testIfRunning", CallingConvention = CallingConvention.StdCall)]
    private static extern int TestIfRunning32();

    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    [DllImport(Dll32, EntryPoint = "nvdaController_speakText", CharSet = CharSet.Unicode, CallingConvention = CallingConvention.StdCall)]
    private static extern int SpeakText32([MarshalAs(UnmanagedType.LPWStr)] string text);

    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    [DllImport(Dll32, EntryPoint = "nvdaController_cancelSpeech", CallingConvention = CallingConvention.StdCall)]
    private static extern int CancelSpeech32();

    public bool IsRunning()
    {
        try
        {
            int status = Environment.Is64BitProcess ? TestIfRunning64() : TestIfRunning32();
            if (status != 0)
            {
                CrashLogger.LogWarning($"[Speech] nvdaController_testIfRunning returned {status}");
            }
            return status == 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            CrashLogger.LogWarning($"[Speech] NVDA controller client load failed: {ex.Message}");
            return false;
        }
    }

    public bool SpeakText(string text)
    {
        try
        {
            int status = Environment.Is64BitProcess ? SpeakText64(text) : SpeakText32(text);
            if (status != 0)
            {
                CrashLogger.LogWarning($"[Speech] nvdaController_speakText returned {status}");
            }
            return status == 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            CrashLogger.LogWarning($"[Speech] NVDA controller client load failed: {ex.Message}");
            return false;
        }
    }

    public bool CancelSpeech()
    {
        try
        {
            int status = Environment.Is64BitProcess ? CancelSpeech64() : CancelSpeech32();
            if (status != 0)
            {
                CrashLogger.LogWarning($"[Speech] nvdaController_cancelSpeech returned {status}");
            }
            return status == 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            CrashLogger.LogWarning($"[Speech] NVDA controller client load failed: {ex.Message}");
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

    public bool IsAvailable()
    {
        lock (_gate)
        {
            if (_voice != null)
            {
                return true;
            }

            if (_initFailed)
            {
                return false;
            }

            try
            {
                return Type.GetTypeFromProgID("SAPI.SpVoice") != null;
            }
            catch
            {
                return false;
            }
        }
    }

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

    public string GetActiveBackend()
    {
        if (_nvdaClient.IsRunning())
        {
            return "NVDA";
        }

        if (_sapiVoice.IsAvailable())
        {
            return "SAPI";
        }

        return "None (neither NVDA nor SAPI available)";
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
