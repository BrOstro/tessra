using System.Net.Http.Headers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Tessra.Tests;

/// <summary>Runs the real app against a temporary data directory (real SQLite file, real local storage).</summary>
public sealed class TessraFactory : WebApplicationFactory<Program>
{
    public const string BaseUrl = "http://tessra.test";
    public const string UploadToken = "test-upload-token-0123456789abcdefghijklmnop";
    public const string AdminPassword = "correct horse battery staple";

    public string DataDir { get; }
    public string WebRoot { get; }
    public long MaxUploadBytes { get; init; } = 1024 * 1024;

    /// <summary>Leave the data directory behind on dispose, so another factory can start on it.</summary>
    public bool KeepData { get; init; }

    public TessraFactory(string? dataDir = null)
    {
        DataDir = dataDir ?? Directory.CreateTempSubdirectory("tessra-test-").FullName;
        WebRoot = Directory.CreateDirectory(Path.Combine(DataDir, "wwwroot")).FullName;
        File.WriteAllText(Path.Combine(WebRoot, "index.html"), "<!doctype html><title>spa-index</title>");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseWebRoot(WebRoot);
        builder.UseSetting("Tessra:BaseUrl", BaseUrl);
        builder.UseSetting("Tessra:DataDirectory", DataDir);
        builder.UseSetting("Tessra:MaxUploadBytes", MaxUploadBytes.ToString(System.Globalization.CultureInfo.InvariantCulture));
        builder.UseSetting("Tessra:MinFreeDiskBytes", "0");
        builder.UseSetting("Tessra:Spike:UploadToken", UploadToken);
        builder.UseSetting("Tessra:Spike:AdminPassword", AdminPassword);
    }

    public HttpClient TokenClient()
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri(BaseUrl), AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", UploadToken);
        return client;
    }

    public HttpClient AnonymousClient() =>
        CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri(BaseUrl), AllowAutoRedirect = false });

    public IEnumerable<string> StoredObjects() =>
        Directory.EnumerateFiles(Path.Combine(DataDir, "blobs"), "*", SearchOption.AllDirectories);

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (KeepData)
        {
            return;
        }
        try
        {
            Directory.Delete(DataDir, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
