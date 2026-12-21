using Godot;
using Microsoft.Win32.SafeHandles;
using Array = Godot.Collections.Array;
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
    private readonly object _sync;
    private readonly GodotObject _tree;

    internal AndroidDocuments(string treeUri, object sync)
    {
        if (!treeUri.StartsWith("content://", StringComparison.Ordinal))
            throw new ArgumentException("Select the AA2 folder with the Android folder picker.", nameof(treeUri));

        _sync = sync;
        GodotObject runtime = Engine.GetSingleton("AndroidRuntime");
        using GodotObject activity = RequireObject(runtime.Call("getActivity"));
        using JavaClass uri = JavaClassWrapper.Wrap("android.net.Uri");
        _contract = JavaClassWrapper.Wrap("android.provider.DocumentsContract");
        _resolver = RequireObject(activity.Call("getContentResolver"));
        _tree = RequireObject(uri.Call("parse", treeUri));
        RootId = _contract.Call("getTreeDocumentId", _tree).AsString();

        if (RootId.Length == 0)
            throw new IOException("The selected folder is unavailable.");
    }

    internal string RootId { get; }

    internal void PersistAccess(string treeUri)
    {
        GodotObject runtime = Engine.GetSingleton("AndroidRuntime");
        runtime.Call("updatePersistableUriPermission", treeUri, true);
        CheckAccess(treeUri);
    }

    internal void CheckAccess(string treeUri)
    {
        using GodotObject permissions = RequireObject(_resolver.Call("getPersistedUriPermissions"));
        // Godot's Object.get intercepts Java's List.get(int) in release builds.
        using Array grants = permissions.Call("toArray").AsGodotArray();

        foreach (Variant grant in grants)
        {
            using GodotObject permission = RequireObject(grant);
            using GodotObject uri = RequireObject(permission.Call("getUri"));

            if (uri.Call("toString").AsString() == treeUri && permission.Call("isReadPermission").AsBool() && permission.Call("isWritePermission").AsBool())
                return;
        }

        throw new UnauthorizedAccessException("Grant AAReborn read and write access to the AA2 folder.");
    }

    internal IReadOnlyList<AndroidDocument> Children(string parentId)
    {
        using GodotObject uri = RequireObject(_contract.Call("buildChildDocumentsUriUsingTree", _tree, parentId));

        return Query(uri);
    }

    internal string? RelativeDocumentPath(string source)
    {
        using JavaClass uriClass = JavaClassWrapper.Wrap("android.net.Uri");
        using GodotObject selected = RequireObject(uriClass.Call("parse", source));

        if (_tree.Call("getAuthority").AsString() != selected.Call("getAuthority").AsString())
            return null;

        string id = _contract.Call("getDocumentId", selected).AsString();

        if (id.Length == 0)
            return null;

        using GodotObject rooted = DocumentUri(id);
        using GodotObject? path = _contract.Call("findDocumentPath", _resolver, rooted).AsGodotObject();

        if (path is null)
            return null;

        using GodotObject components = RequireObject(path.Call("getPath"));
        using Array ids = components.Call("toArray").AsGodotArray();

        if (ids.Count < 2 || JavaString(ids[0]) != RootId)
            return null;

        var names = new string[ids.Count - 1];

        for (var index = 1; index < ids.Count; index++)
        {
            using GodotObject document = DocumentUri(JavaString(ids[index]));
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

            using GodotObject boxed = RequireObject(component);

            return boxed.Call("toString").AsString();
        }
    }

    internal AndroidDocument Create(string parentId, string name, bool directory)
    {
        using GodotObject parent = DocumentUri(parentId);
        using GodotObject created = RequireObject(_contract.Call("createDocument", _resolver, parent, directory ? DirectoryMimeType : FileMimeType, name));

        return ReadDocument(created);
    }

    internal AndroidDocument Rename(string id, string name)
    {
        using GodotObject uri = DocumentUri(id);
        using GodotObject renamed = RequireObject(_contract.Call("renameDocument", _resolver, uri, name));

        return ReadDocument(renamed);
    }

    internal void Delete(string id)
    {
        using GodotObject uri = DocumentUri(id);

        if (!_contract.Call("deleteDocument", _resolver, uri).AsBool())
            throw new IOException("Android could not delete the file.");
    }

    internal FileStream OpenRead(AndroidDocument document)
    {
        using GodotObject uri = DocumentUri(document.Id);

        return RequireSeekable(OpenRead(_resolver, uri, document.Name), document.Name);
    }

    internal static FileStream OpenRead(GodotObject resolver, GodotObject uri, string name)
    {
        using GodotObject parcel = resolver.Call("openFileDescriptor", uri, "r").AsGodotObject() ?? throw new FileNotFoundException($"Android could not open '{name}'.", name);
        SafeFileHandle handle = GetHandle(parcel.Call("detachFd"), name, true);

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
        GodotObject parcel = OpenParcel(document.Id, "rw");
        DocumentWriteStream stream;

        try
        {
            stream = new DocumentWriteStream(GetHandle(parcel.Call("getFd"), document.Name, false), parcel, this);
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
        using GodotObject uri = DocumentUri(id);

        return RequireObject(_resolver.Call("openFileDescriptor", uri, mode));
    }

    private static SafeFileHandle GetHandle(Variant descriptor, string fileName, bool ownsHandle)
    {
        if (descriptor.VariantType != Variant.Type.Int || descriptor.AsInt32() < 0)
            throw new IOException($"Could not open {fileName}.");

        return new SafeFileHandle(descriptor.AsInt32(), ownsHandle);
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
                using JavaObject? error = JavaClassWrapper.GetException();

                if (error is not null)
                    throw new IOException("Android could not finish writing the file.");
            }
        }
    }

    private GodotObject DocumentUri(string id) => RequireObject(_contract.Call("buildDocumentUriUsingTree", _tree, id));

    private AndroidDocument ReadDocument(GodotObject uri)
    {
        List<AndroidDocument> documents = Query(uri);

        return documents.Count == 1 ? documents[0] : throw new IOException("The Android document could not be read.");
    }

    private List<AndroidDocument> Query(GodotObject uri)
    {
        // Godot's Java bridge requires typed string and string array arguments for this overload.
        using GodotObject cursor = RequireObject(_resolver.Call("query", uri, DocumentColumns, "", System.Array.Empty<string>(), ""));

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

                documents.Add(new AndroidDocument(id, name, directory, DateTimeOffset.FromUnixTimeMilliseconds(modified).UtcDateTime)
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

    private static GodotObject RequireObject(Variant result) => result.AsGodotObject() ?? throw new IOException("Android could not access the selected AA2 folder.");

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
}