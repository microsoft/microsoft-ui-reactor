using System.Text;

namespace Microsoft.UI.Reactor.Cli.Loc;

/// <summary>
/// Reads and writes C# source for <c>mur loc</c> without changing its encoding.
/// A file with a byte order mark keeps it; a file without one must be valid UTF-8.
/// A file saved in a legacy code page (GBK/GB2312, Big5, Shift-JIS, Windows-125x) is
/// refused rather than decoded with U+FFFD replacement characters, which would put
/// corrupted strings into the .resw files and corrupt the source on rewrite.
/// </summary>
internal static class SourceFileText
{
    internal sealed class NotUtf8Exception(string path)
        : IOException($"'{path}' is not valid UTF-8 and has no byte order mark (it may be saved in a legacy code page such as GBK). Re-save it as UTF-8.");

    /// <summary>Decodes <paramref name="path"/> and reports the encoding to write it back with.</summary>
    /// <exception cref="NotUtf8Exception">The file has no BOM and is not valid UTF-8.</exception>
    internal static string Read(string path, out Encoding encoding)
    {
        var bytes = File.ReadAllBytes(path);
        encoding = Detect(bytes, out var preambleLength);
        try
        {
            return encoding.GetString(bytes, preambleLength, bytes.Length - preambleLength);
        }
        catch (DecoderFallbackException)
        {
            throw new NotUtf8Exception(path);
        }
    }

    internal static string Read(string path) => Read(path, out _);

    /// <summary>Writes <paramref name="text"/> with <paramref name="encoding"/>, including its BOM if it has one.</summary>
    internal static void Write(string path, string text, Encoding encoding) =>
        File.WriteAllText(path, text, encoding);

    private static Encoding Detect(byte[] b, out int preambleLength)
    {
        if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF)
        {
            preambleLength = 3;
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true);
        }
        if (b.Length >= 4 && b[0] == 0xFF && b[1] == 0xFE && b[2] == 0 && b[3] == 0)
        {
            preambleLength = 4;
            return new UTF32Encoding(bigEndian: false, byteOrderMark: true, throwOnInvalidCharacters: true);
        }
        if (b.Length >= 4 && b[0] == 0 && b[1] == 0 && b[2] == 0xFE && b[3] == 0xFF)
        {
            preambleLength = 4;
            return new UTF32Encoding(bigEndian: true, byteOrderMark: true, throwOnInvalidCharacters: true);
        }
        if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE)
        {
            preambleLength = 2;
            return new UnicodeEncoding(bigEndian: false, byteOrderMark: true, throwOnInvalidBytes: true);
        }
        if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF)
        {
            preambleLength = 2;
            return new UnicodeEncoding(bigEndian: true, byteOrderMark: true, throwOnInvalidBytes: true);
        }
        preambleLength = 0;
        return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    }
}
