using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace NOHub.Scanner
{
    public sealed record ScanViolation(
        [property: JsonPropertyName("rule")] string Rule,
        [property: JsonPropertyName("severity")] string Severity,
        [property: JsonPropertyName("file")] string File,
        [property: JsonPropertyName("target")] string Target,
        [property: JsonPropertyName("detail")] string Detail);

    public sealed record ScanWarning(
        [property: JsonPropertyName("rule")] string Rule,
        [property: JsonPropertyName("file")] string File,
        [property: JsonPropertyName("target")] string Target,
        [property: JsonPropertyName("detail")] string Detail);

    public sealed record DetectedPluginInfo(
        [property: JsonPropertyName("guid")] string Guid,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("version")] string Version);

    public sealed class ScanReport
    {
        [JsonPropertyName("scanner_version")]
        public string ScannerVersion { get; set; } = "native";

        [JsonPropertyName("policy_version")]
        public string PolicyVersion { get; set; } = "";

        [JsonPropertyName("passed")]
        public bool Passed => Violations.Count == 0;

        [JsonPropertyName("sha256")]
        public string Sha256 { get; set; } = "";

        [JsonPropertyName("size_bytes")]
        public long SizeBytes { get; set; }

        [JsonPropertyName("files_scanned")]
        public int FilesScanned { get; set; }

        [JsonPropertyName("dlls_scanned")]
        public int DllsScanned { get; set; }

        [JsonPropertyName("detected_plugins")]
        public List<DetectedPluginInfo> DetectedPlugins { get; set; } = new();

        [JsonPropertyName("violations")]
        public List<ScanViolation> Violations { get; set; } = new();

        [JsonPropertyName("warnings")]
        public List<ScanWarning> Warnings { get; set; } = new();
    }

    /// <summary>
    /// Thin client wrapper with ZERO embedded scanner heuristics.
    /// Official catalog mods are verified via Ed25519 signature.
    /// Local Drag & Drop / third-party mods are scanned by the external NativeAOT binary (nohub-scan.exe).
    /// </summary>
    public static class ModSecurityScanner
    {
        public const long MaxArchiveBytes = 500L * 1024L * 1024L;

        private static readonly Regex ReleaseUrlRegex = new(
            @"^https://github\.com/[a-zA-Z0-9_.-]+/[a-zA-Z0-9_.-]+/releases/download/[^/\s]+/[^/\s]+\.(zip|7z|rar|dll|nobp)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly HashSet<string> AllowedHosts = new(StringComparer.OrdinalIgnoreCase)
        {
            "github.com",
            "objects.githubusercontent.com",
            "release-assets.githubusercontent.com"
        };

        private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

        public static bool ValidateReleaseUrl(string url, out string error)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                error = "Download URL is empty.";
                return false;
            }
            if (!ReleaseUrlRegex.IsMatch(url.Trim()))
            {
                error = "URL must be a direct GitHub Release asset link: https://github.com/<owner>/<repo>/releases/download/<tag>/<file.(zip|7z|rar|dll|nobp)>";
                return false;
            }
            error = null;
            return true;
        }

        public static string ComputeSha256(string filePath)
        {
            using var fs = File.OpenRead(filePath);
            return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
        }

        public static async Task<string> DownloadVerifiedReleaseAsync(
            string url, string destinationPath, CancellationToken ct = default, IProgress<int> progress = null)
        {
            if (!ValidateReleaseUrl(url, out string urlErr))
                throw new InvalidOperationException(urlErr);

            using var handler = new HttpClientHandler { AllowAutoRedirect = false };
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(3) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("NOHub/0.9.1");

            string currentUrl = url.Trim();
            HttpResponseMessage resp = null;

            for (int hop = 0; hop < 5; hop++)
            {
                var uri = new Uri(currentUrl);
                if (!uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) ||
                    !AllowedHosts.Contains(uri.Host) ||
                    !string.IsNullOrEmpty(uri.UserInfo) ||
                    (uri.Port != 443 && !uri.IsDefaultPort))
                {
                    throw new InvalidOperationException($"Blocked disallowed download target: {uri}");
                }

                resp = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
                if ((int)resp.StatusCode is 301 or 302 or 303 or 307 or 308 && resp.Headers.Location != null)
                {
                    var next = resp.Headers.Location.IsAbsoluteUri ? resp.Headers.Location : new Uri(uri, resp.Headers.Location);
                    resp.Dispose();
                    resp = null;
                    currentUrl = next.ToString();
                    continue;
                }
                break;
            }

            if (resp == null || !resp.IsSuccessStatusCode)
            {
                int code = (int)(resp?.StatusCode ?? 0);
                resp?.Dispose();
                throw new InvalidOperationException(resp == null
                    ? "Download failed: exceeded maximum redirect hops (5)."
                    : $"Download failed with HTTP status {code}.");
            }

            using (resp)
            {
                if (resp.Content.Headers.ContentLength is > MaxArchiveBytes)
                    throw new InvalidOperationException("Remote file exceeds 500 MB safety limit.");

                Directory.CreateDirectory(Path.GetDirectoryName(destinationPath));
                await using var net = await resp.Content.ReadAsStreamAsync(ct);
                await using var fs = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None);

                long? expected = resp.Content.Headers.ContentLength;
                int lastPct = -1;
                byte[] buf = new byte[81920];
                long total = 0;
                int read;
                while ((read = await net.ReadAsync(buf, ct)) > 0)
                {
                    total += read;
                    if (total > MaxArchiveBytes)
                        throw new InvalidOperationException("Download exceeded 500 MB safety limit.");
                    await fs.WriteAsync(buf.AsMemory(0, read), ct);
                    if (progress != null && expected is > 0)
                    {
                        int pct = (int)Math.Clamp(total * 100L / expected.Value, 0, 100);
                        if (pct != lastPct)
                        {
                            lastPct = pct;
                            progress.Report(pct);
                        }
                    }
                }
                progress?.Report(100);
            }

            return destinationPath;
        }

        /// <summary>
        /// Invokes the standalone NativeAOT scanner binary (nohub-scan.exe) next to NOHub.exe.
        /// Fail-closed: if nohub-scan.exe is missing or crashes, the file is rejected.
        /// </summary>
        public static ScanReport ScanFile(string filePath)
        {
            var fallback = new ScanReport();
            if (!File.Exists(filePath))
            {
                fallback.Violations.Add(new ScanViolation("FileMissing", "Critical", filePath, filePath, "File does not exist."));
                return fallback;
            }

            fallback.Sha256 = ComputeSha256(filePath);
            fallback.SizeBytes = new FileInfo(filePath).Length;

            string baseDir = Path.GetDirectoryName(Environment.ProcessPath) ?? AppDomain.CurrentDomain.BaseDirectory;
            string scannerExe = Path.Combine(baseDir, "nohub-scan.exe");
            if (!File.Exists(scannerExe))
            {
                fallback.Violations.Add(new ScanViolation("ScannerMissing", "Critical", "nohub-scan.exe", "NativeScanner",
                    "Local NativeAOT scanner (nohub-scan.exe) is missing next to NOHub.exe. Reinstall NOHub from official GitHub Releases."));
                return fallback;
            }

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = scannerExe,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                psi.ArgumentList.Add("scan-file");
                psi.ArgumentList.Add(filePath);

                using var proc = Process.Start(psi);
                if (proc == null)
                {
                    fallback.Violations.Add(new ScanViolation("ScannerError", "Critical", "nohub-scan.exe", "Launch", "Failed to start native scanner."));
                    return fallback;
                }

                string stdout = proc.StandardOutput.ReadToEnd();
                if (!proc.WaitForExit(90_000))
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    fallback.Violations.Add(new ScanViolation("ScannerTimeout", "Critical", "nohub-scan.exe", "Timeout", "Native scanner timed out (90s)."));
                    return fallback;
                }

                if (string.IsNullOrWhiteSpace(stdout))
                {
                    fallback.Violations.Add(new ScanViolation("ScannerError", "Critical", "nohub-scan.exe", "EmptyOutput", $"Native scanner exited with code {proc.ExitCode}."));
                    return fallback;
                }

                var parsed = JsonSerializer.Deserialize<ScanReport>(stdout, JsonOpts);
                if (parsed == null)
                {
                    fallback.Violations.Add(new ScanViolation("ScannerError", "Critical", "nohub-scan.exe", "ParseError", "Could not parse native scanner JSON output."));
                    return fallback;
                }
                return parsed;
            }
            catch (Exception ex)
            {
                fallback.Violations.Add(new ScanViolation("ScannerError", "Critical", "nohub-scan.exe", "Runtime", ex.Message));
                return fallback;
            }
        }
    }
}
