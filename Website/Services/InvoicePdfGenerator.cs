using System.Globalization;
using System.Text;
using ActiveParkWebsite.Models;

namespace ActiveParkWebsite.Services;

public static class InvoicePdfGenerator
{
    public static byte[] Create(PaymentInvoice invoice)
    {
        var stream = new StringBuilder();
        var amount = $"{invoice.Currency} {invoice.Amount.ToString("0.00", CultureInfo.InvariantCulture)}";

        Fill(stream, "0.13 0.26 0.35", 0, 700, 612, 92);
        Text(stream, "ACTIVEPARK", 48, 748, 24, "F2", "1 1 1");
        Text(stream, "Airport Parking Management Software", 48, 727, 10, "F1", "0.86 0.93 0.98");
        Text(stream, "PAID INVOICE", 430, 750, 15, "F2", "1 1 1");
        Text(stream, invoice.InvoiceNumber, 430, 730, 10, "F1", "0.86 0.93 0.98");

        Fill(stream, "0.95 0.98 1", 48, 612, 516, 58);
        Stroke(stream, "0.82 0.89 0.94", 48, 612, 516, 58);
        Text(stream, "Payment confirmed", 68, 646, 13, "F2", "0.12 0.22 0.30");
        Text(stream, $"Paid on {invoice.PaidAt:MMMM d, yyyy}", 68, 626, 10, "F1", "0.33 0.43 0.50");
        Text(stream, amount, 438, 636, 18, "F2", "0.12 0.22 0.30");

        Text(stream, "Bill To", 48, 565, 12, "F2", "0.12 0.22 0.30");
        Text(stream, invoice.CustomerName, 48, 544, 11, "F1", "0.12 0.22 0.30");
        Text(stream, invoice.CustomerEmail, 48, 526, 10, "F1", "0.33 0.43 0.50");
        Text(stream, Display(invoice.BillingAddress), 48, 508, 10, "F1", "0.33 0.43 0.50");

        Text(stream, "Payment Details", 350, 565, 12, "F2", "0.12 0.22 0.30");
        Text(stream, $"Payment Reference: {invoice.OrderId}", 350, 544, 9, "F1", "0.33 0.43 0.50");
        Text(stream, $"Transaction: {Display(invoice.TransactionId)}", 350, 526, 9, "F1", "0.33 0.43 0.50");
        Text(stream, "Status: Paid", 350, 508, 9, "F2", "0.11 0.45 0.26");

        Fill(stream, "0.13 0.26 0.35", 48, 444, 516, 32);
        Text(stream, "Description", 68, 455, 10, "F2", "1 1 1");
        Text(stream, "Amount", 482, 455, 10, "F2", "1 1 1");

        Stroke(stream, "0.86 0.90 0.93", 48, 384, 516, 60);
        Text(stream, invoice.PackageName, 68, 416, 11, "F2", "0.12 0.22 0.30");
        Text(stream, invoice.PackageDescription, 68, 397, 9, "F1", "0.33 0.43 0.50");
        Text(stream, amount, 478, 406, 11, "F2", "0.12 0.22 0.30");

        Fill(stream, "0.95 0.98 1", 350, 326, 214, 42);
        Stroke(stream, "0.82 0.89 0.94", 350, 326, 214, 42);
        Text(stream, "Total Paid", 370, 342, 11, "F2", "0.12 0.22 0.30");
        Text(stream, amount, 476, 342, 12, "F2", "0.12 0.22 0.30");

        Text(stream, "Thank you for choosing ActivePark.", 48, 260, 12, "F2", "0.12 0.22 0.30");
        Text(stream, "This invoice is for an ActivePark software package subscription, not a physical parking service.", 48, 238, 9, "F1", "0.33 0.43 0.50");
        Text(stream, "For billing support, reply to the invoice email or contact ActivePark support.", 48, 222, 9, "F1", "0.33 0.43 0.50");
        StrokeLine(stream, "0.86 0.90 0.93", 48, 188, 564, 188);
        Text(stream, "ActivePark | Airport parking management software", 48, 166, 9, "F1", "0.45 0.52 0.58");

        var content = stream.ToString();
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 4 0 R /F2 5 0 R >> >> /Contents 6 0 R >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold >>",
            $"<< /Length {Encoding.ASCII.GetByteCount(content)} >>\nstream\n{content}endstream"
        };

        using var memory = new MemoryStream();
        using var writer = new StreamWriter(memory, Encoding.ASCII, leaveOpen: true);
        var offsets = new List<long> { 0 };

        writer.WriteLine("%PDF-1.4");
        writer.Flush();

        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(memory.Position);
            writer.WriteLine($"{i + 1} 0 obj");
            writer.WriteLine(objects[i]);
            writer.WriteLine("endobj");
            writer.Flush();
        }

        var xrefOffset = memory.Position;
        writer.WriteLine("xref");
        writer.WriteLine($"0 {objects.Count + 1}");
        writer.WriteLine("0000000000 65535 f ");

        foreach (var offset in offsets.Skip(1))
        {
            writer.WriteLine($"{offset:0000000000} 00000 n ");
        }

        writer.WriteLine("trailer");
        writer.WriteLine($"<< /Size {objects.Count + 1} /Root 1 0 R >>");
        writer.WriteLine("startxref");
        writer.WriteLine(xrefOffset);
        writer.WriteLine("%%EOF");
        writer.Flush();

        return memory.ToArray();
    }

    private static string Escape(string value)
    {
        var normalized = value.Replace("\r", " ").Replace("\n", " ");
        return normalized.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");
    }

    private static string Display(string value)
    {
        return string.IsNullOrWhiteSpace(value) ? "N/A" : value;
    }

    private static void Text(StringBuilder stream, string value, int x, int y, int size, string font, string color)
    {
        stream.AppendLine("BT");
        stream.AppendLine($"{color} rg");
        stream.AppendLine($"/{font} {size} Tf");
        stream.AppendLine($"{x} {y} Td");
        stream.AppendLine($"({Escape(value)}) Tj");
        stream.AppendLine("ET");
    }

    private static void Fill(StringBuilder stream, string color, int x, int y, int width, int height)
    {
        stream.AppendLine($"{color} rg");
        stream.AppendLine($"{x} {y} {width} {height} re f");
    }

    private static void Stroke(StringBuilder stream, string color, int x, int y, int width, int height)
    {
        stream.AppendLine($"{color} RG");
        stream.AppendLine($"0.8 w {x} {y} {width} {height} re S");
    }

    private static void StrokeLine(StringBuilder stream, string color, int x1, int y1, int x2, int y2)
    {
        stream.AppendLine($"{color} RG");
        stream.AppendLine($"0.8 w {x1} {y1} m {x2} {y2} l S");
    }
}
