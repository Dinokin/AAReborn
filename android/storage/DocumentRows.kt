package net.areab7r.aareborn.storage

import android.content.ContentResolver
import android.net.Uri
import android.provider.DocumentsContract.Document

class DocumentRows(resolver: ContentResolver, uri: Uri) {
    private enum class Kind(val code: Byte) {
        FILE(0), DIRECTORY(1), WRITABLE_DIRECTORY(2)
    }

    companion object {
        private val columns = arrayOf(Document.COLUMN_DOCUMENT_ID, Document.COLUMN_DISPLAY_NAME, Document.COLUMN_MIME_TYPE, Document.COLUMN_LAST_MODIFIED, Document.COLUMN_FLAGS)
    }

    val ids: Array<String?>
    val names: Array<String?>
    val modified: LongArray
    val kinds: ByteArray

    init {
        checkNotNull(resolver.query(uri, columns, "", emptyArray(), "")).use { cursor ->
            val count = cursor.count
            ids = arrayOfNulls(count)
            names = arrayOfNulls(count)
            modified = LongArray(count)
            kinds = ByteArray(count)

            if (count == 0)
                return@use

            val id = cursor.getColumnIndexOrThrow(Document.COLUMN_DOCUMENT_ID)
            val name = cursor.getColumnIndexOrThrow(Document.COLUMN_DISPLAY_NAME)
            val mime = cursor.getColumnIndexOrThrow(Document.COLUMN_MIME_TYPE)
            val timestamp = cursor.getColumnIndexOrThrow(Document.COLUMN_LAST_MODIFIED)
            val flags = cursor.getColumnIndexOrThrow(Document.COLUMN_FLAGS)

            for (index in 0 until count) {
                check(cursor.moveToNext())
                ids[index] = cursor.getString(id)
                names[index] = cursor.getString(name)
                modified[index] = cursor.getLong(timestamp)
                kinds[index] = when {
                    cursor.getString(mime) != Document.MIME_TYPE_DIR -> Kind.FILE
                    cursor.getInt(flags) and Document.FLAG_DIR_SUPPORTS_CREATE != 0 -> Kind.WRITABLE_DIRECTORY
                    else -> Kind.DIRECTORY
                }.code
            }
        }
    }
}
