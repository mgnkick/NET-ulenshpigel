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

        // Windows command-line utilities generally emit OEM bytes when their
        // output is redirected. Query the actual Windows OEM code page instead
        // of assuming the current .NET culture matches the machine locale.
        var codePage = OperatingSystem.IsWindows() ? checked((int)GetOEMCP()) : 0;
        if (codePage <= 0)
            codePage = CultureInfo.CurrentCulture.TextInfo.OEMCodePage;
        if (codePage <= 0)
            codePage = 866;

        try
        {
            return Encoding.GetEncoding(
                codePage,
                EncoderFallback.ReplacementFallback,
                DecoderFallback.ReplacementFallback);
        }
        catch (ArgumentException)
        {
            return Encoding.GetEncoding(866);
        }
    });

    public static Encoding Current => OemEncoding.Value;
}
