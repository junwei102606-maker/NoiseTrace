package io.github.noisetrace.probe.core

typealias JsonObject = Map<String, Any?>

class JsonException(message: String) : Exception(message)

/**
 * Just enough JSON for the messages of the PC and for our own small files. Objects are maps, arrays are lists, numbers are
 * [Long] or [Double]. Having it here keeps this module free of Android and of libraries.
 */
object Json {
    private const val MAX_DEPTH = 16

    fun parseObject(text: String): JsonObject {
        val parser = Parser(text)
        val value = parser.value(0)
        parser.end()
        @Suppress("UNCHECKED_CAST")
        return value as? JsonObject ?: throw JsonException("not an object")
    }

    fun write(value: Any?): String = StringBuilder().also { append(it, value) }.toString()

    private fun append(out: StringBuilder, value: Any?) {
        when (value) {
            null -> out.append("null")
            is String -> appendString(out, value)
            is Boolean -> out.append(value)
            is Double -> if (value.isFinite()) out.append(value) else out.append("null")
            is Float -> append(out, value.toDouble())
            is Number -> out.append(value.toLong())
            is Map<*, *> -> {
                out.append('{')
                var first = true
                for ((key, item) in value) {
                    if (!first) out.append(',')
                    first = false
                    appendString(out, key as String)
                    out.append(':')
                    append(out, item)
                }
                out.append('}')
            }
            is Iterable<*> -> {
                out.append('[')
                value.forEachIndexed { index, item ->
                    if (index > 0) out.append(',')
                    append(out, item)
                }
                out.append(']')
            }
            else -> throw JsonException("cannot write ${value::class}")
        }
    }

    private fun appendString(out: StringBuilder, text: String) {
        out.append('"')
        for (c in text) {
            when {
                c == '"' || c == '\\' -> out.append('\\').append(c)
                c < ' ' -> out.append("\\u").append(c.code.toString(16).padStart(4, '0'))
                else -> out.append(c)
            }
        }
        out.append('"')
    }

    private class Parser(private val text: String) {
        private var at = 0

        fun end() {
            space()
            if (at != text.length) fail()
        }

        fun value(depth: Int): Any? {
            if (depth > MAX_DEPTH) throw JsonException("nested too deeply")
            space()
            return when (peek()) {
                '{' -> obj(depth)
                '[' -> list(depth)
                '"' -> string()
                't' -> word("true", true)
                'f' -> word("false", false)
                'n' -> word("null", null)
                else -> number()
            }
        }

        private fun obj(depth: Int): JsonObject {
            val result = LinkedHashMap<String, Any?>()
            at++
            space()
            if (peek() == '}') { at++; return result }
            while (true) {
                space()
                if (peek() != '"') fail()
                val key = string()
                space()
                expect(':')
                result[key] = value(depth + 1)
                space()
                if (peek() == ',') { at++; continue }
                expect('}')
                return result
            }
        }

        private fun list(depth: Int): List<Any?> {
            val result = ArrayList<Any?>()
            at++
            space()
            if (peek() == ']') { at++; return result }
            while (true) {
                result += value(depth + 1)
                space()
                if (peek() == ',') { at++; continue }
                expect(']')
                return result
            }
        }

        private fun string(): String {
            at++
            val out = StringBuilder()
            while (true) {
                when (val c = next()) {
                    '"' -> return out.toString()
                    '\\' -> when (val e = next()) {
                        '"', '\\', '/' -> out.append(e)
                        'b' -> out.append('\b')
                        'f' -> out.append('\u000c')
                        'n' -> out.append('\n')
                        'r' -> out.append('\r')
                        't' -> out.append('\t')
                        'u' -> {
                            if (at + 4 > text.length) fail()
                            out.append((text.substring(at, at + 4).toIntOrNull(16) ?: fail()).toChar())
                            at += 4
                        }
                        else -> fail()
                    }
                    else -> if (c < ' ') fail() else out.append(c)
                }
            }
        }

        private fun number(): Number {
            val start = at
            while (at < text.length && (text[at].isLetterOrDigit() || text[at] in "+-.")) at++
            val token = text.substring(start, at)
            if (!NUMBER.matches(token)) fail()
            return token.toLongOrNull() ?: token.toDouble()
        }

        private fun <T> word(word: String, value: T): T {
            if (!text.startsWith(word, at)) fail()
            at += word.length
            return value
        }

        private fun space() {
            while (at < text.length && text[at] in " \t\r\n") at++
        }

        private fun peek(): Char = if (at < text.length) text[at] else fail()
        private fun next(): Char = peek().also { at++ }
        private fun expect(c: Char) { if (next() != c) fail() }
        private fun fail(): Nothing = throw JsonException("invalid JSON at $at")
    }

    private val NUMBER = Regex("-?(0|[1-9][0-9]*)(\\.[0-9]+)?([eE][+-]?[0-9]+)?")
}

fun JsonObject.text(name: String): String? = this[name] as? String
fun JsonObject.long(name: String): Long? = (this[name] as? Number)?.toLong()
fun JsonObject.double(name: String): Double? = (this[name] as? Number)?.toDouble()
fun JsonObject.flag(name: String): Boolean? = this[name] as? Boolean

@Suppress("UNCHECKED_CAST")
fun JsonObject.obj(name: String): JsonObject? = this[name] as? JsonObject

@Suppress("UNCHECKED_CAST")
fun JsonObject.objects(name: String): List<JsonObject> = (this[name] as? List<*>)?.filterIsInstance<Map<*, *>>().orEmpty() as List<JsonObject>
