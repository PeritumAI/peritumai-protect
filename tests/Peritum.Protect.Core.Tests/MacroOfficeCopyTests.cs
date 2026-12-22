using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Presentation;
using DocumentFormat.OpenXml.Spreadsheet;
using Peritum.Protect.Core.Files;
using Peritum.Protect.Core.Rules;
using A = DocumentFormat.OpenXml.Drawing;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace Peritum.Protect.Core.Tests;

/// <summary>A protected copy of a macro file is cleaned and checked like the same file without macros.</summary>
public class MacroOfficeCopyTests
{
    private const string Email = "ada@example.com";
    private const string Macro = "MACRO-BYTES";

    private static IReadOnlyList<Rule> Rules =>
        RulePackLoader.SelectActive(BuiltinRules.LoadEmbedded(), [], []);

    [Theory]
    [InlineData(".docx")]
    [InlineData(".docm")]
    [InlineData(".DOCM")]
    [InlineData(".xlsx")]
    [InlineData(".xlsm")]
    [InlineData(".pptx")]
    [InlineData(".pptm")]
    public void Link_and_title_are_clean_in_the_copy(string extension)
    {
        using var dir = new WorkDir();
        var path = dir.File("notes" + extension);
        Write(path);

        var copy = new ProtectService().MakeProtectedCopy(path, Rules, "{name}_protect{ext}");

        Assert.True(string.IsNullOrEmpty(copy.Error), copy.Error);
        Assert.True(copy.OriginalUnchanged);
        Assert.Equal(extension, Path.GetExtension(copy.OutputPath));
        Assert.Empty(PartsWith(System.IO.File.ReadAllBytes(copy.OutputPath!), Email));
        Assert.Null(OfficePackageValidator.Check(System.IO.File.ReadAllBytes(copy.OutputPath!), extension, System.IO.File.ReadAllBytes(path)));
    }

    [Theory]
    [InlineData(".docm")]
    [InlineData(".xlsm")]
    [InlineData(".pptm")]
    public void The_macro_part_stays_in_the_copy(string extension)
    {
        using var dir = new WorkDir();
        var path = dir.File("notes" + extension);
        Write(path);

        var copy = new ProtectService().MakeProtectedCopy(path, Rules, "{name}_protect{ext}");

        Assert.True(string.IsNullOrEmpty(copy.Error), copy.Error);
        Assert.NotEmpty(PartsWith(System.IO.File.ReadAllBytes(copy.OutputPath!), Macro));
    }

    [Theory]
    [InlineData(".docm")]
    [InlineData(".xlsm")]
    [InlineData(".pptm")]
    public void A_macro_file_inside_a_zip_is_clean(string extension)
    {
        using var dir = new WorkDir();
        var inner = dir.File("notes" + extension);
        Write(inner);
        var path = dir.File("bundle.zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            zip.CreateEntryFromFile(inner, "notes" + extension);

        var copy = new ProtectService().MakeProtectedCopy(path, Rules, "{name}_protect{ext}");

        Assert.True(string.IsNullOrEmpty(copy.Error), copy.Error);
        Assert.Empty(PartsWith(System.IO.File.ReadAllBytes(copy.OutputPath!), Email));
    }

    [Theory]
    [InlineData(".docm")]
    [InlineData(".xlsm")]
    [InlineData(".pptm")]
    public void A_macro_file_attached_to_an_email_is_clean(string extension)
    {
        using var dir = new WorkDir();
        var inner = dir.File("notes" + extension);
        Write(inner);
        var path = dir.File("mail.eml");
        System.IO.File.WriteAllText(path, string.Join("\r\n",
            "Subject: Notes",
            "MIME-Version: 1.0",
            "Content-Type: multipart/mixed; boundary=\"BOUND\"",
            "",
            "--BOUND",
            "Content-Type: application/octet-stream",
            "Content-Transfer-Encoding: base64",
            $"Content-Disposition: attachment; filename=\"notes{extension}\"",
            "",
            Convert.ToBase64String(System.IO.File.ReadAllBytes(inner), Base64FormattingOptions.InsertLineBreaks),
            "--BOUND--",
            ""));

        var copy = new ProtectService().MakeProtectedCopy(path, Rules, "{name}_protect{ext}");

        Assert.True(string.IsNullOrEmpty(copy.Error), copy.Error);
        var block = Regex.Match(System.IO.File.ReadAllText(copy.OutputPath!), @"UEsDB[A-Za-z0-9+/=\r\n]+").Value;
        Assert.NotEmpty(block);
        Assert.Empty(PartsWith(Convert.FromBase64String(block), Email));
    }

    [Theory]
    [InlineData(".docm")]
    [InlineData(".xlsm")]
    [InlineData(".pptm")]
    public void The_final_check_looks_inside_macro_files(string extension)
    {
        using var dir = new WorkDir();
        var inner = dir.File("notes" + extension);
        Write(inner);
        var path = dir.File("bundle.zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            zip.CreateEntryFromFile(inner, "notes" + extension);

        Assert.NotNull(ZipFileAdapter.FindLeak(System.IO.File.ReadAllBytes(path), [Email]));
    }

    private static void Write(string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        var macros = extension.EndsWith('m');
        var link = new Uri("mailto:" + Email);
        using (OpenXmlPackage doc = extension[..4] switch
        {
            ".doc" => WriteWord(path, macros, link),
            ".xls" => WriteExcel(path, macros, link),
            _ => WritePowerPoint(path, macros, link)
        })
            doc.PackageProperties.Title = "Notes from " + Email;
        Compress(path);
    }

    /// <summary>Office compresses every part. Without this, a search of the raw bytes can find the text by luck.</summary>
    private static void Compress(string path)
    {
        var packed = path + ".tmp";
        using (var source = ZipFile.OpenRead(path))
        using (var target = ZipFile.Open(packed, ZipArchiveMode.Create))
        {
            foreach (var entry in source.Entries)
            {
                using var from = entry.Open();
                using var to = target.CreateEntry(entry.FullName, CompressionLevel.SmallestSize).Open();
                from.CopyTo(to);
            }
        }
        System.IO.File.Move(packed, path, overwrite: true);
    }

    private static WordprocessingDocument WriteWord(string path, bool macros, Uri link)
    {
        var doc = WordprocessingDocument.Create(path, macros ? WordprocessingDocumentType.MacroEnabledDocument : WordprocessingDocumentType.Document);
        var main = doc.AddMainDocumentPart();
        var relation = main.AddHyperlinkRelationship(link, true);
        main.Document = new W.Document(new W.Body(new W.Paragraph(new W.Hyperlink(new W.Run(new W.Text(Email))) { Id = relation.Id })));
        if (macros)
            Feed(main.AddNewPart<VbaProjectPart>());
        return doc;
    }

    private static SpreadsheetDocument WriteExcel(string path, bool macros, Uri link)
    {
        var doc = SpreadsheetDocument.Create(path, macros ? SpreadsheetDocumentType.MacroEnabledWorkbook : SpreadsheetDocumentType.Workbook);
        var workbook = doc.AddWorkbookPart();
        workbook.Workbook = new Workbook();
        var sheets = workbook.Workbook.AppendChild(new Sheets());
        var part = workbook.AddNewPart<WorksheetPart>();
        var relation = part.AddHyperlinkRelationship(link, true);
        var cell = new Cell { CellReference = "A1", DataType = CellValues.InlineString, InlineString = new InlineString(new DocumentFormat.OpenXml.Spreadsheet.Text(Email)) };
        part.Worksheet = new Worksheet(new SheetData(new Row(cell)), new Hyperlinks(new Hyperlink { Reference = "A1", Id = relation.Id }));
        sheets.Append(new Sheet { Id = workbook.GetIdOfPart(part), SheetId = 1, Name = "Sheet1" });
        if (macros)
            Feed(workbook.AddNewPart<VbaProjectPart>());
        return doc;
    }

    private static PresentationDocument WritePowerPoint(string path, bool macros, Uri link)
    {
        var doc = PresentationDocument.Create(path, macros ? PresentationDocumentType.MacroEnabledPresentation : PresentationDocumentType.Presentation);
        var main = doc.AddPresentationPart();
        main.Presentation = new Presentation(new SlideIdList());
        var part = main.AddNewPart<SlidePart>();
        var relation = part.AddHyperlinkRelationship(link, true);
        var run = new A.Run(new A.RunProperties(new A.HyperlinkOnClick { Id = relation.Id }), new A.Text(Email));
        part.Slide = new Slide(
            new CommonSlideData(
                new ShapeTree(
                    new NonVisualGroupShapeProperties(
                        new NonVisualDrawingProperties { Id = 1, Name = "" },
                        new NonVisualGroupShapeDrawingProperties(),
                        new ApplicationNonVisualDrawingProperties()),
                    new GroupShapeProperties(),
                    new Shape(
                        new NonVisualShapeProperties(
                            new NonVisualDrawingProperties { Id = 2, Name = "Text" },
                            new NonVisualShapeDrawingProperties(),
                            new ApplicationNonVisualDrawingProperties()),
                        new ShapeProperties(),
                        new TextBody(new A.BodyProperties(), new A.ListStyle(), new A.Paragraph(run))))),
            new ColorMapOverride(new A.MasterColorMapping()));
        main.Presentation.SlideIdList!.Append(new SlideId { Id = 256, RelationshipId = main.GetIdOfPart(part) });
        if (macros)
            Feed(main.AddNewPart<VbaProjectPart>());
        return doc;
    }

    private static void Feed(VbaProjectPart part)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(Macro));
        part.FeedData(stream);
    }

    /// <summary>Every part, at any depth, whose bytes contain <paramref name="value"/>.</summary>
    private static List<string> PartsWith(byte[] package, string value)
    {
        var found = new List<string>();
        using var zip = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);
        foreach (var entry in zip.Entries)
        {
            using var buffer = new MemoryStream();
            using (var stream = entry.Open())
                stream.CopyTo(buffer);
            var data = buffer.ToArray();
            if (data.Length > 3 && data[0] == (byte)'P' && data[1] == (byte)'K')
                found.AddRange(PartsWith(data, value).Select(inner => entry.FullName + "/" + inner));
            else if (Encoding.UTF8.GetString(data).Contains(value, StringComparison.Ordinal))
                found.Add(entry.FullName);
        }
        return found;
    }

    private sealed class WorkDir : IDisposable
    {
        private readonly string _path = Directory.CreateTempSubdirectory("peritum-macro-").FullName;
        public string File(string name) => Path.Combine(_path, name);
        public void Dispose() => Directory.Delete(_path, true);
    }
}
