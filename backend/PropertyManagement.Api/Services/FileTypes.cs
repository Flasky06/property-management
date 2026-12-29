using System.IO.Compression;

namespace PropertyManagement.Services;

internal static class FileTypes
{
    public const string Allowed = "Upload a PDF, JPG, PNG or Word (.docx) file. If it is one of these, the file may be damaged or have the wrong name.";

    /// <summary>Returns the content type if the name and the contents agree on an allowed one, or null.</summary>
    public static string? Detect(string fileName, Stream content) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".pdf" when StartsWith(content, "%PDF-"u8) => "application/pdf",
        ".jpg" or ".jpeg" when StartsWith(content, [0xFF, 0xD8, 0xFF]) => "image/jpeg",
        ".png" when StartsWith(content, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]) => "image/png",
        ".docx" when IsWordDocument(content) => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        _ => null,
    };

    private static bool StartsWith(Stream content, ReadOnlySpan<byte> signature)
    {
        Span<byte> start = stackalloc byte[signature.Length];
        content.Position = 0;
        var read = content.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
        content.Position = 0;
        return read == signature.Length && start.SequenceEqual(signature);
    }

    /// <summary>A .docx file is a zip, so the document inside it is what tells it apart from any other zip.</summary>
    private static bool IsWordDocument(Stream content)
    {
        const int SmallestZip = 22;
        if (content.Length < SmallestZip)
        {
            return false;
        }

        try
        {
            content.Position = 0;
            using var zip = new ZipArchive(content, ZipArchiveMode.Read, leaveOpen: true);
            return zip.GetEntry("word/document.xml") is not null;
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or ArgumentOutOfRangeException)
        {
            return false;
        }
        finally
        {
            content.Position = 0;
        }
    }
}
