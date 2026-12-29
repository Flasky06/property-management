using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace PropertyManagement.Tests;

public sealed class DocumentTests(ApiHost host) : IClassFixture<ApiHost>
{
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7 test file");

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_document_can_be_uploaded_listed_downloaded_and_voided_for_each_kind_of_record()
    {
        var administrator = (await host.AddOrganizationAsync()).Administrator;
        var user = await host.AddUserAsync(administrator, "Viewer");
        var property = await CreateAsync(administrator, "properties", ApiTests.NewProperty("P1"));
        var kind = (await administrator.GetFromJsonAsync<JsonElement>("/api/v1/unit-kinds", Cancellation))[0].GetProperty("id").GetGuid();
        var category = await CreateAsync(administrator, $"properties/{property}/unit-categories", new { name = "Rooms", unitKindId = kind, lettingMode = "WholeUnit" });
        var unit = await CreateAsync(administrator, $"properties/{property}/units", new { unitCategoryId = category, unitNumber = "A1" });

        foreach (var owner in new[] { $"parties/{await AddPartyAsync(administrator)}", $"users/{user.Id}", $"properties/{property}", $"units/{unit}" })
        {
            var uploaded = await UploadAsync(administrator, owner, "ID copy.pdf", Pdf, "Front page");
            Assert.Equal(HttpStatusCode.Created, uploaded.StatusCode);
            var download = await administrator.GetAsync(uploaded.Headers.Location, Cancellation);
            Assert.Equal(Pdf, await download.Content.ReadAsByteArrayAsync(Cancellation));

            var listed = Assert.Single((await administrator.GetFromJsonAsync<JsonElement>($"/api/v1/{owner}/documents", Cancellation)).EnumerateArray());
            Assert.Equal(("ID copy.pdf", "Front page", Pdf.Length), (listed.GetProperty("fileName").GetString(), listed.GetProperty("description").GetString(), listed.GetProperty("sizeBytes").GetInt32()));

            var address = $"/api/v1/{owner}/documents/{listed.GetProperty("id").GetGuid()}";
            Assert.Equal(HttpStatusCode.BadRequest, (await VoidAsync(administrator, address, "")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await VoidAsync(administrator, address, "Wrong person")).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await VoidAsync(administrator, address, "Again")).StatusCode);
            Assert.Equal(0, (await administrator.GetFromJsonAsync<JsonElement>($"/api/v1/{owner}/documents", Cancellation)).GetArrayLength());

            var kept = Assert.Single((await administrator.GetFromJsonAsync<JsonElement>($"/api/v1/{owner}/documents?includeVoided=true", Cancellation)).EnumerateArray());
            Assert.Equal("Wrong person", kept.GetProperty("voided").GetProperty("reason").GetString());
            Assert.Equal(HttpStatusCode.OK, (await administrator.GetAsync(uploaded.Headers.Location, Cancellation)).StatusCode);
        }
    }

    [Fact]
    public async Task Downloads_are_saved_as_files_and_not_kept_by_the_browser()
    {
        var administrator = (await host.AddOrganizationAsync()).Administrator;
        var uploaded = await UploadAsync(administrator, $"parties/{await AddPartyAsync(administrator)}", @"C:\Users\Test\scan.pdf", Pdf);

        var download = await administrator.GetAsync(uploaded.Headers.Location, Cancellation);

        Assert.Equal("application/pdf", download.Content.Headers.ContentType?.MediaType);
        Assert.Equal(("attachment", "scan.pdf"), (download.Content.Headers.ContentDisposition?.DispositionType, download.Content.Headers.ContentDisposition?.FileName));
        Assert.Equal("nosniff", Assert.Single(download.Headers.GetValues("X-Content-Type-Options")));
        Assert.True(download.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task Only_real_PDF_image_and_Word_files_are_accepted()
    {
        var administrator = (await host.AddOrganizationAsync()).Administrator;
        var owner = $"parties/{await AddPartyAsync(administrator)}";
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1], jpg = [0xFF, 0xD8, 0xFF, 0xE0], program = [0x4D, 0x5A, 0x90, 0x00];

        foreach (var (name, content) in new[] { ("a.png", png), ("a.JPG", jpg), ("a.docx", Zip("word/document.xml")) })
        {
            Assert.Equal(HttpStatusCode.Created, (await UploadAsync(administrator, owner, name, content)).StatusCode);
        }

        foreach (var (name, content) in new[]
        {
            ("a.pdf", program), ("a.exe", program), ("a.html", Encoding.ASCII.GetBytes("<script>")), ("a.pdf", png), ("a.docx", Zip("other.txt")),
            ("a.docx", program), ("a.docx", Zip("word/document.xml")[..^10]), ("a.docx", []), ("a.pdf", []), ("a", Pdf), ("a.pdf", [.. Pdf, .. new byte[13 * 1024 * 1024]]),
        })
        {
            var problem = await ApiTests.ReadProblemAsync(await UploadAsync(administrator, owner, name, content), HttpStatusCode.BadRequest);
            Assert.Equal("file", Assert.Single(problem.GetProperty("errors").EnumerateObject()).Name);
        }
    }

    [Fact]
    public async Task Access_to_properties_does_not_open_a_tenants_documents()
    {
        var administrator = (await host.AddOrganizationAsync()).Administrator;
        var caretaker = (await host.AddUserAsync(administrator, "Caretaker")).Client;
        var viewer = (await host.AddUserAsync(administrator, "Viewer")).Client;
        var property = await CreateAsync(administrator, "properties", ApiTests.NewProperty("P1"));
        var party = await AddPartyAsync(administrator);
        var tenantDocument = (await ApiHost.ReadAsync(await UploadAsync(administrator, $"parties/{party}", "id.pdf", Pdf))).GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.Forbidden, await GetAsync(caretaker, $"parties/{party}/documents"));
        Assert.Equal(HttpStatusCode.Forbidden, await GetAsync(caretaker, $"parties/{party}/documents/{tenantDocument}/file"));
        Assert.Equal(HttpStatusCode.OK, await GetAsync(caretaker, $"properties/{property}/documents"));
        foreach (var wrongOwner in new[] { $"properties/{property}", $"properties/{party}", $"units/{party}" })
        {
            Assert.Equal(HttpStatusCode.NotFound, await GetAsync(caretaker, $"{wrongOwner}/documents/{tenantDocument}/file"));
        }

        Assert.Equal(HttpStatusCode.OK, await GetAsync(viewer, $"parties/{party}/documents/{tenantDocument}/file"));
        Assert.Equal(HttpStatusCode.Forbidden, (await UploadAsync(viewer, $"parties/{party}", "a.pdf", Pdf)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await VoidAsync(viewer, $"/api/v1/parties/{party}/documents/{tenantDocument}", "No")).StatusCode);
    }

    [Fact]
    public async Task Another_organization_cannot_list_open_add_or_void_documents()
    {
        var first = (await host.AddOrganizationAsync()).Administrator;
        var second = (await host.AddOrganizationAsync()).Administrator;
        var owner = $"parties/{await AddPartyAsync(first)}";
        var document = (await ApiHost.ReadAsync(await UploadAsync(first, owner, "id.pdf", Pdf))).GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.NotFound, await GetAsync(second, $"{owner}/documents"));
        Assert.Equal(HttpStatusCode.NotFound, await GetAsync(second, $"{owner}/documents/{document}/file"));
        Assert.Equal(HttpStatusCode.NotFound, (await UploadAsync(second, owner, "a.pdf", Pdf)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await VoidAsync(second, $"/api/v1/{owner}/documents/{document}", "No")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, await GetAsync(first, $"{owner}/documents/{document}/file"));
    }

    private static byte[] Zip(string entry)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            zip.CreateEntry(entry);
        }

        return stream.ToArray();
    }

    private static async Task<HttpResponseMessage> UploadAsync(HttpClient client, string owner, string name, byte[] content, string? description = null)
    {
        using var form = new MultipartFormDataContent { { new ByteArrayContent(content), "file", name } };
        if (description is not null)
        {
            form.Add(new StringContent(description), "description");
        }

        return await client.PostAsync($"/api/v1/{owner}/documents", form, Cancellation);
    }

    private static Task<Guid> AddPartyAsync(HttpClient client) =>
        CreateAsync(client, "parties/individuals", new { firstName = "Test", lastName = "Person" });

    private static async Task<Guid> CreateAsync(HttpClient client, string path, object body)
    {
        var response = await client.PostAsJsonAsync("/api/v1/" + path, body, Cancellation);
        response.EnsureSuccessStatusCode();
        return (await ApiHost.ReadAsync(response)).GetProperty("id").GetGuid();
    }

    private static Task<HttpResponseMessage> VoidAsync(HttpClient client, string document, string reason) =>
        client.PostAsJsonAsync(document + "/void", new { reason }, Cancellation);

    private static async Task<HttpStatusCode> GetAsync(HttpClient client, string path) =>
        (await client.GetAsync("/api/v1/" + path, Cancellation)).StatusCode;
}
