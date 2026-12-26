package net.areab7r.aareborn.hardlinker

import android.app.Service
import android.net.ConnectivityManager
import android.net.Uri
import android.provider.DocumentsContract
import android.provider.DocumentsContract.Document
import android.util.JsonReader
import android.util.JsonToken
import org.json.JSONArray
import org.json.JSONObject
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.io.EOFException
import java.io.IOException
import java.io.OutputStream
import java.net.HttpURLConnection
import java.net.SocketException
import java.net.SocketTimeoutException
import java.net.URL
import java.net.UnknownHostException
import java.security.MessageDigest
import java.util.Locale
import java.util.TreeMap
import java.util.TreeSet
import java.util.concurrent.Callable
import java.util.concurrent.ExecutionException
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicInteger

internal class TextureSync(private val transfer: TransferService.Transfer) {
    private companion object {
        const val CDN = "https://cdn-hardlinker.aa2d.net/"
        const val MIB = 1024L * 1024
        const val TIMEOUT_MS = 15000
        const val MAX_WORKERS = 4
        const val VERIFICATION_BATCH_SIZE = 32
        const val BUFFER_SIZE = 65536
        const val MAX_RETRIES = 5
        const val PART = ".aareborn-part"
        const val BACKUP = ".aareborn-backup"
        const val MAP = "pathmap.json"
        const val TEXTURE_FOLDER = "harderlinker"
        val texturePath = Regex("[a-zA-Z0-9_-]+/[a-zA-Z0-9_ ().-]+[.]png")
        val checksum = Regex("[0-9a-fA-F]{32}")
        val source = Regex("$TEXTURE_FOLDER/[a-zA-Z0-9_-]+")
        val target = Regex("(?:skirt|sitagi)[0-9]+")
        val columns = arrayOf(Document.COLUMN_DOCUMENT_ID, Document.COLUMN_DISPLAY_NAME, Document.COLUMN_SIZE)
    }

    private val resolver = transfer.owner.contentResolver
    private val tree = Uri.parse(transfer.tree)

    private class Metadata : ByteArrayOutputStream(BUFFER_SIZE) {
        fun reader(): JsonReader {
            return JsonReader(ByteArrayInputStream(buf, 0, count).reader())
        }
    }

    private class Worker {
        val buffer = ByteArray(BUFFER_SIZE)
        val digest = MessageDigest.getInstance("MD5")
    }

    private val workers = List(MAX_WORKERS) { Worker() }

    @Volatile
    private var failure: Exception? = null

    private fun checkDownload() {
        transfer.check()
        failure?.let { throw it }
    }

    private class Entry(val uri: Uri, val size: Long)

    private inner class Folder(private val uri: Uri) {
        val children = TreeMap<String, Entry>(String.CASE_INSENSITIVE_ORDER)

        init {
            val listing = DocumentsContract.buildChildDocumentsUriUsingTree(tree, DocumentsContract.getDocumentId(uri))
            val cursor = resolver.query(listing, columns, null, null, null) ?: throw IOException("Cannot list the AA2 folder.")
            cursor.use {
                while (it.moveToNext()) {
                    val child = DocumentsContract.buildDocumentUriUsingTree(tree, it.getString(0))
                    children[it.getString(1)] = Entry(child, it.getLong(2))
                }
            }
        }

        fun existing(name: String): Folder? {
            val entry = children[name] ?: return null
            return Folder(entry.uri)
        }

        fun directory(name: String): Folder {
            return existing(name) ?: Folder(create(Document.MIME_TYPE_DIR, name))
        }

        fun create(mime: String, name: String): Uri {
            return DocumentsContract.createDocument(resolver, uri, mime, name) ?: throw IOException("Cannot create $name")
        }

        fun recover(name: String): Entry? {
            var original = children[name]
            val backup = children[name + BACKUP]
            if (backup != null) {
                if (original == null)
                    original = Entry(rename(backup.uri, name), backup.size)
                else
                    delete(backup.uri)
            }

            val partial = children[name + PART]
            if (partial != null)
                delete(partial.uri)

            return original
        }

        fun publish(name: String, original: Entry?, partial: Uri) {
            val backup = if (original == null) null else rename(original.uri, name + BACKUP)
            try {
                rename(partial, name)
            } catch (error: Exception) {
                if (backup != null)
                    rename(backup, name)

                throw error
            }

            if (backup != null)
                delete(backup)
        }
    }

    private fun rename(uri: Uri, name: String): Uri {
        return DocumentsContract.renameDocument(resolver, uri, name) ?: throw IOException("Cannot replace $name")
    }

    private fun delete(uri: Uri) {
        if (!DocumentsContract.deleteDocument(resolver, uri))
            throw IOException("Cannot remove temporary file.")
    }

    internal class Texture(row: JSONObject, val path: String, val folder: String, val name: String) {
        val size = row.getLong("size")
        val hash = row.getString("md5")

        init {
            if (size <= 0 || !checksum.matches(hash))
                throw IOException("Invalid texture metadata.")
        }
    }

    internal class Updates(val count: Int) {
        val missing = ArrayList<Texture>()
        var required = 0L

        fun status(): String {
            if (missing.isEmpty())
                return "${Phase.COMPLETE}|$count textures verified"

            return String.format(Locale.US, "%s|%,d of %,d textures  •  %,.1f MiB", Phase.AVAILABLE, missing.size, count, required.toDouble() / MIB)
        }
    }

    private fun root(): Folder {
        return Folder(DocumentsContract.buildDocumentUriUsingTree(tree, DocumentsContract.getTreeDocumentId(tree)))
    }

    private fun manifest(): JSONArray {
        val files = JSONObject(workers.first().download("filelist.json")!!.toString(Charsets.UTF_8.name())).getJSONArray("files")
        if (files.length() == 0)
            throw IOException("Empty file list.")

        return files
    }

    fun checkUpdates(): Updates {
        val files = manifest()
        transfer.check()
        val pack = root().existing("data")?.existing("texture")?.existing(TEXTURE_FOLDER)
        val folders = TreeMap<String, Folder>(String.CASE_INSENSITIVE_ORDER)
        val seen = TreeSet<String>(String.CASE_INSENSITIVE_ORDER)
        val updates = Updates(files.length())
        val batch = ArrayList<Texture>(VERIFICATION_BATCH_SIZE)
        val originals = arrayOfNulls<Entry>(VERIFICATION_BATCH_SIZE)
        val verified = BooleanArray(VERIFICATION_BATCH_SIZE)
        val next = AtomicInteger()

        class Verifier(private val worker: Worker) : Callable<Unit> {
            override fun call() {
                while (true) {
                    val index = next.getAndIncrement()
                    if (index >= batch.size)
                        return

                    transfer.check()
                    verified[index] = worker.matches(batch[index], originals[index])
                }
            }
        }

        val verifiers = workers.map(::Verifier)
        val pool = Executors.newFixedThreadPool(MAX_WORKERS)
        try {
            for (index in 0 until updates.count) {
                transfer.check()
                val row = files.getJSONObject(index)
                val path = row.getString("path")
                if (!texturePath.matches(path) || !seen.add(path))
                    throw IOException("Invalid texture path.")

                val slash = path.indexOf('/')
                val folder = path.substring(0, slash)
                val name = path.substring(slash + 1)
                val texture = Texture(row, path, folder, name)
                var directory = folders[folder]
                if (directory == null && pack != null) {
                    directory = pack.existing(folder)
                    if (directory != null)
                        folders[folder] = directory
                }

                originals[batch.size] = directory?.children?.get(name)
                batch.add(texture)
                if (batch.size < VERIFICATION_BATCH_SIZE && index + 1 < updates.count)
                    continue

                next.set(0)
                for (result in pool.invokeAll(verifiers))
                    result.get()

                for (slot in batch.indices) {
                    if (verified[slot])
                        continue

                    val missing = batch[slot]
                    updates.required = Math.addExact(updates.required, missing.size)
                    updates.missing.add(missing)
                }

                batch.clear()
                transfer.report(Phase.CHECKING, "${index + 1} of ${updates.count} textures", (index + 1) * 100 / updates.count)
            }
        } catch (error: ExecutionException) {
            throw error.cause ?: error
        } finally {
            pool.shutdown()
        }

        return updates
    }

    private fun downloadMap(): Metadata {
        val mapping = workers.first().download(MAP)!!
        mapping.reader().use { reader ->
            reader.beginArray()
            if (!reader.hasNext())
                throw IOException("Empty path map.")

            while (reader.hasNext()) {
                transfer.check()
                reader.beginObject()
                var validSource = false
                var validTarget = false
                while (reader.hasNext()) {
                    when (reader.nextName()) {
                        "source" -> validSource = source.matches(reader.nextString())
                        "target" -> validTarget = target.matches(reader.nextString())
                        else -> reader.skipValue()
                    }
                }
                reader.endObject()
                if (!validSource || !validTarget)
                    throw IOException("Invalid path map.")
            }

            reader.endArray()
            if (reader.peek() != JsonToken.END_DOCUMENT)
                throw IOException("Invalid path map.")
        }

        return mapping
    }

    fun sync(updates: Updates): String {
        val mapping = downloadMap()
        transfer.check()
        val root = root()
        val textures = root.directory("data").directory("texture").directory(TEXTURE_FOLDER)
        val folders = TreeMap<String, Folder>(String.CASE_INSENSITIVE_ORDER)
        var received = 0L
        var installed = updates.count - updates.missing.size
        val next = AtomicInteger()

        fun reportProgress() {
            transfer.report(Phase.DOWNLOADING, "$installed / ${updates.count} textures • ${received / MIB} / ${updates.required / MIB} MiB", (received * 100 / updates.required).toInt())
        }

        fun Worker.install(texture: Texture) {
            val directory = synchronized(folders) {
                folders.getOrPut(texture.folder) { textures.directory(texture.folder) }
            }
            val original = directory.recover(texture.name)
            val part = directory.create("application/octet-stream", texture.name + PART)
            try {
                download(texture.path, texture.size, part)
                if (!matchesHash(texture))
                    throw IOException("Checksum failed for ${texture.name}")

                checkDownload()
                directory.publish(texture.name, original, part)
            } catch (error: Exception) {
                delete(part)
                throw error
            }

            synchronized(transfer) {
                received += texture.size
                installed++
                reportProgress()
            }
        }

        class Downloader(private val worker: Worker) : Callable<Unit> {
            override fun call() {
                try {
                    while (true) {
                        checkDownload()
                        val index = next.getAndIncrement()
                        if (index >= updates.missing.size)
                            return

                        worker.install(updates.missing[index])
                    }
                } catch (error: Exception) {
                    failure = error
                    throw error
                }
            }
        }

        if (updates.missing.isNotEmpty()) {
            reportProgress()
            val count = minOf(MAX_WORKERS, updates.missing.size)
            val pool = Executors.newFixedThreadPool(count)
            try {
                val downloads = List(count) { Downloader(workers[it]) }
                for (result in pool.invokeAll(downloads))
                    result.get()
            } catch (error: ExecutionException) {
                throw error.cause ?: error
            } finally {
                pool.shutdown()
            }
        }

        transfer.check()
        val cache = root.directory("AAReborn").directory("hardlinker")
        val previous = cache.recover(MAP)
        val part = cache.create("application/octet-stream", MAP + PART)
        output(part).use(mapping::writeTo)
        transfer.check()
        cache.publish(MAP, previous, part)

        return "$installed textures installed"
    }

    private fun Worker.matches(texture: Texture, original: Entry?): Boolean {
        if (original == null || original.size != texture.size)
            return false

        digest.reset()
        val input = resolver.openInputStream(original.uri) ?: throw IOException("Cannot read ${texture.name}")
        input.use {
            while (true) {
                val count = it.read(buffer)
                if (count == -1)
                    break

                transfer.check()
                digest.update(buffer, 0, count)
            }
        }

        return matchesHash(texture)
    }

    private fun Worker.matchesHash(texture: Texture): Boolean {
        val bytes = digest.digest()
        for (index in bytes.indices) {
            val high = texture.hash[index * 2].digitToInt(16)
            val low = texture.hash[index * 2 + 1].digitToInt(16)
            if (bytes[index].toInt() and 255 != (high shl 4 or low))
                return false
        }

        return true
    }

    private fun output(uri: Uri): OutputStream {
        return resolver.openOutputStream(uri, "wt") ?: throw IOException("Cannot write temporary file.")
    }

    private fun Worker.download(path: String, expectedSize: Long = 0, destination: Uri? = null): Metadata? {
        val url = URL(CDN + Uri.encode(path, "/"))
        var attempt = 0
        while (true) {
            checkDownload()
            val connection = url.openConnection() as HttpURLConnection
            connection.instanceFollowRedirects = false
            connection.connectTimeout = TIMEOUT_MS
            connection.readTimeout = TIMEOUT_MS
            try {
                val code = connection.responseCode
                if (code >= 500)
                    throw SocketException("Server unavailable")

                if (code != HttpURLConnection.HTTP_OK)
                    throw IOException("Server returned $code")

                if (destination != null)
                    digest.reset()

                val metadata = if (destination == null) Metadata() else null
                connection.inputStream.use { input ->
                    val stream = metadata ?: output(destination!!)
                    stream.use {
                        var size = 0L
                        while (true) {
                            val count = input.read(buffer)
                            if (count == -1)
                                break

                            checkDownload()
                            if (destination != null) {
                                size += count
                                if (size > expectedSize)
                                    throw IOException("Unexpected file size.")

                                digest.update(buffer, 0, count)
                            }

                            it.write(buffer, 0, count)
                        }

                        if (destination != null && size != expectedSize)
                            throw EOFException()
                    }
                }

                return metadata
            } catch (error: IOException) {
                when (error) {
                    is SocketException, is SocketTimeoutException, is UnknownHostException, is EOFException -> waitForNetwork(error, attempt)
                    else -> throw error
                }
                attempt++
            } finally {
                connection.disconnect()
            }
        }
    }

    private fun waitForNetwork(error: IOException, attempt: Int) {
        if (transfer.owner !is Service)
            throw error

        synchronized(transfer) {
            transfer.report(Phase.WAITING, "Waiting for connection…")
        }

        val network = transfer.owner.getSystemService(ConnectivityManager::class.java) ?: throw error
        while (network.activeNetwork == null) {
            checkDownload()
            Thread.sleep(500)
        }

        if (attempt >= MAX_RETRIES)
            throw error

        repeat(10 shl attempt) {
            checkDownload()
            Thread.sleep(100)
        }
    }
}
