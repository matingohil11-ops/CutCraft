using CutCraft.Core.Accessibility;
using Xunit;

namespace CutCraft.Core.Tests;

public class HelpContentTests
{
    [Fact]
    public void Shortcuts_AreNotEmpty_AndHaveUniqueKeys()
    {
        Assert.NotEmpty(HelpContent.Shortcuts);
        Assert.All(HelpContent.Shortcuts, s =>
        {
            Assert.False(string.IsNullOrWhiteSpace(s.Keys));
            Assert.False(string.IsNullOrWhiteSpace(s.Action));
        });
        Assert.Equal(HelpContent.Shortcuts.Count, HelpContent.Shortcuts.Select(s => s.Keys).Distinct().Count());
    }

    [Fact]
    public void Shortcuts_IncludeF1ForHelp()
    {
        var f1 = Assert.Single(HelpContent.Shortcuts, s => s.Keys == "F1");
        Assert.Contains("Help", f1.Action, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("F11")]
    [InlineData("Escape")]
    [InlineData("S")]
    [InlineData("I")]
    [InlineData("O")]
    [InlineData("Delete")]
    [InlineData("Ctrl+Z")]
    [InlineData("Ctrl+Y")]
    [InlineData("Ctrl+S")]
    [InlineData("Ctrl+E")]
    [InlineData("Ctrl+O")]
    [InlineData("Ctrl+N")]
    [InlineData("Ctrl+M")]
    [InlineData("Alt+Left")]
    [InlineData("Alt+Right")]
    [InlineData("M")]
    [InlineData("Alt+M")]
    [InlineData("Home")]
    [InlineData("End")]
    [InlineData("P")]
    [InlineData("Shift+P")]
    [InlineData("Ctrl+P")]
    public void Shortcuts_IncludeCoreBindings(string keys)
    {
        Assert.Contains(HelpContent.Shortcuts, s => s.Keys == keys);
    }

    [Fact]
    public void Sections_CoverImportSplitAndExport()
    {
        Assert.Contains(HelpContent.Sections, s => s.Heading.Contains("Import", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(HelpContent.Sections, s => s.Heading.Contains("Split", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(HelpContent.Sections, s => s.Heading.Contains("Export", StringComparison.OrdinalIgnoreCase));
        Assert.All(HelpContent.Sections, s =>
        {
            Assert.False(string.IsNullOrWhiteSpace(s.Heading));
            Assert.False(string.IsNullOrWhiteSpace(s.Body));
        });
    }

    [Fact]
    public void BuildPlainText_ContainsAllSectionsAndShortcuts()
    {
        var text = HelpContent.BuildPlainText();
        Assert.False(string.IsNullOrWhiteSpace(text));
        Assert.Contains(HelpContent.WindowTitle, text);
        foreach (var section in HelpContent.Sections)
        {
            Assert.Contains(section.Heading, text);
            Assert.Contains(section.Body, text);
        }
        foreach (var shortcut in HelpContent.Shortcuts)
        {
            Assert.Contains(shortcut.Keys, text);
            Assert.Contains(shortcut.Action, text);
        }
    }

    [Fact]
    public void BuildPlainText_ExplainsEscapeClosesHelp_AndMentionsScreenReaders()
    {
        var text = HelpContent.BuildPlainText();
        Assert.Contains("Escape", text);
        Assert.Contains("NVDA", text);
    }

    [Fact]
    public void BuildLines_ProducesNonEmptyAccessibleRowsForAllSectionsAndShortcuts()
    {
        var lines = HelpContent.BuildLines();
        Assert.NotEmpty(lines);
        Assert.All(lines, line =>
        {
            Assert.False(string.IsNullOrWhiteSpace(line.Text));
            Assert.False(string.IsNullOrWhiteSpace(line.AccessibleName));
        });

        var shortcutRows = lines.Where(l => l.Kind == HelpLineKind.Shortcut).ToList();
        Assert.Equal(HelpContent.Shortcuts.Count, shortcutRows.Count);
        for (int i = 0; i < HelpContent.Shortcuts.Count; i++)
        {
            Assert.StartsWith(HelpContent.Shortcuts[i].Keys, shortcutRows[i].Text);
        }

        var headingTexts = lines.Where(l => l.Kind == HelpLineKind.Heading).Select(l => l.Text).ToList();
        foreach (var section in HelpContent.Sections)
        {
            Assert.Contains(section.Heading, headingTexts);
        }
        Assert.Contains("Keyboard Shortcuts", headingTexts);
    }
}
