using System;
using System.IO;
using System.Text;

namespace QuickLook.Plugin.PDLViewer;

internal enum PdlFormat
{
    Unknown,
    PostScript,
    PrinterJob,
    Xps
}

internal static class PdlDetector
{
    public static bool IsArtwork(string extension) =>
        extension is ".ai" or ".ait" or ".eps" or ".epsf" or ".epsi";

    public static PdlFormat Detect(string path)
    {
        if (string.IsNullOrEmpty(path))
            return PdlFormat.Unknown;

        var extension = Path.GetExtension(path).ToLowerInvariant();
        var postScript = extension == ".ps" || IsArtwork(extension);
        var printJob = extension is ".pdl" or ".prn" or ".pjl" or ".pcl" or ".pcl5" or ".pcl6" or ".pclxl" or ".pxl";
        var xps = extension is ".xps" or ".oxps";
        if ((!postScript && !printJob && !xps) || !File.Exists(path))
            return PdlFormat.Unknown;

        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var header = new byte[16];
        int count = stream.Read(header, 0, header.Length);
        if (count < 4)
            return PdlFormat.Unknown;

        if (xps)
            return header[0] == 'P' && header[1] == 'K' && header[2] == 3 && header[3] == 4
                ? PdlFormat.Xps : PdlFormat.Unknown;

        // DOS EPS can start with a binary preview header. PDF-based Illustrator
        // files must fall through to QuickLook's built-in PDF viewer.
        if (header[0] == 0xc5 && header[1] == 0xd0 && header[2] == 0xd3 && header[3] == 0xc6)
            return PdlFormat.PostScript;

        var prefix = Encoding.ASCII.GetString(header, 0, count);
        if (prefix.StartsWith("%!", StringComparison.Ordinal) || prefix.StartsWith("\x04%!", StringComparison.Ordinal))
            return PdlFormat.PostScript;

        // Some PostScript drivers wrap the payload in a PJL job.
        if ((printJob || extension == ".ps") &&
            (prefix.StartsWith("\x1b%-12345X", StringComparison.Ordinal) || prefix.StartsWith("@PJL", StringComparison.Ordinal)))
            return PdlFormat.PrinterJob;

        // .prn and .pdl also occur on unrelated files, including plain text.
        if (printJob && (header[0] == 0x1b ||
                         prefix.StartsWith(") HP-PCL XL", StringComparison.Ordinal) ||
                         prefix.StartsWith("( HP-PCL XL", StringComparison.Ordinal)))
            return PdlFormat.PrinterJob;

        return PdlFormat.Unknown;
    }
}
