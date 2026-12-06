using Godot;
using Microsoft.Win32.SafeHandles;
using FileAccess = System.IO.FileAccess;

namespace AAReborn.Storage.Installation;

internal sealed record AndroidDocument(string Id, string Name, bool IsDirectory, DateTime ModifiedUtc)
{
    internal bool CanCreateChildren { get; init; }
}

internal sealed class AndroidDocuments
{
    private const string DirectoryMimeType = "vnd.android.document/directory";
    private const string FileMimeType = "application/octet-stream";
    private const int DirectorySupportsCreate = 1 << 3;
    private static readonly string[] DocumentColumns = ["document_id", "_display_name", "mime_type", "last_modified", "flags"];

    private readonly GodotObject _contract;
    private readonly GodotObject _resolver;
    private readonly GodotObject _tree;
    private readonly object _sync;

    internal string RootId { get; }

    internal AndroidDocuments(string treeUri, object sync)
    {
        if (!treeUri.StartsWith("content://", StringComparison.Ordinal))
            throw new ArgumentException("Select the AA2 folder with the Android folder picker.", nameof(treeUri));

        _sync = sync;
        var runtime = Engine.GetSingleton("AndroidRuntime");
        using var activity = RequireObject(runtime.Call("getActivity"));
        using var uri = JavaClassWrapper.Wrap("android.net.Uri");
        _contract = JavaClassWrapper.Wrap("android.provider.DocumentsContract");
        _resolver = RequireObject(activity.Call("getContentResolver"));
        _tree = RequireObject(uri.Call("parse", treeUri));
        RootId = _contract.Call("getTreeDocumentId", _tree).AsString();
        if (RootId.Length == 0)
            throw new IOException("The selected folder is unavailable.");
    }

    internal void PersistAccess(string treeUri)
    {
        var runtime = Engine.GetSingleton("AndroidRuntime");
        runtime.Call("updatePersistableUriPermission", treeUri, true);
        CheckAccess(treeUri);
    }

    internal void CheckAccess(string treeUri)
    {
        using var permissions = RequireObject(_resolver.Call("getPersistedUriPermissions"));
        // Godot's Object.get intercepts Java's List.get(int) in release builds.
        using var grants = permissions.Call("toArray").AsGodotArray();
        foreach (var grant in grants)
        {
            using var permission = RequireObject(grant);
            using var uri = RequireObject(permission.Call("getUri"));
            if (uri.Call("toString").AsString() == treeUri &&
                permission.Call("isReadPermission").AsBool() && permission.Call("isWritePermission").AsBool())
                return;
        }

        throw new UnauthorizedAccessException("Grant AAReborn read and write access to the AA2 folder.");
    }

    internal IReadOnlyList<AndroidDocument> Children(string parentId)
    {
        using var uri = RequireObject(_contract.Call("buildChildDocumentsUriUsingTree", _tree, parentId));

        return Query(uri);
    }

    internal string? RelativeDocumentPath(string source)
    {
        using var uriClass = JavaClassWrapper.Wrap("android.net.Uri");
        using var selected = RequireObject(uriClass.Call("parse", source));
        if (_tree.Call("getAuthority").AsString() != selected.Call("getAuthority").AsString())
            return null;

        string id = _contract.Call("getDocumentId", selected).AsString();
        if (id.Length == 0)
            return null;
        using var rooted = DocumentUri(id);
        using var path = _contract.Call("findDocumentPath", _resolver, rooted).AsGodotObject();
        if (path is null)
            return null;

        using var components = RequireObject(path.Call("getPath"));
        using var ids = components.Call("toArray").AsGodotArray();
        if (ids.Count < 2 || JavaString(ids[0]) != RootId)
            return null;

        string[] names = new string[ids.Count - 1];
        for (int index = 1; index < ids.Count; index++)
        {
            using var document = DocumentUri(JavaString(ids[index]));
            string name = ReadDocument(document).Name;
            if (name is "" or "." or ".." || name.Contains('/') || name.Contains('\\'))
                return null;
            names[index - 1] = name;
        }

        return Path.Combine(names);

        static string JavaString(Variant component)
        {
            if (component.VariantType == Variant.Type.String)
                return component.AsString();
            using var boxed = RequireObject(component);
            return boxed.Call("toString").AsString();
        }
    }

    internal AndroidDocument Create(string parentId, string name, bool directory)
    {
        using var parent = DocumentUri(parentId);
        using var created = RequireObject(_contract.Call("createDocument", _resolver, parent, directory ? DirectoryMimeType : FileMimeType, name));

        return ReadDocument(created);
    }

    internal AndroidDocument Rename(string id, string name)
    {
        using var uri = DocumentUri(id);
        using var renamed = RequireObject(_contract.Call("renameDocument", _resolver, uri, name));

        return ReadDocument(renamed);
    }

    internal void Delete(string id)
    {
        using var uri = DocumentUri(id);
        if (!_contract.Call("deleteDocument", _resolver, uri).AsBool())
            throw new IOException("Android could not delete the file.");
    }

    internal FileStream OpenRead(AndroidDocument document)
    {
        using var uri = DocumentUri(document.Id);
        return RequireSeekable(OpenRead(_resolver, uri, document.Name), document.Name);
    }

    internal static FileStream OpenRead(GodotObject resolver, GodotObject uri, string name)
    {
        using var parcel = resolver.Call("openFileDescriptor", uri, "r").AsGodotObject()
            ?? throw new FileNotFoundException($"Android could not open '{name}'.", name);
        var handle = GetHandle(parcel.Call("detachFd"), name, ownsHandle: true);
        try
        {
            return new FileStream(handle, FileAccess.Read);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    internal FileStream OpenWrite(AndroidDocument document)
    {
        var parcel = OpenParcel(document.Id, "rw");
        DocumentWriteStream stream;
        try
        {
            stream = new DocumentWriteStream(GetHandle(parcel.Call("getFd"), document.Name, ownsHandle: false), parcel, this);
        }
        catch
        {
            CloseParcel(parcel);
            throw;
        }

        return RequireSeekable(stream, document.Name);
    }

    private GodotObject OpenParcel(string id, string mode)
    {
        using var uri = DocumentUri(id);

        return RequireObject(_resolver.Call("openFileDescriptor", uri, mode));
    }

    private static SafeFileHandle GetHandle(Variant descriptor, string fileName, bool ownsHandle)
    {
        if (descriptor.VariantType != Variant.Type.Int || descriptor.AsInt32() < 0)
            throw new IOException($"Could not open {fileName}.");

        return new SafeFileHandle((nint)descriptor.AsInt32(), ownsHandle);
    }

    private static FileStream RequireSeekable(FileStream stream, string fileName)
    {
        if (stream.CanSeek)
            return stream;

        stream.Dispose();
        throw new IOException($"Choose a local AA2 folder with seekable files. Could not seek in {fileName}.");
    }

    private void CloseParcel(GodotObject parcel)
    {
        lock (_sync)
        {
            using (parcel)
            {
                parcel.Call("close");
                using var error = JavaClassWrapper.GetException();
                if (error is not null)
                    throw new IOException("Android could not finish writing the file.");
            }
        }
    }

    private sealed class DocumentWriteStream(SafeFileHandle handle, GodotObject parcel, AndroidDocuments documents) : FileStream(handle, FileAccess.Write)
    {
        private GodotObject? _parcel = parcel;

        protected override void Dispose(bool disposing)
        {
            try
            {
                base.Dispose(disposing);
            }
            finally
            {
                if (disposing && _parcel is { } descriptor)
                {
                    // The provider observes the parcel closing after the managed write has flushed.
                    _parcel = null;
                    documents.CloseParcel(descriptor);
                }
            }
        }
    }

    private GodotObject DocumentUri(string id)
    {
        return RequireObject(_contract.Call("buildDocumentUriUsingTree", _tree, id));
    }

    private AndroidDocument ReadDocument(GodotObject uri)
    {
        var documents = Query(uri);

        return documents.Count == 1 ? documents[0] : throw new IOException("The Android document could not be read.");
    }

    private List<AndroidDocument> Query(GodotObject uri)
    {
        // Godot's Java bridge requires typed string and string array arguments for this overload.
        using var cursor = RequireObject(_resolver.Call("query", uri, DocumentColumns, "", Array.Empty<string>(), ""));
        try
        {
            var documents = new List<AndroidDocument>();
            while (cursor.Call("moveToNext").AsBool())
            {
                string id = cursor.Call("getString", 0).AsString();
                string name = cursor.Call("getString", 1).AsString();
                bool directory = cursor.Call("getString", 2).AsString() == DirectoryMimeType;
                long modified = cursor.Call("getLong", 3).AsInt64();
                int flags = cursor.Call("getInt", 4).AsInt32();
                documents.Add(new(id, name, directory, DateTimeOffset.FromUnixTimeMilliseconds(modified).UtcDateTime)
                {
                    CanCreateChildren = directory && (flags & DirectorySupportsCreate) != 0
                });
            }

            return documents;
        }
        finally
        {
            cursor.Call("close");
        }
    }

    private static GodotObject RequireObject(Variant result)
    {
        return result.AsGodotObject() ?? throw new IOException("Android could not access the selected AA2 folder.");
    }
}
