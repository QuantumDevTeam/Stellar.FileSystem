using Stellar.Core.Settings;
using Stellar.Kernel.Configuration;
using Stellar.Kernel.FileSystem;

namespace Stellar.FileSystem;

/// <summary>
/// Tells where the domains of <see cref="Folders"/> lie for an application.
/// </summary>
/// <remarks>
/// <see cref="FileSystemSettings"/> move the assets and the resources: relative to the application, or a full path.
/// </remarks>
public static class EngineMounts
{
    /// <summary>The folder of applications that name no company.</summary>
    public const string DefaultCompany = "Starlet";

    private static DomainMount ReadOnly(FilePath root, string directory)
    {
        return new DomainMount(root.Domain, DomainScheme.Directory, directory,
            new Dictionary<string, string> { ["readonly"] = "true" });
    }

    // A folder nobody asked for may be missing; one asked for by name must be there (Mount throws)
    private static void AddContent(List<DomainMount> mounts, FilePath root, string? folder, string byDefault)
    {
        bool asked = folder is not null;
        string full = Path.GetFullPath(folder ?? byDefault, SystemFolders.App);

        if (asked || Directory.Exists(full))
        {
            mounts.Add(ReadOnly(root, full));
        }
    }

    // One folder, never a path: "..", "a/b" and "C:" must not lead anywhere else
    private static string FolderName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        char[] characters = name.ToCharArray();
        for (int i = 0; i < characters.Length; i++)
        {
            if (characters[i] < ' ' || "\\/:*?\"<>|".Contains(characters[i]))
            {
                characters[i] = '_';
            }
        }

        return new string(characters).Trim(' ', '.');
    }

    private static DomainMount Lazy(FilePath root, string directory)
    {
        return new DomainMount(root.Domain, DomainScheme.Directory, directory,
            new Dictionary<string, string> { ["lazy"] = "true" });
    }

    /// <summary>
    /// Gets the domains to mount for an application, with the settings of its configuration.
    /// </summary>
    /// <param name="configuration">The configuration of the module: what the application is, and the settings.</param>
    /// <returns>The domains, in the order they are mounted.</returns>
    public static IReadOnlyList<DomainMount> Of(RuntimeConfiguration configuration)
    {
        return Of(configuration, OptionReader.Read<FileSystemSettings>(configuration));
    }

    /// <summary>
    /// Gets the domains to mount for an application.
    /// </summary>
    /// <param name="configuration">What the application is: its name and company name the folders of the user.</param>
    /// <param name="settings">Where the assets and the resources are.</param>
    /// <returns>The domains, in the order they are mounted.</returns>
    public static IReadOnlyList<DomainMount> Of(RuntimeConfiguration configuration, FileSystemSettings settings)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(settings);

        List<DomainMount> mounts = [ReadOnly(Folders.App, SystemFolders.App)];
        AddContent(mounts, Folders.Assets, settings.AssetsFolder, "Assets");
        AddContent(mounts, Folders.Resources, settings.ResourcesFolder, "Resources");

        // Without a name all applications would share one folder, or get the whole folder of the user
        string project = FolderName(configuration.ProjectName);
        if (project.Length == 0)
        {
            return mounts;
        }

        string company = FolderName(configuration.CompanyName);
        if (company.Length == 0 || company == "Unknown")
        {
            company = DefaultCompany;
        }

        string own = Path.Combine(company, project);

        mounts.Add(Lazy(Folders.AppData.Roaming, Path.Combine(SystemFolders.AppData.Roaming, own)));
        mounts.Add(Lazy(Folders.AppData.Local, Path.Combine(SystemFolders.AppData.Local, own)));
        mounts.Add(Lazy(Folders.AppData.LocalLow, Path.Combine(SystemFolders.AppData.LocalLow, own)));
        mounts.Add(Lazy(Folders.Temp, Path.Combine(SystemFolders.Temp, own)));
        return mounts;
    }
}
