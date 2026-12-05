using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Avenvail.Api.Data;
using Avenvail.Api.Security;

namespace Avenvail.Tests;

/// <summary>Upload requests: links that let people without an account send files to the owner.</summary>
public sealed class UploadLinkTests
{
    private static async Task<JsonElement> CreateAsync(HttpClient owner, object body)
    {
        var response = await owner.PostAsJsonAsync("/api/v1/upload-links", body);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static string PathOf(JsonElement link) => new Uri(link.GetProperty("url").GetString()!).AbsolutePath;

    private static MultipartFormDataContent Files(params (string Name, string Text)[] files)
    {
        var form = new MultipartFormDataContent();
        foreach (var (name, text) in files)
        {
            form.Add(new ByteArrayContent(Encoding.UTF8.GetBytes(text)), "file", name);
        }
        return form;
    }

    private static async Task<List<StoredFile>> FilesAsync(AvenvailFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AvenvailDbContext>();
        return await db.Files.AsNoTracking().Include(f => f.Shares).OrderBy(f => f.CreatedAt).ToListAsync();
    }

    private static async Task<JsonElement> ListedAsync(HttpClient owner, string id) =>
        (await owner.GetFromJsonAsync<JsonElement>("/api/v1/upload-links")).GetProperty("items").EnumerateArray().Single(i => i.GetProperty("id").GetString() == id);

    [Fact]
    public async Task Uploads_land_privately_in_the_chosen_folder()
    {
        await using var factory = new AvenvailFactory();
        using var owner = factory.TokenClient(factory.IssueToken([.. AvenvailClaims.AllScopes]));
        using var anon = factory.AnonymousClient();
        var folder = await (await owner.PostAsJsonAsync("/api/v1/folders", new { name = "From Alex" })).Content.ReadFromJsonAsync<JsonElement>();
        var link = await CreateAsync(owner, new { title = "Tax papers for 2026", message = "Anything from the bank, please.\nThanks!", folderId = folder.GetProperty("id").GetString() });
        var path = PathOf(link);
        Assert.StartsWith("/u/", path, StringComparison.Ordinal);

        var page = await anon.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains("<h1>Tax papers for 2026</h1>", html, StringComparison.Ordinal);
        Assert.Contains("enctype=\"multipart/form-data\"", html, StringComparison.Ordinal);
        Assert.Contains("default-src 'none'", page.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);

        var sent = await anon.PostAsync(path, Files(("statement.txt", "balance"), ("../../evil.txt", "x")));
        Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        Assert.Contains("2 files sent", await sent.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        var files = await FilesAsync(factory);
        Assert.Equal(["statement.txt", "evil.txt"], files.Select(f => f.DisplayName));
        Assert.All(files, f =>
        {
            Assert.Equal(folder.GetProperty("id").GetGuid(), f.FolderId);
            Assert.Empty(f.Shares);
            Assert.Equal(factory.AdminId(), f.OwnerId);
        });
        var listed = await ListedAsync(owner, link.GetProperty("id").GetString()!);
        Assert.Equal(2, listed.GetProperty("files").GetInt32());
        Assert.Equal(8, listed.GetProperty("bytes").GetInt64());
        Assert.NotEqual(JsonValueKind.Null, listed.GetProperty("lastUsedAt").ValueKind);
    }

    [Fact]
    public async Task File_limits_hold_across_and_within_requests()
    {
        await using var factory = new AvenvailFactory();
        using var owner = factory.TokenClient(factory.IssueToken([.. AvenvailClaims.AllScopes]));
        using var anon = factory.AnonymousClient();
        var link = await CreateAsync(owner, new { title = "Two files", maxFiles = 2 });
        var path = PathOf(link);

        Assert.Contains("2 more files accepted", await anon.GetStringAsync(path), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await anon.PostAsync(path, Files(("a.txt", "a")))).StatusCode);
        var second = await anon.PostAsync(path, Files(("b.txt", "b"), ("c.txt", "c")));
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var html = await second.Content.ReadAsStringAsync();
        Assert.Contains("1 file sent", html, StringComparison.Ordinal);
        Assert.Contains("role=\"alert\"", html, StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.Gone, (await anon.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Gone, (await anon.PostAsync(path, Files(("d.txt", "d")))).StatusCode);
        Assert.Equal(["a.txt", "b.txt"], (await FilesAsync(factory)).Select(f => f.DisplayName));
        Assert.False((await ListedAsync(owner, link.GetProperty("id").GetString()!)).GetProperty("active").GetBoolean());
    }

    [Fact]
    public async Task Files_over_the_size_limit_are_refused_and_not_counted()
    {
        await using var factory = new AvenvailFactory();
        using var owner = factory.TokenClient(factory.IssueToken([.. AvenvailClaims.AllScopes]));
        using var anon = factory.AnonymousClient();
        var link = await CreateAsync(owner, new { title = "Small", maxFiles = 1, maxFileBytes = 10 });
        var path = PathOf(link);

        var refused = await anon.PostAsync(path, Files(("big.txt", new string('x', 11))));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        Assert.Contains("larger than 10 bytes", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Empty(await FilesAsync(factory));
        Assert.Equal(0, (await ListedAsync(owner, link.GetProperty("id").GetString()!)).GetProperty("files").GetInt32());

        Assert.Equal(HttpStatusCode.OK, (await anon.PostAsync(path, Files(("ok.txt", "0123456789")))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await anon.PostAsync(PathOf(await CreateAsync(owner, new { title = "Empty" })), new FormUrlEncodedContent([]))).StatusCode);
    }

    [Fact]
    public async Task Revoked_expired_and_disabled_links_take_nothing()
    {
        await using var factory = new AvenvailFactory();
        using var owner = factory.TokenClient(factory.IssueToken([.. AvenvailClaims.AllScopes]));
        using var anon = factory.AnonymousClient();
        var revoked = await CreateAsync(owner, new { title = "Revoked" });
        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync($"/api/v1/upload-links/{revoked.GetProperty("id").GetString()}")).StatusCode);
        var expired = await CreateAsync(owner, new { title = "Expired", expiresAt = DateTime.UtcNow.AddHours(1) });
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AvenvailDbContext>();
            var id = expired.GetProperty("id").GetGuid();
            await db.UploadLinks.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.ExpiresAt, DateTime.UtcNow.AddSeconds(-1)));
        }

        foreach (var link in new[] { revoked, expired })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await anon.GetAsync(PathOf(link))).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await anon.PostAsync(PathOf(link), Files(("a.txt", "a")))).StatusCode);
        }
        Assert.Equal(HttpStatusCode.NotFound, (await anon.GetAsync("/u/" + new string('A', 43))).StatusCode);
        Assert.Empty(await FilesAsync(factory));
    }

    [Fact]
    public async Task Uploads_are_rate_limited_per_address()
    {
        await using var factory = new AvenvailFactory();
        using var owner = factory.TokenClient(factory.IssueToken([.. AvenvailClaims.AllScopes]));
        using var anon = factory.AnonymousClient();
        var path = PathOf(await CreateAsync(owner, new { title = "Busy" }));
        for (var i = 0; i < Avenvail.Api.Sharing.UploadLinkEndpoints.RequestsPerMinute; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await anon.PostAsync(path, Files(($"{i}.txt", "x")))).StatusCode);
        }
        Assert.Equal(HttpStatusCode.TooManyRequests, (await anon.PostAsync(path, Files(("late.txt", "x")))).StatusCode);
    }

    [Theory]
    [InlineData("{\"title\":\"\"}")]
    [InlineData("{\"title\":\"x\",\"maxFiles\":0}")]
    [InlineData("{\"title\":\"x\",\"maxFileBytes\":0}")]
    [InlineData("{\"title\":\"x\",\"maxFileBytes\":999999999999}")]
    [InlineData("{\"title\":\"x\",\"expiresAt\":\"2020-01-01T00:00:00Z\"}")]
    [InlineData("{\"title\":\"x\",\"folderId\":\"0195f0a0-0000-7000-8000-000000000000\"}")]
    public async Task Invalid_requests_are_refused(string body)
    {
        await using var factory = new AvenvailFactory();
        using var owner = factory.TokenClient(factory.IssueToken([.. AvenvailClaims.AllScopes]));
        var response = await owner.PostAsync("/api/v1/upload-links", new StringContent(body, Encoding.UTF8, "application/json"));
        Assert.True(response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound, response.StatusCode.ToString());
    }

    [Fact]
    public async Task Other_users_cannot_see_or_revoke_a_link()
    {
        await using var factory = new AvenvailFactory();
        using var owner = factory.TokenClient(factory.IssueToken([.. AvenvailClaims.AllScopes]));
        var link = await CreateAsync(owner, new { title = "Mine" });
        var otherId = factory.CreateUser("other");
        using var other = factory.TokenClient(factory.IssueToken(otherId, [.. AvenvailClaims.AllScopes]));
        Assert.Empty((await other.GetFromJsonAsync<JsonElement>("/api/v1/upload-links")).GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"/api/v1/upload-links/{link.GetProperty("id").GetString()}")).StatusCode);
    }
}
