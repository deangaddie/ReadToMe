using System.IO.Compression;

namespace Read2Me.Tests.Services.Books;

/// <summary>
/// Writes a small synthetic EPUB 3. The navigation document is first in the reading order, as in
/// books that show their contents page.
/// </summary>
internal static class TestEpub
{
    private const string NavFile = "nav.xhtml";

    /// <param name="path">Where to write the file.</param>
    /// <param name="navList">The <c>ol</c> of the navigation document.</param>
    /// <param name="chapters">File name and body HTML, in reading order.</param>
    public static void Write(string path, string navList, params (string File, string Body)[] chapters)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);

        Add(zip, "mimetype", "application/epub+zip");
        Add(zip, "META-INF/container.xml", """
            <?xml version="1.0"?>
            <container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container">
              <rootfiles><rootfile full-path="OEBPS/content.opf" media-type="application/oebps-package+xml"/></rootfiles>
            </container>
            """);
        Add(zip, "OEBPS/content.opf", $"""
            <?xml version="1.0"?>
            <package xmlns="http://www.idpf.org/2007/opf" version="3.0" unique-identifier="id">
              <metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
                <dc:identifier id="id">test</dc:identifier><dc:title>Test Book</dc:title><dc:language>en</dc:language>
              </metadata>
              <manifest>
                <item id="nav" href="{NavFile}" media-type="application/xhtml+xml" properties="nav"/>
                {string.Concat(chapters.Select((c, i) => $"""<item id="c{i}" href="{c.File}" media-type="application/xhtml+xml"/>"""))}
              </manifest>
              <spine>
                <itemref idref="nav"/>
                {string.Concat(chapters.Select((_, i) => $"""<itemref idref="c{i}"/>"""))}
              </spine>
            </package>
            """);
        Add(zip, $"OEBPS/{NavFile}", Page("Contents page", $"""
            <h1>Contents page</h1><nav epub:type="toc" id="toc">{navList}</nav>
            """));
        foreach (var (file, body) in chapters)
            Add(zip, $"OEBPS/{file}", Page(file, body));
    }

    private static string Page(string title, string body) => $"""
        <?xml version="1.0" encoding="utf-8"?>
        <html xmlns="http://www.w3.org/1999/xhtml" xmlns:epub="http://www.idpf.org/2007/ops">
        <head><title>{title}</title></head>
        <body>{body}</body>
        </html>
        """;

    private static void Add(ZipArchive zip, string name, string content)
    {
        using var writer = new StreamWriter(zip.CreateEntry(name).Open());
        writer.Write(content);
    }
}
