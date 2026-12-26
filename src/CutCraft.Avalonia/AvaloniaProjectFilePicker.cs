using Avalonia.Controls;
using Avalonia.Platform.Storage;
using CutCraft.Core.Services;

namespace CutCraft.Avalonia;

public sealed class AvaloniaProjectFilePicker : IProjectFilePicker
{
    private readonly TopLevel _topLevel;

    public AvaloniaProjectFilePicker(TopLevel topLevel)
    {
        _topLevel = topLevel ?? throw new ArgumentNullException(nameof(topLevel));
    }

    public async Task<string?> PickOpenProjectFileAsync()
    {
        if (!_topLevel.StorageProvider.CanOpen)
        {
            return null;
        }

        var files = await _topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open CutCraft Project",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("CutCraft Projects")
                {
                    Patterns = ["*.cutcraft", "*.json"]
                },
                new FilePickerFileType("All Files")
                {
                    Patterns = ["*"]
                }
            ]
        });

        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }
}
