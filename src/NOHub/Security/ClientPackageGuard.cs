using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SharpCompress.Archives;

namespace NOHub.ClientGuard
{
    /// <summary>
    /// Standalone desktop client package guard (v1.1.0).
    /// Zero shared code with server-side NOHUB-Scanner.
    /// Uses single locked FileStream -> SHA-256 -> strict archive whitelist -> sliding-window magic scan
    /// -> System.Reflection.Metadata -> honest Windows AMSI.
    /// </summary>
    public static class ClientPackageGuard
    {
        public const long MaxPackageBytes = 500L * 1024L * 1024L;
        public const long MaxEntryBytes = 250L * 1024L * 1024L;
        public const int MaxEntries = 2000;
        public const int MaxDepth = 3;
        public const long MaxPlainDocBytes = 256L * 1024L;

        private static readonly HashSet<string> AllowedExts = new(StringComparer.OrdinalIgnoreCase)
        {
            ".dll", ".nobp", ".pdb", ".zip", ".7z", ".rar",
            ".json", ".xml", ".cfg", ".txt", ".md", ".csv", ".yaml", ".yml", ".toml", ".info",
            ".png", ".jpg", ".jpeg", ".webp", ".dds", ".tga", ".bmp",
            ".wav", ".ogg", ".mp3", ".webm",
            ".bundle", ".assets", ".unity3d", ".resource", ".resS", ".prefab", ".mat", ".anim",
            ".obj", ".fbx", ".mesh", ".tex", ".shader", ".ttf", ".otf",
            ".bin"
        };

        private static readonly HashSet<string> AllowedNoExtDocs = new(StringComparer.OrdinalIgnoreCase)
        {
            "LICENSE", "LICENCE", "README", "CHANGELOG", "NOTICE", "COPYING", "AUTHORS"
        };

        private static readonly HashSet<string> BlockedExts = new(StringComparer.OrdinalIgnoreCase)
        {
            ".exe", ".bat", ".cmd", ".ps1", ".vbs", ".js", ".mjs", ".cjs", ".msi", ".scr",
            ".pif", ".lnk", ".sys", ".com", ".hta", ".jar", ".py", ".sh", ".reg", ".wsf", ".wsh",
            ".ini", ".gz", ".tar", ".ocx", ".cpl", ".vbe", ".jse", ".url", ".chm", ".iso", ".pyw"
        };

        private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        private static readonly string[] CoreDllNames =
        {
            "0harmony.dll", "bepinex.dll", "blueprinter.dll", "winhttp.dll",
            "doorstop.dll", "assembly-csharp.dll", "mscorlib.dll", "monomod.utils.dll"
        };

        private static readonly Regex OpenUrlRegex = new(@"\bOpenURL\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static ClientGuardReport EvaluateFile(string filePath, bool runAmsi = false)
        {
            var report = new ClientGuardReport { Engine = "ClientCapabilityGuard/1.1.0 (System.Reflection.Metadata + AMSI)" };
            if (!File.Exists(filePath))
            {
                report.AddBlock("FileError", filePath, "File does not exist.");
                return report;
            }

            string fileName = Path.GetFileName(filePath);
            string ext = Path.GetExtension(fileName).ToLowerInvariant();

            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            report.SizeBytes = fs.Length;
            if (fs.Length == 0)
            {
                report.AddBlock("EmptyPackage", fileName, "Package is empty.");
                return report;
            }
            if (fs.Length > MaxPackageBytes)
            {
                report.AddBlock("SizeLimit", fileName, "Package exceeds 500 MB limit.");
                return report;
            }

            report.Sha256 = Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
            fs.Position = 0;

            long cumulative = 0;
            if (ext == ".zip")
            {
                InspectZip(fileName, fs, report, ref cumulative, 0, runAmsi);
            }
            else if (ext is ".7z" or ".rar")
            {
                InspectSharpCompress(fileName, fs, report, ref cumulative, 0, runAmsi);
            }
            else if (ext == ".dll")
            {
                report.EntriesChecked = 1;
                byte[] buf = ReadStream(fs, fs.Length);
                MetadataCapabilityInspector.InspectAssembly(fileName, buf, report, runAmsi);
            }
            else if (ext == ".nobp")
            {
                report.EntriesChecked = 1;
                byte[] buf = ReadStream(fs, fs.Length);
                InspectNobp(fileName, buf, report, ref cumulative, 0, runAmsi);
            }
            else
            {
                report.AddBlock("InvalidExtension", fileName, $"Unsupported package extension '{ext}'.");
            }

            return report;
        }

        private static void InspectZip(string label, Stream stream, ClientGuardReport report, ref long cumulative, int depth, bool runAmsi)
        {
            if (depth > MaxDepth)
            {
                report.AddBlock("ArchiveLimit", label, "Nested archive depth exceeded.");
                return;
            }

            try
            {
                using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
                if (zip.Entries.Count == 0 || zip.Entries.Count > MaxEntries)
                {
                    report.AddBlock("ArchiveLimit", label, $"Invalid archive entry count: {zip.Entries.Count}");
                    return;
                }

                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                byte[] buf = new byte[81920];
                int before = report.EntriesChecked;
                foreach (var e in zip.Entries)
                {
                    if (string.IsNullOrEmpty(e.Name) && (e.FullName.EndsWith('/') || e.FullName.EndsWith('\\')))
                        continue;
                    HandleEntry(e.FullName, e.CompressedLength, () => e.Open(), seen, buf, report, ref cumulative, depth, runAmsi);
                }
                if (report.EntriesChecked == before && report.Decision != GuardDecision.Block)
                    report.AddBlock("EmptyPackage", label, "Archive contained no inspectable files.");
            }
            catch (Exception ex)
            {
                report.AddBlock("ArchiveError", label, ex.Message);
            }
        }

        private static void InspectSharpCompress(string label, Stream stream, ClientGuardReport report, ref long cumulative, int depth, bool runAmsi)
        {
            if (depth > MaxDepth)
            {
                report.AddBlock("ArchiveLimit", label, "Nested archive depth exceeded.");
                return;
            }

            try
            {
                using var archive = ArchiveFactory.OpenArchive(stream);
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                byte[] buf = new byte[81920];
                int before = report.EntriesChecked;
                int count = 0;

                // Sequential reader prevents O(N^2) solid .7z CPU bombs
                using var reader = archive.ExtractAllEntries();
                while (reader.MoveToNextEntry())
                {
                    var e = reader.Entry;
                    if (e.IsDirectory) continue;
                    count++;
                    if (count > MaxEntries)
                    {
                        report.AddBlock("ArchiveLimit", label, $"Archive exceeded entry limit ({MaxEntries}).");
                        return;
                    }
                    HandleEntry(e.Key ?? "", e.CompressedSize, () => reader.OpenEntryStream(), seen, buf, report, ref cumulative, depth, runAmsi);
                }
                if (report.EntriesChecked == before && report.Decision != GuardDecision.Block)
                    report.AddBlock("EmptyPackage", label, "Archive contained no inspectable files.");
            }
            catch (Exception ex)
            {
                report.AddBlock("ArchiveError", label, ex.Message);
            }
        }

        private static void HandleEntry(
            string rawPath,
            long compressedLength,
            Func<Stream> open,
            HashSet<string> seen,
            byte[] buf,
            ClientGuardReport report,
            ref long cumulative,
            int depth,
            bool runAmsi)
        {
            string norm = (rawPath ?? "").Replace('\\', '/');
            if (string.IsNullOrWhiteSpace(norm) || norm.StartsWith('/') || norm.Contains("..") || norm.Contains(':') || norm.Contains('\0'))
            {
                report.AddBlock("PathTraversal", norm, "Illegal path traversal or NTFS ADS colon.");
                return;
            }
            if (!seen.Add(norm))
            {
                report.AddBlock("DuplicateEntry", norm, "Case-insensitive duplicate archive entry.");
                return;
            }

            foreach (var seg in norm.Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                if (seg.EndsWith('.') || seg.EndsWith(' ') || seg.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format))
                {
                    report.AddBlock("BadFilename", norm, $"Unsafe filename segment '{seg}'.");
                    return;
                }
                int d = seg.IndexOf('.');
                string b = d >= 0 ? seg[..d] : seg;
                if (ReservedNames.Contains(b))
                {
                    report.AddBlock("BadFilename", norm, $"Windows reserved device name '{b}'.");
                    return;
                }
            }

            string fileName = Path.GetFileName(norm);
            string ext = Path.GetExtension(fileName).ToLowerInvariant();
            bool isAllowedDoc = false;

            if (fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) ||
                fileName.Equals("autorun.inf", StringComparison.OrdinalIgnoreCase) ||
                BlockedExts.Contains(ext))
            {
                report.AddBlock("BlockedFile", norm, $"Forbidden file or extension '{ext}'.");
                return;
            }
            if (string.IsNullOrEmpty(ext))
            {
                if (AllowedNoExtDocs.Contains(fileName)) isAllowedDoc = true;
                else
                {
                    report.AddBlock("BlockedFile", norm, $"Entry '{norm}' has no file extension.");
                    return;
                }
            }
            else if (!AllowedExts.Contains(ext))
            {
                report.AddBlock("BlockedFile", norm, $"Extension '{ext}' is not in client allowlist.");
                return;
            }

            if (ext == ".dll" && CoreDllNames.Contains(fileName.ToLowerInvariant()))
            {
                report.AddBlock("CoreShadowing", norm, $"Shadows core runtime DLL '{fileName}'.");
                return;
            }

            bool keepMem = ext is ".dll" or ".nobp" or ".zip" or ".7z" or ".rar" || isAllowedDoc;
            using var ms = keepMem ? new MemoryStream() : null;
            byte[] overlap = new byte[1100];
            int overlapLen = 0;
            byte[] win = new byte[1100 + 81920];
            long readTotal = 0;
            bool exceedsDoc = false;

            using (var es = open())
            {
                int n;
                while ((n = es.Read(buf, 0, buf.Length)) > 0)
                {
                    readTotal += n;
                    cumulative += n;
                    if (readTotal > MaxEntryBytes || cumulative > MaxPackageBytes)
                    {
                        report.AddBlock("SizeLimit", norm, "Decompressed size exceeded safety limit.");
                        return;
                    }
                    if (keepMem)
                    {
                        if (isAllowedDoc && readTotal > MaxPlainDocBytes) exceedsDoc = true;
                        else ms.Write(buf, 0, n);
                    }
                    else
                    {
                        // Sliding-window PE/ELF scan on ANY non-DLL entry (defeats 0x00+PE and >16 MB bypasses)
                        Buffer.BlockCopy(overlap, 0, win, 0, overlapLen);
                        Buffer.BlockCopy(buf, 0, win, overlapLen, n);
                        int wlen = overlapLen + n;
                        if (ContainsPeOrElf(win, wlen))
                        {
                            report.AddBlock("DisguisedBinary", norm, "Non-DLL entry contains embedded PE/ELF executable header.");
                            return;
                        }
                        int keep = Math.Min(wlen, overlap.Length);
                        Buffer.BlockCopy(win, wlen - keep, overlap, 0, keep);
                        overlapLen = keep;
                    }
                }
            }

            // Ratio bomb check (>100:1 when decompressed > 10 MB)
            if (readTotal > 10L * 1024L * 1024L && compressedLength > 0 && ((double)readTotal / compressedLength) > 100.0)
            {
                report.AddBlock("ArchiveBomb", norm, $"Extreme compression ratio ({(double)readTotal / compressedLength:F0}:1).");
                return;
            }

            report.EntriesChecked++;

            if (isAllowedDoc)
            {
                if (exceedsDoc) { report.AddBlock("BlockedFile", norm, "Extensionless doc exceeds 256 KB."); return; }
                byte[] dBytes = ms.ToArray();
                if (Array.IndexOf(dBytes, (byte)0) >= 0 || ContainsPeOrElf(dBytes, dBytes.Length))
                    report.AddBlock("DisguisedBinary", norm, "Extensionless doc contains binary/executable bytes.");
                return;
            }

            if (ext == ".dll")
                MetadataCapabilityInspector.InspectAssembly(norm, ms.ToArray(), report, runAmsi);
            else if (ext == ".nobp")
                InspectNobp(norm, ms.ToArray(), report, ref cumulative, depth + 1, runAmsi);
            else if (ext == ".zip")
            {
                ms.Position = 0;
                InspectZip(norm, ms, report, ref cumulative, depth + 1, runAmsi);
            }
            else if (ext is ".7z" or ".rar")
            {
                ms.Position = 0;
                InspectSharpCompress(norm, ms, report, ref cumulative, depth + 1, runAmsi);
            }
        }

        private static void InspectNobp(string label, byte[] bytes, ClientGuardReport report, ref long cumulative, int depth, bool runAmsi)
        {
            if (bytes.Length == 0 || ContainsPeOrElf(bytes, bytes.Length))
            {
                report.AddBlock("DisguisedBinary", label, "Invalid or executable .nobp file (PE/ELF detected).");
                return;
            }
            if (bytes.Length >= 4 && bytes[0] == 0x50 && bytes[1] == 0x4B && bytes[2] == 0x03 && bytes[3] == 0x04)
            {
                using var ms = new MemoryStream(bytes);
                InspectZip(label, ms, report, ref cumulative, depth, runAmsi);
                return;
            }
            if (bytes.Length >= 8 && Encoding.ASCII.GetString(bytes, 0, 7) == "UnityFS")
            {
                report.AddCapability("UnityAssetBundle");
                int scanLen = Math.Min(bytes.Length, 16 * 1024 * 1024);
                string ascii = Encoding.ASCII.GetString(bytes, 0, scanLen);
                if (OpenUrlRegex.IsMatch(ascii) &&
                    (ascii.Contains("UnityEvent", StringComparison.OrdinalIgnoreCase) ||
                     ascii.Contains("PersistentCall", StringComparison.OrdinalIgnoreCase)))
                {
                    report.AddBlock("AssetPayload", label, "UnityFS .nobp contains UnityEvent referencing OpenURL.");
                }
                return;
            }
            int idx = 0;
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) idx = 3;
            while (idx < bytes.Length && bytes[idx] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n') idx++;
            if (idx < bytes.Length && bytes[idx] is (byte)'{' or (byte)'[')
            {
                try { using var _ = JsonDocument.Parse(bytes.AsMemory(idx), new JsonDocumentOptions { MaxDepth = 64 }); return; }
                catch { report.AddBlock("MalformedNobp", label, "JSON .nobp is malformed."); return; }
            }
            report.AddBlock("MalformedNobp", label, "Unrecognized .nobp header.");
        }

        private static bool ContainsPeOrElf(byte[] d, int len)
        {
            if (len < 16) return false;
            int limitPe = len - 0x44;
            for (int i = 0; i <= len - 16; i++)
            {
                byte b = d[i];
                if (b == 'M' && i <= limitPe && d[i + 1] == 'Z')
                {
                    int off = d[i + 0x3C] | (d[i + 0x3D] << 8) | (d[i + 0x3E] << 16) | (d[i + 0x3F] << 24);
                    if (off >= 0x40 && off <= 0x400 && i + off + 4 <= len &&
                        d[i + off] == 'P' && d[i + off + 1] == 'E' && d[i + off + 2] == 0 && d[i + off + 3] == 0)
                        return true;
                }
                else if (b == 0x7F && d[i + 1] == 'E' && d[i + 2] == 'L' && d[i + 3] == 'F' &&
                         (d[i + 4] == 1 || d[i + 4] == 2) && (d[i + 5] == 1 || d[i + 5] == 2))
                {
                    return true;
                }
            }
            return false;
        }

        private static byte[] ReadStream(Stream s, long len)
        {
            byte[] b = new byte[len];
            int off = 0;
            while (off < b.Length)
            {
                int r = s.Read(b, off, b.Length - off);
                if (r <= 0) break;
                off += r;
            }
            if (off != b.Length) Array.Resize(ref b, off);
            return b;
        }
    }
}
