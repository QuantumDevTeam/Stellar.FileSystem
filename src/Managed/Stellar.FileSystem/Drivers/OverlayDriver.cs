using Stellar.Core.Quantization;
using Stellar.FileSystem.Domains;
using Stellar.Kernel.FileSystem;

namespace Stellar.FileSystem.Drivers;

/// <summary>
/// Mounts several domains as layers of one (<c>overlay</c>): the source names them, first wins, such as
/// <c>mods,dlc,base</c>.
/// </summary>
/// <remarks>
/// <para>A file is read from the first layer that has it; listings merge the layers, the first entry of a path
/// wins. The layers are looked up on each call, so a layer mounted later, or remounted, takes part at once, and a
/// layer not mounted is skipped. Watches cover the layers mounted when the watch starts.</para>
/// <para>The option <c>write=&lt;layer&gt;</c> sends writes to that layer; without it the overlay is read-only. A
/// file of a lower layer opened to be changed is first copied up to it. A delete removes the copy of the write
/// layer only: the file of a lower layer shows again.</para>
/// </remarks>
public sealed class OverlayDriver()
    : Quant<MetaQuant>(new MetaQuant()), IFileDriver
{
    /// <inheritdoc/>
    public DomainScheme Scheme => DomainScheme.Overlay;

    /// <inheritdoc/>
    public IDomain Mount(DomainMount mount, IFileSystem fileSystem)
    {
        return new OverlayDomain(mount, fileSystem);
    }
}

internal sealed class OverlayDomain
    : DomainBase
{
    private readonly string[] _layers;
    private readonly string? _writeLayer;

    private readonly SemaphoreSlim _copying = new(1, 1);

    private static DomainCapabilities CapabilitiesOf(DomainMount mount)
    {
        DomainCapabilities capabilities = DomainCapabilities.Read
                                          | DomainCapabilities.Enumerate
                                          | DomainCapabilities.Watch
                                          | DomainCapabilities.RandomAccess
                                          | DomainCapabilities.Memory;
        return mount.Options?.ContainsKey("write") == true
            ? capabilities | DomainCapabilities.Write | DomainCapabilities.AtomicWrite
            : capabilities;
    }

    public OverlayDomain(DomainMount mount, IFileSystem fileSystem)
        : base(mount, fileSystem, CapabilitiesOf(mount))
    {
        _layers =
        [
            .. (mount.Source ?? string.Empty)
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(layer => FileSystemNames.NormalizeName(layer, nameof(mount)))
            .Distinct(StringComparer.Ordinal)
        ];

        if (_layers.Length == 0)
        {
            throw new ArgumentException(
                $"The overlay '{Name}' names no layers: " + $"expected a source such as mods,base", nameof(mount));
        }

        if (_layers.Contains(Name))
        {
            throw new ArgumentException($"The overlay '{Name}' cannot be a layer of itself", nameof(mount));
        }

        if (!Options.TryGetValue("write", out string? write))
        {
            return;
        }

        _writeLayer = FileSystemNames.NormalizeName(write, nameof(mount));
        if (!_layers.Contains(_writeLayer))
        {
            throw new ArgumentException($"The write layer '{write}' " + $"is not a layer of the overlay '{Name}'",
                nameof(mount));
        }
    }

    private IEnumerable<IDomain> Layers()
    {
        foreach (string name in _layers)
        {
            if (FileSystem.Domains.TryGet(name, out IDomain? layer))
            {
                yield return layer;
            }
        }
    }

    private IDomain WriteLayer()
    {
        return _writeLayer is not null && FileSystem.Domains.TryGet(_writeLayer, out IDomain? layer)
            ? layer
            : throw new InvalidOperationException(
                $"The write layer '{_writeLayer}' of the overlay '{Name}' is not mounted");
    }

    // The write layer gets its own copy of a file of a lower layer before changing it
    private void CopyUp(string path, IDomain layer, bool optional = false)
    {
        IDomain? lower = Layers().FirstOrDefault(l => !ReferenceEquals(l, layer) && l.Exists(path));
        if (lower is null)
        {
            if (optional)
            {
                return;
            }

            throw NotFound(path);
        }

        if (lower.TryGetEntry(path, out FileEntry entry) && entry.IsDirectory)
        {
            throw Unsupported("change a directory of a lower layer");
        }

        bool atomic = (layer.Capabilities & DomainCapabilities.AtomicWrite) != 0;
        using Stream source = lower.Open(path, FileOpenOptions.Read);
        using Stream target = layer.Open(path, atomic ? FileOpenOptions.Replace : FileOpenOptions.Write);
        source.CopyTo(target);
    }

    private IDomain WriteLayerFor(string path, FileOpenOptions options)
    {
        IDomain layer = WriteLayer();
        if (options.Mode is FileMode.Open or FileMode.OpenOrCreate or FileMode.Append && !layer.Exists(path))
        {
            CopyUpOnce(path, layer, true);
        }

        return layer;
    }

    private void CopyUpOnce(string path, IDomain layer, bool optional = false)
    {
        _copying.Wait();
        try
        {
            if (!layer.Exists(path))
            {
                CopyUp(path, layer, optional);
            }
        }
        finally
        {
            _copying.Release();
        }
    }

    private async ValueTask<Stream> OpenForWriteAsync(
        string path, FileOpenOptions options,
        CancellationToken cancellationToken)
    {
        IDomain layer = WriteLayer();
        if (options.Mode is FileMode.Open or FileMode.OpenOrCreate or FileMode.Append && !layer.Exists(path))
        {
            await Task.Run(() => CopyUpOnce(path, layer, true), cancellationToken).ConfigureAwait(false);
        }

        return await layer.OpenAsync(path, options, cancellationToken).ConfigureAwait(false);
    }

    private IDomain ReadLayerOf(string path)
    {
        return Layers().FirstOrDefault(layer => layer.Exists(path)) ?? throw NotFound(path);
    }

    private sealed class Watches(List<IDisposable> watches)
        : IDisposable
    {
        public void Dispose()
        {
            foreach (IDisposable watch in watches)
            {
                watch.Dispose();
            }
        }
    }

    private sealed class Renamed(FilePath path, IRandomAccessFile file)
        : IRandomAccessFile
    {
        public FilePath Path { get; } = path;

        public long Length => file.Length;

        public int Read(long offset, Span<byte> buffer)
        {
            return file.Read(offset, buffer);
        }

        public ValueTask<int> ReadAsync(
            long offset, Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            return file.ReadAsync(offset, buffer, cancellationToken);
        }

        public void Dispose()
        {
            file.Dispose();
        }
    }

    protected override bool ExistsCore(string path)
    {
        return Layers().Any(layer => layer.Exists(path));
    }

    protected override bool TryGetEntryCore(string path, out FileEntry entry)
    {
        foreach (IDomain layer in Layers())
        {
            if (!layer.TryGetEntry(path, out entry))
            {
                continue;
            }

            entry = entry with { Path = entry.Path.WithDomain(Name) };
            return true;
        }

        entry = default;
        return false;
    }

    protected override IEnumerable<FileEntry> EnumerateCore(string directory, string pattern, bool recursive)
    {
        IDomain[] layers =
        [
            .. Layers()
                .Where(layer => layer.TryGetEntry(directory, out FileEntry entry) && entry.IsDirectory)
        ];
        if (layers.Length == 0)
        {
            throw DirectoryNotFound(directory);
        }

        return Merge();

        IEnumerable<FileEntry> Merge()
        {
            HashSet<string> seen = new(StringComparer.Ordinal);
            foreach (IDomain layer in layers)
            foreach (FileEntry entry in layer.Enumerate(directory, pattern, recursive))
            {
                if (seen.Add(entry.Path.Value))
                {
                    yield return entry with { Path = entry.Path.WithDomain(Name) };
                }
            }
        }
    }

    protected override Stream OpenCore(string path, FileOpenOptions options)
    {
        return options.Writes
            ? WriteLayerFor(path, options).Open(path, options)
            : ReadLayerOf(path).Open(path, options);
    }

    protected override ValueTask<Stream> OpenAsyncCore(
        string path, FileOpenOptions options,
        CancellationToken cancellationToken)
    {
        return options.Writes
            ? OpenForWriteAsync(path, options, cancellationToken)
            : ReadLayerOf(path).OpenAsync(path, options, cancellationToken);
    }

    protected override IRandomAccessFile OpenRandomAccessCore(string path)
    {
        return new Renamed(PathOf(path), ReadLayerOf(path).OpenRandomAccess(path));
    }

    protected override bool TryGetMemoryCore(string path, out ReadOnlyMemory<byte> data)
    {
        data = default;
        IDomain? layer = Layers().FirstOrDefault(l => l.Exists(path));
        return layer is not null && layer.TryGetMemory(path, out data);
    }

    protected override void CreateDirectoryCore(string path)
    {
        WriteLayer().CreateDirectory(path);
    }

    protected override bool DeleteCore(string path, bool recursive)
    {
        return WriteLayer().Delete(path, recursive);
    }

    protected override void MoveCore(string source, string destination, bool overwrite)
    {
        IDomain layer = WriteLayer();
        if (!layer.Exists(source))
        {
            CopyUpOnce(source, layer);
        }

        layer.Move(source, destination, overwrite);
    }

    protected override IDisposable WatchCore(string directory, bool recursive, Action<FileChange> handler)
    {
        List<IDisposable> watches = [];
        foreach (IDomain layer in Layers())
        {
            if ((layer.Capabilities & DomainCapabilities.Watch) == 0)
            {
                continue;
            }

            if (!layer.TryGetEntry(directory, out FileEntry entry) || !entry.IsDirectory)
            {
                continue;
            }

            watches.Add(layer.Watch(directory, recursive, change => handler(change with
            {
                Path = change.Path.IsEmpty ? change.Path : change.Path.WithDomain(Name),
                OldPath = change.OldPath.IsEmpty ? change.OldPath : change.OldPath.WithDomain(Name)
            })));
        }

        return new Watches(watches);
    }
}
