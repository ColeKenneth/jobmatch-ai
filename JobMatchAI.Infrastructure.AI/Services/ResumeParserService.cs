using System.Text;
using DocumentFormat.OpenXml.Packaging;
using JobMatchAI.Application.Services.Interfaces;
using UglyToad.PdfPig;
using Paragraph = DocumentFormat.OpenXml.Wordprocessing.Paragraph;


namespace JobMatchAI.Infrastructure.AI.Services;

public class ResumeParserService(IAnonymizationService anonymization) : IResumeParserService
{
    public async Task<string> ExtractTextAsync(Stream fileStream, string fileName)
    {
        var extension = Path.GetExtension(fileName).ToLowerInvariant();

        var extractedText = extension switch
        {
            ".pdf" => await ExtractFromPdfAsync(fileStream),
            ".docx" => await ExtractFromDocxAsync(fileStream),
            _ => throw new NotSupportedException(
                $"File format {extension} is not supported. Please use PDF or DOCX when uploading.")
        };

        return anonymization.ScrubPii(extractedText) ?? string.Empty;
    }

    private static Task<string> ExtractFromPdfAsync(Stream fileStream)
    {
        var text = new StringBuilder();

        using var memoryStream = new MemoryStream();
        fileStream.CopyTo(memoryStream);
        memoryStream.Position = 0;

        using var pdf = PdfDocument.Open(memoryStream);
        foreach (var page in pdf.GetPages())
        {
            // Preserve inferred word spacing and line breaks for section and skill detection.
            var words = page.GetWords()
                .Where(w => !string.IsNullOrWhiteSpace(w.Text))
                .OrderByDescending(w => (double)w.BoundingBox.BottomLeft.Y)
                .ThenBy(w => (double)w.BoundingBox.BottomLeft.X)
                .ToList();
            if (words.Count == 0)
            {
                text.AppendLine(page.Text);
                continue;
            }

            var lines = new List<(double Y, List<(double X, string Text)> Words)>();
            foreach (var word in words)
            {
                var y = (double)word.BoundingBox.BottomLeft.Y;
                var x = (double)word.BoundingBox.BottomLeft.X;
                if (lines.Count == 0 || Math.Abs(lines[^1].Y - y) > 3.0)
                    lines.Add((y, new List<(double X, string Text)>()));
                lines[^1].Words.Add((x, word.Text));
            }
            foreach (var line in lines)
                text.AppendLine(string.Join(" ", line.Words.OrderBy(w => w.X).Select(w => w.Text)));
            text.AppendLine();
        }
        
        return Task.FromResult(text.ToString());
    }

    private static Task<string> ExtractFromDocxAsync(Stream fileStream)
    {
        var text = new StringBuilder();

        using var wordDocument = WordprocessingDocument.Open(fileStream, false);
        var body = wordDocument.MainDocumentPart?.Document?.Body;

        if (body != null)
        {
            foreach (var paragraph in body.Descendants<Paragraph>())
            {
                text.AppendLine(paragraph.InnerText);
            }
        }
        
        return Task.FromResult(text.ToString());
    }
}