namespace CutCraft.Core.Services;

public interface IProjectFilePicker
{
    Task<string?> PickOpenProjectFileAsync();
}
