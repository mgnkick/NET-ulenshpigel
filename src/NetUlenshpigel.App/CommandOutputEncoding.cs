using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace NetUlenshpigel;

internal static class CommandOutputEncoding
{
    [DllImport("kernel32.dll")]
    private static extern uint GetOEMCP();

    private static readonly Lazy<Encoding> OemEncoding = new(() =>
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var codePage = OperatingSystem.IsWindows() ? checked((int)GetOEMCP()) : 0;
        if (codePage <= 0) codePage = CultureInfo.CurrentCulture.TextInfo.OEMCodePage;
        if (codePage <= 0) codePage = 866;
        try
        {
            return Encoding.GetEncoding(codePage, EncoderFallback.ReplacementFallback,
                DecoderFallback.ReplacementFallback);
        }
        catch (ArgumentException) { return Encoding.GetEncoding(866); }
    });

    // Prefer strict UTF-8 when the complete byte stream is valid UTF-8.
    // Older Windows utilities still emit the active OEM code page (often CP866).
    public static string Decode(byte[] bytes)
    {
        if (bytes.Length == 0) return string.Empty;
        if (bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble))
            return Encoding.UTF8.GetString(bytes, Encoding.UTF8.Preamble.Length,
                bytes.Length - Encoding.UTF8.Preamble.Length);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);

        try
        {
            return new UTF8Encoding(false, true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return OemEncoding.Value.GetString(bytes);
        }
    }

    // Retained for APIs that require an Encoding instance. New process readers
    // should use Decode() so UTF-8 and OEM output are both handled safely.
    public static Encoding Current => OemEncoding.Value;
}
