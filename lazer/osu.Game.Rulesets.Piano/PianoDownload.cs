using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;

namespace osu.Game.Rulesets.Piano;

// This policy applies to native OSZ downloads only. Local imports also support other archive formats.
internal static class PianoDownload
{
    internal const long MaxBytes = 1L << 30;

    private static readonly HashSet<string> allowed = new(StringComparer.OrdinalIgnoreCase)
    {
        ".osu", ".osb", ".wav", ".mp3", ".ogg", ".flac", ".jpg", ".jpeg", ".png", ".webp", ".mp4", ".avi", ".m4v", ".webm",
        ".musicxml", ".xml", ".abc", ".mid", ".midi", ".bmson", ".txt", ".md"
    };

    internal static void Extract(string file, string destination, string expectedHash)
    {
        using var stream = File.OpenRead(file);
        if (stream.Length is <= 0 or > MaxBytes ||
            !Convert.ToHexString(SHA256.HashData(stream)).Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Song pack checksum mismatch. Refresh the song list.");

        // Check the entire archive on the same handle before writing any entry.
        stream.Position = 0;
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        if (archive.Entries.Count > 10000)
            throw new InvalidDataException("Too many files in this song pack.");

        long remaining = MaxBytes;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var charts = new List<ZipArchiveEntry>();
        foreach (var entry in archive.Entries)
        {
            if (entry.Length < 0 || entry.Length > remaining)
                throw new InvalidDataException("This song pack exceeds the 1 GiB import limit.");
            remaining -= entry.Length;

            bool directory = entry.FullName.EndsWith('/');
            string path = directory ? entry.FullName[..^1] : entry.FullName;
            // The high bits can identify Unix symlinks or special files.
            int type = (entry.ExternalAttributes >> 16) & 0xf000;
            if ((type != 0 && type != (directory ? 0x4000 : 0x8000)) || entry.IsEncrypted ||
                path.Contains('\\') || path.Contains(':') || path.Any(char.IsControl) || !names.Add(path) ||
                path.Split('/').Any(p => p.Length == 0 || p.EndsWith('.') || p.EndsWith(' ')))
                throw new InvalidDataException("Invalid or duplicate song pack entry.");
            if (directory)
            {
                if (entry.Length != 0) throw new InvalidDataException("Invalid directory entry.");
                continue;
            }

            string extension = Path.GetExtension(path);
            if (!allowed.Contains(extension))
                throw new InvalidDataException("Unsupported file type in song pack.");
            if (extension.Equals(".osu", StringComparison.OrdinalIgnoreCase))
            {
                if (path.Contains('/') || entry.Length > 16 * 1024 * 1024)
                    throw new InvalidDataException("Invalid chart in song pack.");
                charts.Add(entry);
            }
        }

        if (charts.Count == 0 || !charts.TrueForAll(PianoImport.IsPianoEntry))
            throw new InvalidDataException("Expected a native Piano beatmap set.");

        archive.ExtractToDirectory(destination);
    }
}
