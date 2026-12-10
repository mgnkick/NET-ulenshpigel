using System.Globalization;
using System.Text;

namespace NetUlenshpigel;

internal static class CommandOutputEncoding
{
    private static readonly Lazy<Encoding> OemEncoding = new(() =>
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var codePage = CultureInfo.CurrentCulture.TextInfo.OEMCodePage;
        if (codePage <= 0) codePage = 437;
        return Encoding.GetEncoding(
            codePage,
            EncoderFallback.ReplacementFallback,
            DecoderFallback.ReplacementFallback);
    });

    public static Encoding Current => OemEncoding.Value;
}
