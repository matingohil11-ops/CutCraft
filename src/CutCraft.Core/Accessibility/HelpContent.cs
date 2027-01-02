namespace CutCraft.Core.Accessibility;

/// <summary>
/// One keyboard shortcut entry shown in the Help window.
/// </summary>
public sealed record HelpShortcut(string Keys, string Action);

/// <summary>
/// One how-to section shown in the Help window.
/// </summary>
public sealed record HelpSection(string Heading, string Body);

public enum HelpLineKind { Heading, Body, Shortcut }

/// <summary>One navigable row in the Help window list.</summary>
public sealed record HelpLine(HelpLineKind Kind, string Text, string AccessibleName);

/// <summary>
/// Static help content for the CutCraft Help window, opened with F1.
/// Lives in Core so the content is testable without WPF and stays in sync
/// with the shortcuts wired in MainWindow.
/// </summary>
public static class HelpContent
{
    public const string WindowTitle = "CutCraft Help";

    /// <summary>The key that opens the Help window from anywhere in the app.</summary>
    public const string OpenGesture = "F1";

    /// <summary>How-to sections: import, split and export basics.</summary>
    public static IReadOnlyList<HelpSection> Sections { get; } = new[]
    {
        new HelpSection(
            "Getting Started: Import Media",
            "1. Activate the \"Import Media Files\" button in the Media Library panel.\n" +
            "2. Choose one or more video, audio, or image files in the file dialog.\n" +
            "3. The files appear in the Media Library list.\n" +
            "4. Select an asset, then use the Audio menu item \"Place Selected Media at Current Position\" " +
            "to add it to the timeline at the playhead."),
        new HelpSection(
            "Split a Clip",
            "1. Move the playhead with the Left and Right arrow keys (or J and L).\n" +
            "2. Select the clip with Alt+Left and Alt+Right.\n" +
            "3. Press S to split the clip at the playhead."),
        new HelpSection(
            "Background Music",
            "1. Press Ctrl+B (or use Audio -> Import Project Background Music) to choose one MP3, WAV, or M4A file.\n" +
            "2. It starts at the beginning of the timeline by default and plays under the whole project.\n" +
            "3. Use the Background Music tab or shortcuts to move (Alt+Shift+Left/Right), trim at playhead (Alt+Shift+I/O), " +
            "adjust volume separately from clip audio (Alt+Shift+Up/Down), mute (Alt+Shift+M), or set fade in and fade out.\n" +
            "4. Press Ctrl+Shift+B at any time to hear the background music position, length, and volume in NVDA.\n" +
            "5. If the video is longer than the music, the remaining tail stays silent."),
        new HelpSection(
            "Export Your Video",
            "1. Press Ctrl+E, or open the File menu and choose \"Export MP4\".\n" +
            "2. Pick a resolution and format preset. \"Match source\" is selected by default so 4K and vertical videos keep their original dimensions. Animated GIF exports remain at 720p.\n" +
            "3. Leave \"Match source frame rate\" checked to keep the original frame rate (for example 60 fps), or uncheck it to export at 30 fps.\n" +
            "4. Choose a Video Quality (CRF) option: Draft (CRF 26, smaller file), Standard (CRF 20, balanced), or High (CRF 18, best quality). MP4 exports use faststart so videos begin playing quickly when streamed or shared.\n" +
            "5. If the preset aspect ratio differs from your first video clip by more than 1 percent, CutCraft announces the mismatch and lets you choose Fit (black bars, default) or Fill (crop edges).\n" +
            "6. Activate \"Browse\" to choose the output file.\n" +
            "7. Activate \"Start Export\" and wait for the progress bar to finish."),
        new HelpSection(
            "Editing by Ear",
            "1. Press Ctrl+Right or Ctrl+Left to jump to the start of the next or previous spoken segment in the active clip. CutCraft runs FFmpeg silencedetect once per clip and caches the results.\n" +
            "2. Press Ctrl+Shift+T to trim the selected clip's head or tail to the nearest silence. Press Ctrl+Z to undo.\n" +
            "3. Each edit action plays its own short, non-overlapping audio cue; directional cues pan left or right.\n" +
            "4. Press Ctrl+Shift+O at any time to hear a spoken project overview (tracks, clips with durations, gaps, markers, captions, total length, and master volume). Press Escape to stop reading it.\n" +
            "5. Press Ctrl+Shift+P at any time (including during playback) to hear the current playhead timecode."),
        new HelpSection(
            "Accessibility",
            "CutCraft is designed for screen readers such as NVDA and JAWS and for keyboard-only use. " +
            "Every action announces what happened, and the status bar at the bottom of the window " +
            "carries the latest announcement. Press Escape to close any open window or overlay, " +
            "including this Help window. Focus returns to where you were before the window opened."),
    };

    /// <summary>All keyboard shortcuts, matching MainWindow input bindings and key handling.</summary>
    public static IReadOnlyList<HelpShortcut> Shortcuts { get; } = new[]
    {
        new HelpShortcut("F1", "Open this Help window"),
        new HelpShortcut("F11", "Toggle full screen mode"),
        new HelpShortcut("Escape", "Close window or overlay / exit full screen"),
        new HelpShortcut("Space or K", "Play or pause the preview"),
        new HelpShortcut("P", "Preview around the cut or playhead (2s before and after; press P again to stop)"),
        new HelpShortcut("Shift+P", "Increase preview-around-cut window by 1 second (up to 10s either side)"),
        new HelpShortcut("Ctrl+P", "Decrease preview-around-cut window by 1 second (down to 1s either side)"),
        new HelpShortcut("J", "Step one frame backward"),
        new HelpShortcut("L", "Step one frame forward"),
        new HelpShortcut("Left / Right", "Step one frame backward or forward"),
        new HelpShortcut("Home", "Jump to the start of the timeline"),
        new HelpShortcut("End", "Jump to the end of the timeline"),
        new HelpShortcut("S", "Split clip at the playhead"),
        new HelpShortcut("I", "Set clip In point at the playhead"),
        new HelpShortcut("O", "Set clip Out point at the playhead"),
        new HelpShortcut("Delete", "Remove the selected clip"),
        new HelpShortcut("Shift+Delete", "Ripple delete the selected clip and close the gap"),
        new HelpShortcut("Alt+G", "Close the gap at the playhead"),
        new HelpShortcut("Alt+R", "Toggle ripple edit mode"),
        new HelpShortcut("N", "Toggle magnetic snapping"),
        new HelpShortcut("M", "Add a marker at the playhead"),
        new HelpShortcut("Alt+M", "Jump to the next marker"),
        new HelpShortcut("Alt+Left", "Select the previous clip"),
        new HelpShortcut("Alt+Right", "Select the next clip"),
        new HelpShortcut("Alt+Up", "Increase selected audio track level (+10%)"),
        new HelpShortcut("Alt+Down", "Decrease selected audio track level (-10%)"),
        new HelpShortcut("Ctrl+Shift+M", "Mute or unmute selected audio track"),
        new HelpShortcut("Ctrl+Shift+O", "Read a spoken overview of the project (Escape stops it)"),
        new HelpShortcut("Ctrl+Shift+P", "Speak the current playhead position (timecode)"),
        new HelpShortcut("Ctrl+Left", "Jump to the start of the previous spoken segment"),
        new HelpShortcut("Ctrl+Right", "Jump to the start of the next spoken segment"),
        new HelpShortcut("Ctrl+Shift+T", "Trim selected clip's head or tail to the nearest silence"),
        new HelpShortcut("Ctrl+R", "Rotate the selected clip 90 degrees"),
        new HelpShortcut("Ctrl+Z", "Undo"),
        new HelpShortcut("Ctrl+Y", "Redo"),
        new HelpShortcut("Ctrl+N", "New project"),
        new HelpShortcut("Ctrl+O", "Open project"),
        new HelpShortcut("Ctrl+S", "Save project"),
        new HelpShortcut("Ctrl+E", "Export video, audio, or GIF"),
        new HelpShortcut("Ctrl+M", "Add music at the current position"),
        new HelpShortcut("Ctrl+B", "Import project background music (MP3, WAV, M4A)"),
        new HelpShortcut("Ctrl+Shift+B", "Announce background music position, length, and volume"),
        new HelpShortcut("Alt+Shift+Up", "Increase background music volume (+10%)"),
        new HelpShortcut("Alt+Shift+Down", "Decrease background music volume (-10%)"),
        new HelpShortcut("Alt+Shift+M", "Mute or unmute background music"),
        new HelpShortcut("Alt+Shift+Left", "Move background music earlier (-0.5s)"),
        new HelpShortcut("Alt+Shift+Right", "Move background music later (+0.5s)"),
        new HelpShortcut("Alt+Shift+I", "Trim background music start at the playhead"),
        new HelpShortcut("Alt+Shift+O", "Trim background music end at the playhead"),
        new HelpShortcut("Alt+Shift+F", "Cycle background music fade in speed (Very Slow, Slow, Medium, Fast)"),
        new HelpShortcut("Alt+Shift+G", "Cycle background music fade out speed (Very Slow, Slow, Medium, Fast)"),
    };

    /// <summary>
    /// Flattens the help content into one navigable row per line, in reading order:
    /// each section heading, its body lines, then "Keyboard Shortcuts" and one row per shortcut.
    /// </summary>
    public static IReadOnlyList<HelpLine> BuildLines()
    {
        var lines = new List<HelpLine>();
        foreach (var section in Sections)
        {
            lines.Add(new HelpLine(HelpLineKind.Heading, section.Heading, $"Section: {section.Heading}"));
            foreach (var bodyLine in section.Body.Split('\n'))
            {
                var text = bodyLine.TrimEnd('\r');
                if (!string.IsNullOrWhiteSpace(text))
                    lines.Add(new HelpLine(HelpLineKind.Body, text, text));
            }
        }

        lines.Add(new HelpLine(HelpLineKind.Heading, "Keyboard Shortcuts", "Section: Keyboard Shortcuts"));
        foreach (var shortcut in Shortcuts)
            lines.Add(new HelpLine(HelpLineKind.Shortcut,
                $"{shortcut.Keys}: {shortcut.Action}",
                $"Shortcut {shortcut.Keys}: {shortcut.Action}"));

        return lines;
    }

    /// <summary>
    /// Renders the full help text for a plain, screen-reader-friendly surface
    /// such as a read-only text box.
    /// </summary>
    public static string BuildPlainText()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(WindowTitle);
        sb.AppendLine("Press Escape to close Help. Focus returns to where you were.");
        sb.AppendLine();
        foreach (var section in Sections)
        {
            sb.AppendLine(section.Heading);
            sb.AppendLine(section.Body);
            sb.AppendLine();
        }
        sb.AppendLine("Keyboard Shortcuts");
        foreach (var shortcut in Shortcuts)
        {
            sb.AppendLine($"{shortcut.Keys}: {shortcut.Action}");
        }
        return sb.ToString();
    }
}
