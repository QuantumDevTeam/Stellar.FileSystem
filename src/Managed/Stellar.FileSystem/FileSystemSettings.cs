using Stellar.Kernel.Settings;

namespace Stellar.FileSystem;

/// <summary>
/// The settings of the file system: the <c>Runtime</c> section of <c>Stellar.FileSystem.stellar.project</c>, baked into
/// the module, or what the game gives this module (<c>"Stellar.FileSystem:AssetsFolder": "Content"</c> in its
/// <c>Runtime</c>, or <c>--stellar:Stellar.FileSystem:AssetsFolder=Content</c>).
/// </summary>
/// <remarks>A folder is relative to the application, or a full path. A folder nobody named may be missing; one named
/// must be there.</remarks>
public sealed class FileSystemSettings
    : OptionSet
{
    /// <summary>
    /// Gets the folder of <c>assets://</c>; <c>Assets</c> of the application when none is given.
    /// </summary>
    [Option(Description = "The folder of assets://, relative to the application or full")]
    public string? AssetsFolder { get; } = null;

    /// <summary>
    /// Gets the folder of <c>resources://</c>; <c>Resources</c> of the application when none is given.
    /// </summary>
    [Option(Description = "The folder of resources://, relative to the application or full")]
    public string? ResourcesFolder { get; } = null;
}
