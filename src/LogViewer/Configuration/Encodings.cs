using System;
using System.Text;

namespace LogViewer.Configuration;

/// <summary>Encoding per Name, inklusive Windows-Codepages wie windows-1252.</summary>
public static class Encodings
{
    static Encodings() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static bool TryGet(string? name, out Encoding encoding)
    {
        encoding = Encoding.UTF8;
        if (string.IsNullOrWhiteSpace(name)) return false;
        try { encoding = Encoding.GetEncoding(name.Trim()); return true; }
        catch (ArgumentException) { return false; }
    }

    public static Encoding Get(string name) => TryGet(name, out var encoding) ? encoding : throw new ArgumentException($"Unbekanntes Encoding \"{name}\".", nameof(name));
}
