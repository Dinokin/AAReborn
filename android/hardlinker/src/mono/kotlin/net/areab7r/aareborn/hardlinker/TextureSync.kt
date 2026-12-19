package net.areab7r.aareborn.hardlinker

import android.app.Service
import android.net.ConnectivityManager
import android.net.Uri
import android.provider.DocumentsContract
import android.provider.DocumentsContract.Document
import org.json.JSONArray
import org.json.JSONObject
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

internal class TextureSync(private val transfer: TransferService.Transfer) {
    private companion object {
        const val CDN = "https://cdn-hardlinker.aa2d.net/"
        const val MIB = 1024L * 1024
        const val LIST_LIMIT = 16 * MIB
        const val TIMEOUT_MS = 15000
        const val MAX_RETRIES = 5
        const val PART = ".aareborn-part"
        const val BACKUP = ".aareborn-backup"
        const val MAP = "pathmap.json"
        val texturePath = Regex("[a-zA-Z0-9_-]+/[a-zA-Z0-9_ ().-]+[.]png")
        val checksum = Regex("[0-9a-fA-F]{32}")
        val source = Regex("harderlinker/[a-zA-Z0-9_-]+")
        val target = Regex("(skirt|sitagi)[0-9]+")
        val columns = arrayOf(Document.COLUMN_DOCUMENT_ID, Document.COLUMN_DISPLAY_NAME, Document.COLUMN_SIZE)
    }

    private val resolver = transfer.owner.contentResolver
    private val tree = Uri.parse(transfer.tree)
    private val buffer = ByteArray(65536)
    private val digest = MessageDigest.getInstance("MD5")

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

    private class Texture(val directory: Folder, row: JSONObject, val path: String, val name: String) {
        val size = row.getLong("size")
        val hash = row.getString("md5")
        val original: Entry?

        init {
            if (size <= 0 || !checksum.matches(hash))
                throw IOException("Invalid texture metadata.")

            original = directory.recover(name)
        }
    }

    private fun root(): Folder {
        return Folder(DocumentsContract.buildDocumentUriUsingTree(tree, DocumentsContract.getTreeDocumentId(tree)))
    }

    private fun manifest(): JSONArray {
        val files = JSONObject(download("filelist.json", LIST_LIMIT)!!.decodeToString()).getJSONArray("files")
        if (files.length() == 0)
            throw IOException("Empty file list.")

        return files
    }

    fun inspect(): String {
        val files = manifest()
        val pack = root().existing("data")?.existing("texture")?.existing("harderlinker")
        var found = 0
        var missing = 0L
        var folder = ""
        var directory: Folder? = null
        for (index in 0 until files.length()) {
            val row = files.getJSONObject(index)
            val path = row.getString("path")
            if (!texturePath.matches(path))
                throw IOException("Invalid texture path.")

            val slash = path.indexOf('/')
            if (pack != null && (folder.length != slash || !path.startsWith(folder))) {
                folder = path.substring(0, slash)
                directory = pack.existing(folder)
            }

            if (directory?.children?.containsKey(path.substring(slash + 1)) == true)
                found++
            else
                missing += row.getLong("size")
        }

        return String.format(Locale.US, "%,d of %,d textures found\nMissing files   %,.1f MiB", found, files.length(), missing.toDouble() / MIB)
    }

    fun sync(): String {
        val mapping = download(MAP, MIB)!!
        val slots = JSONArray(mapping.decodeToString())
        if (slots.length() == 0)
            throw IOException("Empty path map.")

        for (index in 0 until slots.length()) {
            val slot = slots.getJSONObject(index)
            if (!source.matches(slot.getString("source")) || !target.matches(slot.getString("target")))
                throw IOException("Invalid path map.")
        }

        val files = manifest()
        transfer.check()
        val root = root()
        val textures = root.directory("data").directory("texture").directory("harderlinker")
        val folders = TreeMap<String, Folder>(String.CASE_INSENSITIVE_ORDER)
        val seen = TreeSet<String>(String.CASE_INSENSITIVE_ORDER)
        val missing = ArrayList<Texture>()
        var required = 0L
        for (index in 0 until files.length()) {
            transfer.check()
            val row = files.getJSONObject(index)
            val path = row.getString("path")
            if (!texturePath.matches(path) || !seen.add(path))
                throw IOException("Invalid texture path.")

            val slash = path.indexOf('/')
            val folder = path.substring(0, slash)
            val directory = folders.getOrPut(folder) { textures.directory(folder) }
            val texture = Texture(directory, row, path, path.substring(slash + 1))
            if (!matches(texture)) {
                required = Math.addExact(required, texture.size)
                missing.add(texture)
            }

            if (index % 32 == 0)
                transfer.report(Phase.CHECKING, "Checking ${index + 1} of ${files.length()}")
        }

        var received = 0L
        var installed = files.length() - missing.size
        for (texture in missing) {
            transfer.report(Phase.DOWNLOADING, "$installed / ${files.length()} textures • ${received / MIB} / ${required / MIB} MiB", (received * 100 / required).toInt())
            val part = texture.directory.create("application/octet-stream", texture.name + PART)
            try {
                download(texture.path, texture.size, part)
                if (!matchesHash(texture))
                    throw IOException("Checksum failed for ${texture.name}")

                transfer.check()
                texture.directory.publish(texture.name, texture.original, part)
            } catch (error: Exception) {
                delete(part)
                throw error
            }

            received += texture.size
            installed++
        }

        transfer.check()
        val cache = root.directory("AAReborn").directory("harderlinker")
        val previous = cache.recover(MAP)
        val part = cache.create("application/octet-stream", MAP + PART)
        output(part).use { it.write(mapping) }
        transfer.check()
        cache.publish(MAP, previous, part)

        return "$installed textures installed"
    }

    private fun matches(texture: Texture): Boolean {
        val original = texture.original ?: return false
        if (original.size != texture.size)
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

    private fun matchesHash(texture: Texture): Boolean {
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

    private fun download(path: String, limit: Long, destination: Uri? = null): ByteArray? {
        val url = URL(CDN + Uri.encode(path, "/"))
        var attempt = 0
        while (true) {
            transfer.check()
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

                digest.reset()
                val metadata = if (destination == null) ByteArrayOutputStream() else null
                connection.inputStream.use { input ->
                    val stream = metadata ?: output(destination!!)
                    stream.use {
                        var size = 0L
                        while (true) {
                            val count = input.read(buffer)
                            if (count == -1)
                                break

                            transfer.check()
                            size += count
                            if (size > limit)
                                throw IOException("Unexpected file size.")

                            it.write(buffer, 0, count)
                            if (destination != null)
                                digest.update(buffer, 0, count)
                        }

                        if (destination != null && size != limit)
                            throw EOFException()
                    }
                }

                return metadata?.toByteArray()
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

        transfer.report(Phase.WAITING, "Waiting for connection…")
        val network = transfer.owner.getSystemService(ConnectivityManager::class.java) ?: throw error
        while (network.activeNetwork == null) {
            transfer.check()
            Thread.sleep(500)
        }

        if (attempt >= MAX_RETRIES)
            throw error

        repeat(10 shl attempt) {
            transfer.check()
            Thread.sleep(100)
        }
    }
}
