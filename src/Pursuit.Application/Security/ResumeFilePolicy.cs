using System.IO.Compression;

namespace Pursuit.Application.Security;

/// <summary>
/// The browser chooses the file name and content type it sends, so the stored type is decided from the bytes.
/// </summary>
public static class ResumeFilePolicy
{
    public const int MaxBytes = 5 * 1024 * 1024;

    // Leaves room for multipart headers around the largest accepted file.
    public const int MaxRequestBytes = MaxBytes + 1024 * 1024;

    public const string PdfContentType = "application/pdf";
    public const string DocxContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

    private const int PdfHeaderWindow = 1024;

    public static bool IsAllowedContentType(string? contentType) =>
        contentType is PdfContentType or DocxContentType;

    /// <summary>Returns the extension to store, or null when the content is not what the caller declared.</summary>
    public static string? DetectExtension(Stream content, string contentType)
    {
        var extension = contentType switch
        {
            PdfContentType when HasPdfHeader(content) => ".pdf",
            DocxContentType when IsWordDocument(content) => ".docx",
            _ => null
        };
        content.Position = 0;
        return extension;
    }

    private static bool HasPdfHeader(Stream content)
    {
        // Readers accept a header that starts anywhere in the first kilobyte.
        Span<byte> buffer = stackalloc byte[PdfHeaderWindow];
        content.Position = 0;
        var length = content.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        return buffer[..length].IndexOf("%PDF-"u8) >= 0;
    }

    private static bool IsWordDocument(Stream content)
    {
        content.Position = 0;
        try
        {
            // Reads only the archive directory; nothing is decompressed.
            using var archive = new ZipArchive(content, ZipArchiveMode.Read, leaveOpen: true);
            return archive.GetEntry("[Content_Types].xml") is not null
                && archive.GetEntry("word/document.xml") is not null;
        }
        // A damaged archive points outside the file, which the upload stream reports as an argument or I/O error.
        catch (Exception ex) when (ex is InvalidDataException or ArgumentOutOfRangeException or IOException)
        {
            return false;
        }
    }
}
