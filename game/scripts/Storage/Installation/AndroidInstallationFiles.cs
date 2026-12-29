using System.Security.Cryptography;
using System.Text;
using Godot;
using Environment = System.Environment;

namespace AAReborn.Storage.Installation;

internal sealed class AndroidInstallationFiles : IInstallationFiles
{
    private const long MenuDirectoryCacheMilliseconds = 1000;

    private static readonly char[] PathSeparators =
    [
        '/',
        '\\'
    ];

    private readonly Dictionary<string, DirectorySnapshot> _directories = new(StringComparer.Ordinal);

    private readonly AndroidDocuments _documents;
    private readonly string _journal;
    private readonly bool _remembered;
    private readonly AndroidDocument _root;
    private readonly object _sync = new();
    private bool _classActive;

    internal AndroidInstallationFiles(string treeUri, bool remembered = false)
    {
        Identity = treeUri;
        _remembered = remembered;
        _documents = new AndroidDocuments(treeUri, _sync);

        if (remembered)
            _documents.CheckAccess(treeUri);

        _root = new AndroidDocument(_documents.RootId, "", true, DateTime.UnixEpoch);

        if (Find(DataDirectory) is not { IsDirectory: true } dataDirectory)
            throw new IOException("Choose the AA2 folder that contains the data folder.");

        if (!dataDirectory.CanCreateChildren)
            throw new UnauthorizedAccessException("The AA2 data folder must be writable.");

        string checksum = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Identity)));
        _journal = ProjectSettings.GlobalizePath($"user://aa2-replace-{checksum}.json");
        InstallationReplacement.Recover(this, _journal);
    }

    private static string RememberedFolderPath => ProjectSettings.GlobalizePath("user://aa2-folder.uri");

    public string Identity { get; }
    public string DataDirectory => "data";

    public IReadOnlyList<InstallationEntry> List(string directory)
    {
        lock (_sync)
        {
            if (Find(directory) is not { IsDirectory: true } parent)
                return [];

            return Children(parent).List(directory);
        }
    }

    public bool FileExists(string path)
    {
        lock (_sync)
        {
            return Find(path) is { IsDirectory: false };
        }
    }

    public bool DirectoryExists(string path)
    {
        lock (_sync)
        {
            return Find(path) is { IsDirectory: true };
        }
    }

    public bool IsLink(string path) =>
        // The tree provider grants access to documents, with no filesystem link path exposed.
        false;

    public DateTime ModifiedUtc(string path)
    {
        lock (_sync)
        {
            return Find(path)?.ModifiedUtc ?? DateTime.UnixEpoch;
        }
    }

    public FileStream OpenRead(string path)
    {
        lock (_sync)
        {
            if (Find(path) is not { IsDirectory: false } document)
                throw new FileNotFoundException("The selected AA2 folder is missing a file.", path);

            return _documents.OpenRead(document);
        }
    }

    public FileStream CreateNewFile(string path)
    {
        lock (_sync)
        {
            AndroidDocument directory = GetParent(path);
            string name = Path.GetFileName(path);
            _directories.Remove(directory.Id);

            if (Find(path) is not null)
                throw new IOException($"A file with this name already exists: {name}");

            AndroidDocument document = _documents.Create(directory.Id, name, false);

            try
            {
                if (document.Name != name)
                    document = _documents.Rename(document.Id, name);

                if (document.Name != name)
                    throw new IOException($"Android could not create the file with its expected name: {name}");

                return _documents.OpenWrite(document);
            }
            catch
            {
                _documents.Delete(document.Id);

                throw;
            }
            finally
            {
                _directories.Remove(directory.Id);
            }
        }
    }

    public FileStream OpenOrCreateFile(string path)
    {
        lock (_sync)
        {
            return Find(path) is { IsDirectory: false } document ? _documents.OpenWrite(document) : CreateNewFile(path);
        }
    }

    public void CreateDirectory(string path)
    {
        lock (_sync)
        {
            AndroidDocument parent = _root;

            foreach (string name in PathParts(path))
            {
                AndroidDocument? child = Children(parent).ByName.GetValueOrDefault(name);

                if (child is null)
                {
                    child = _documents.Create(parent.Id, name, true);
                    _directories.Remove(parent.Id);
                }

                if (!child.IsDirectory || child.Name != name)
                    throw new IOException($"Android could not open the directory: {name}");

                parent = child;
            }
        }
    }

    public void MoveFile(string source, string destination, bool overwrite = false)
    {
        lock (_sync)
        {
            if (overwrite)
                InstallationReplacement.Recover(this, _journal);

            AndroidDocument parent = GetParent(source);

            if (parent.Id != GetParent(destination).Id)
                throw new IOException("Files must be published in their own folder.");

            _directories.Remove(parent.Id);

            if (Find(destination) is not { } existing)
            {
                try
                {
                    Rename(source, destination, parent);
                }
                catch (IOException) when (!FileExists(source) && FileExists(destination))
                {
                    // The provider renamed the file before the query for its new name failed.
                }

                return;
            }

            if (existing.IsDirectory || !overwrite)
                throw new IOException($"A file with this name already exists: {destination}");

            string backup = Path.Combine(Path.GetDirectoryName(destination) ?? "", $".aareborn-{Guid.NewGuid():N}.backup");
            var replacement = new InstallationReplacement(source, destination, backup);
            replacement.Record(_journal);

            try
            {
                Rename(destination, backup, parent);
                Rename(source, destination, parent);
            }
            catch
            {
                if (!replacement.IsPublished(this))
                {
                    InstallationReplacement.Recover(this, _journal);

                    throw;
                }
            }

            try
            {
                InstallationReplacement.Recover(this, _journal);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // The published file is complete. The next open can finish deleting its backup.
            }
        }
    }

    public void DeleteFile(string path)
    {
        lock (_sync)
        {
            if (Find(path) is not { IsDirectory: false } document)
                return;

            _documents.Delete(document.Id);
            _directories.Remove(GetParent(path).Id);
        }
    }

    public FileStream? OpenLoose(string path)
    {
        lock (_sync)
        {
            return Find(path) is { IsDirectory: false } document ? _documents.OpenRead(document) : null;
        }
    }

    public string? ResolveLoosePath(string root, ReadOnlySpan<string> parts)
    {
        lock (_sync)
        {
            if (Find(root) is not { IsDirectory: true } parent)
                return null;

            if (Find(parent, parts) is not null)
                return parts.Length switch
                {
                    1 => Path.Combine(root, parts[0]),
                    2 => Path.Combine(root, parts[0], parts[1]),
                    _ => Path.Combine(root, Path.Combine(parts))
                };

            string path = root;

            foreach (string name in parts)
            {
                if (!parent.IsDirectory || !Children(parent).ByLooseName.TryGetValue(name, out AndroidDocument? child))
                    return null;

                path = Path.Combine(path, child.Name);
                parent = child;
            }

            return path;
        }
    }

    internal static AndroidInstallationFiles? Restore() => File.Exists(RememberedFolderPath) ? new AndroidInstallationFiles(File.ReadAllText(RememberedFolderPath), true) : null;

    internal void ResetDirectoryCache(bool classActive)
    {
        lock (_sync)
        {
            _directories.Clear();
            _classActive = classActive;
        }
    }

    internal void CompleteMount()
    {
        string rebornDirectory = this.GetRebornDirectory();
        CreateDirectory(rebornDirectory);

        if (Find(rebornDirectory) is not { CanCreateChildren: true })
            throw new UnauthorizedAccessException("The AAReborn folder must be writable.");

        if (_remembered)
            return;

        _documents.PersistAccess(Identity);
        string pending = RememberedFolderPath + ".tmp";
        File.WriteAllText(pending, Identity);
        File.Move(pending, RememberedFolderPath, true);
    }

    internal string? RelativeDocumentPath(string source)
    {
        lock (_sync)
        {
            return _documents.RelativeDocumentPath(source);
        }
    }

    private void Rename(string source, string destination, AndroidDocument parent)
    {
        if (Find(source) is not { IsDirectory: false } document)
            throw new FileNotFoundException("The staged file is unavailable.", source);

        string name = Path.GetFileName(destination);

        try
        {
            AndroidDocument renamed = _documents.Rename(document.Id, name);

            if (renamed.Name == name)
                return;

            _documents.Rename(renamed.Id, document.Name);
        }
        finally
        {
            _directories.Remove(parent.Id);
        }

        throw new IOException($"Android could not publish the file with its expected name: {name}");
    }

    private AndroidDocument GetParent(string path) => Find(Path.GetDirectoryName(path) ?? "") is { IsDirectory: true } parent ? parent : throw new DirectoryNotFoundException($"The parent folder is unavailable: {path}");

    private AndroidDocument? Find(string path)
    {
        if (path == DataDirectory)
            return Children(_root).ByName.GetValueOrDefault(DataDirectory);

        return Find(_root, PathParts(path));
    }

    private AndroidDocument? Find(AndroidDocument document, ReadOnlySpan<string> parts)
    {
        foreach (string name in parts)
        {
            if (!document.IsDirectory || !Children(document).ByName.TryGetValue(name, out AndroidDocument? child))
                return null;

            document = child;
        }

        return document;
    }

    private DirectorySnapshot Children(AndroidDocument parent)
    {
        if (!_directories.TryGetValue(parent.Id, out DirectorySnapshot? snapshot) || (!_classActive && Environment.TickCount64 - snapshot.ReadAt >= MenuDirectoryCacheMilliseconds))
        {
            snapshot = new DirectorySnapshot(_documents.Children(parent.Id));
            _directories[parent.Id] = snapshot;
        }

        return snapshot;
    }

    private static string[] PathParts(string path)
    {
        string[] parts = path.Split(PathSeparators, StringSplitOptions.RemoveEmptyEntries);

        if (Path.IsPathRooted(path) || parts.Any(part => part is "." or ".."))
            throw new ArgumentException("Installation paths must stay inside the selected AA2 folder.", nameof(path));

        return parts;
    }

    private sealed class DirectorySnapshot(IReadOnlyList<AndroidDocument> entries)
    {
        private Dictionary<string, AndroidDocument>? _byLooseName;
        private string? _directory;
        private InstallationEntry[]? _listing;

        internal long ReadAt { get; } = Environment.TickCount64;
        internal IReadOnlyList<AndroidDocument> Entries { get; } = entries;
        internal Dictionary<string, AndroidDocument> ByName { get; } = Index(entries, StringComparer.Ordinal);
        internal Dictionary<string, AndroidDocument> ByLooseName => _byLooseName ??= Index(Entries, StringComparer.OrdinalIgnoreCase);

        internal IReadOnlyList<InstallationEntry> List(string directory)
        {
            if (_directory == directory)
                return _listing!;

            var listing = new InstallationEntry[Entries.Count];

            for (var index = 0; index < listing.Length; index++)
            {
                AndroidDocument document = Entries[index];
                listing[index] = new InstallationEntry(Path.Combine(directory, document.Name), document.IsDirectory, document.Name.StartsWith('.'));
            }

            _directory = directory;
            _listing = listing;

            return listing;
        }

        private static Dictionary<string, AndroidDocument> Index(IReadOnlyList<AndroidDocument> entries, StringComparer comparer)
        {
            var documents = new Dictionary<string, AndroidDocument>(entries.Count, comparer);

            foreach (AndroidDocument document in entries)
            {
                // AA2 loose paths break case-insensitive ties by ordinal filename.
                if (!documents.TryAdd(document.Name, document) && string.CompareOrdinal(document.Name, documents[document.Name].Name) < 0)
                    documents[document.Name] = document;
            }

            return documents;
        }
    }
}