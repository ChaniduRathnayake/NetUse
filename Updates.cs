using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace NetUse;

/// <summary>A newer release. <see cref="Setup"/> is null when the release has no installer that can be checked.</summary>
public sealed record UpdateInfo(Version Version, string Page, SetupFile? Setup);

/// <summary>The release's installer, with the size and SHA-256 that GitHub lists for it.</summary>
public sealed record SetupFile(string Url, long Size, string Sha256);

/// <summary>
/// "Is there a newer NetUse?" from the project's GitHub releases, and the one-click update. Nothing is downloaded or run
/// until the user clicks "Update now". The installer then comes only from this project's releases, goes into the
/// admin-only data folder, and runs only if its size and SHA-256 are the ones GitHub lists. That catches a damaged or
/// swapped download, but not a release published by someone who got into the GitHub account: that needs signed releases.
/// </summary>
public static class Updates
{
    public const string Api = "https://api.github.com/repos/ChaniduRathnayake/NetUse/releases/latest";
    private const string Site = "https://github.com/ChaniduRathnayake/NetUse/";
    private const long MaxSize = 400L * 1024 * 1024;

    public static Version Current => Normalize(typeof(Updates).Assembly.GetName().Version ?? new Version(0, 0));

    private static string SetupPath => Path.Combine(Database.Dir, "update-setup.exe");

    private static HttpClient Client(TimeSpan timeout)
    {
        var http = new HttpClient(new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(15) }) { Timeout = timeout };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("NetUse");
        return http;
    }

    /// <summary>The newer release, or null when up to date or unknown.</summary>
    public static async Task<UpdateInfo?> CheckAsync(CancellationToken ct)
    {
        using var http = Client(TimeSpan.FromSeconds(15));
        http.MaxResponseContentBufferSize = 512 * 1024;
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return Parse(await http.GetStringAsync(Api, ct), Current);
    }

    public static UpdateInfo? Parse(string body, Version current)
    {
        using var doc = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 16 });
        var r = doc.RootElement;
        if (Flag(r, "draft") || Flag(r, "prerelease")) return null;
        // "v1.7.0" or "v1.7". A bare "v3" is ignored: it was once the third release, not version 3
        if (!Version.TryParse(Text(r, "tag_name").TrimStart('v', 'V'), out var tag)) return null;
        var v = Normalize(tag);
        if (v <= Normalize(current)) return null;
        // only ever point at this project's own release pages
        string page = Text(r, "html_url");
        if (!page.StartsWith(Site + "releases/", StringComparison.OrdinalIgnoreCase)) page = Site + "releases/latest";
        return new UpdateInfo(v, page, FindSetup(r, v));
    }

    private static SetupFile? FindSetup(JsonElement release, Version v)
    {
        if (!release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;
        foreach (var a in assets.EnumerateArray())
        {
            if (Text(a, "name") != $"NetUse-{v}-setup-win-x64.exe") continue;
            string url = Text(a, "browser_download_url"), digest = Text(a, "digest");
            long size = a.TryGetProperty("size", out var s) && s.TryGetInt64(out long n) ? n : 0;
            if (!url.StartsWith(Site + "releases/download/", StringComparison.OrdinalIgnoreCase) || size <= 0 || size > MaxSize) return null;
            if (digest.Length != 71 || !digest.StartsWith("sha256:", StringComparison.Ordinal)) return null;
            return new SetupFile(url, size, digest[7..]);
        }
        return null;
    }

    /// <summary>True when this copy was installed with the installer (a portable copy can't be updated by it).</summary>
    public static bool Installed()
    {
        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var k = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{3A64336F-0826-4973-96D1-E9E5D9120357}_is1");
            return k?.GetValue("InstallLocation") is string dir && dir.Length > 0 && Environment.ProcessPath is { } exe
                && string.Equals(Path.GetFullPath(dir).TrimEnd('\\'), Path.GetDirectoryName(exe), StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    /// <summary>Downloads the installer into the admin-only data folder and checks it. Returns its path.</summary>
    public static async Task<string> DownloadAsync(SetupFile setup, IProgress<int> progress, CancellationToken ct)
    {
        await FetchAsync(setup, SetupPath, progress, ct);
        return SetupPath;
    }

    /// <summary>Downloads to a file; throws, and leaves no file behind, unless size and SHA-256 match.</summary>
    public static async Task FetchAsync(SetupFile setup, string file, IProgress<int>? progress, CancellationToken ct)
    {
        bool ok = false;
        File.Delete(file);
        try
        {
            using var http = Client(Timeout.InfiniteTimeSpan);
            using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct); // gives up when nothing arrives for a minute
            idle.CancelAfter(TimeSpan.FromMinutes(1));
            using var res = await OpenAsync(http, new Uri(setup.Url), idle.Token);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long total = 0;
            using (var input = await res.Content.ReadAsStreamAsync(idle.Token))
            using (var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var buf = new byte[128 * 1024];
                int n, shown = -1;
                while ((n = await input.ReadAsync(buf, idle.Token)) > 0)
                {
                    idle.CancelAfter(TimeSpan.FromMinutes(1));
                    total += n;
                    if (total > setup.Size) throw new InvalidDataException("The download is larger than GitHub lists.");
                    sha.AppendData(buf, 0, n);
                    await output.WriteAsync(buf.AsMemory(0, n), idle.Token);
                    int pct = (int)(total * 100 / setup.Size);
                    if (pct != shown) progress?.Report(shown = pct);
                }
            }
            if (total != setup.Size || !Convert.ToHexString(sha.GetHashAndReset()).Equals(setup.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The download doesn't match the size and SHA-256 that GitHub lists.");
            ok = true;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException("The download stopped."); }
        finally { if (!ok) try { File.Delete(file); } catch { } }
    }

    /// <summary>Follows GitHub's redirect to its file servers, and nowhere else.</summary>
    private static async Task<HttpResponseMessage> OpenAsync(HttpClient http, Uri url, CancellationToken ct)
    {
        for (int i = 0; i < 5; i++)
        {
            if (!TrustedHost(url)) throw new InvalidDataException($"The download was sent to another site ({url.Host}).");
            var res = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            if (res.StatusCode is HttpStatusCode.Moved or HttpStatusCode.Found or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect
                or HttpStatusCode.PermanentRedirect && res.Headers.Location is { } next)
            {
                url = new Uri(url, next);
                res.Dispose();
                continue;
            }
            try { return res.EnsureSuccessStatusCode(); }
            catch { res.Dispose(); throw; }
        }
        throw new InvalidDataException("Too many redirects.");
    }

    public static bool TrustedHost(Uri u) => u.Scheme == Uri.UriSchemeHttps && u.IsDefaultPort &&
        (u.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase));

    /// <summary>Starts the checked installer. It shows its progress, replaces NetUse (which must exit now) and starts it again.</summary>
    public static void Install(string file)
    {
        var psi = new ProcessStartInfo(file) { UseShellExecute = false, WorkingDirectory = Environment.SystemDirectory };
        foreach (var a in new[] { "/SILENT", "/NORESTART", "/RELAUNCH=1" }) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("The installer didn't start.");
    }

    /// <summary>Removes the installer of an earlier update.</summary>
    public static void CleanUp()
    {
        try { File.Delete(SetupPath); } catch { /* still closing: next time */ }
    }

    private static string Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";
    private static bool Flag(JsonElement e, string name) => e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.True;
    private static Version Normalize(Version v) => new(v.Major, Math.Max(0, v.Minor), Math.Max(0, v.Build));
}
