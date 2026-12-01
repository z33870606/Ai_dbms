using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using ClosedXML.Excel;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using TableMint.Application.Abstractions;
using TableMint.Application.Presets;
using TableMint.Application.Errors;
using TableMint.Domain.Tables;
using DomainRecord = TableMint.Domain.Tables.Record;
using TableMint.Application.Records;

namespace TableMint.WebApi.Tests;

public sealed class TablesApiTests
{
    [Fact]
    public async Task Authenticated_users_receive_isolated_personal_workspaces()
    {
        await using var factory = new WorkspaceApiFactory();
        using var alice = factory.CreateClient();
        using var bob = factory.CreateClient();
        alice.DefaultRequestHeaders.Add("X-Test-User", "alice");
        bob.DefaultRequestHeaders.Add("X-Test-User", "bob");

        var createResponse = await alice.PostAsJsonAsync(
            "/api/tables",
            new { name = "Alice 的 Table" });
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        using var created = JsonDocument.Parse(
            await createResponse.Content.ReadAsStringAsync());
        var tableId = created.RootElement.GetProperty("id").GetGuid();

        var bobListResponse = await bob.GetAsync("/api/tables");
        Assert.Equal(HttpStatusCode.OK, bobListResponse.StatusCode);
        using var bobList = JsonDocument.Parse(
            await bobListResponse.Content.ReadAsStringAsync());
        Assert.Equal(0, bobList.RootElement.GetArrayLength());
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await bob.GetAsync($"/api/tables/{tableId}")).StatusCode);

        var aliceList = await alice.GetFromJsonAsync<JsonElement>("/api/tables");
        Assert.Equal("Alice 的 Table", aliceList[0].GetProperty("name").GetString());
    }

    [Fact]
    public async Task User_can_create_and_switch_workspaces_without_granting_other_users_access()
    {
        await using var factory = new WorkspaceApiFactory();
        using var alice = factory.CreateClient();
        using var bob = factory.CreateClient();
        alice.DefaultRequestHeaders.Add("X-Test-User", "alice");
        bob.DefaultRequestHeaders.Add("X-Test-User", "bob");

        var workspaceResponse = await alice.PostAsJsonAsync(
            "/api/workspaces",
            new { name = "畢業專題組" });
        Assert.Equal(HttpStatusCode.Created, workspaceResponse.StatusCode);
        using var workspaceBody = JsonDocument.Parse(
            await workspaceResponse.Content.ReadAsStringAsync());
        var workspaceId = workspaceBody.RootElement.GetProperty("id").GetGuid();

        alice.DefaultRequestHeaders.Add("X-Workspace-Id", workspaceId.ToString());
        var createTable = await alice.PostAsJsonAsync(
            "/api/tables",
            new { name = "團隊 Table" });
        Assert.Equal(HttpStatusCode.Created, createTable.StatusCode);
        var teamTables = await alice.GetFromJsonAsync<JsonElement>("/api/tables");
        Assert.Equal("團隊 Table", teamTables[0].GetProperty("name").GetString());

        bob.DefaultRequestHeaders.Add("X-Workspace-Id", workspaceId.ToString());
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await bob.GetAsync("/api/tables")).StatusCode);
    }

    [Fact]
    public async Task Tables_endpoint_requires_authentication_when_authgear_is_enabled()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Authentication:BypassAuth", "false");
            builder.UseSetting("Authgear:Enabled", "true");
        });
        using var client = factory.CreateClient(
            new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.GetAsync("/api/tables");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Testing_bypass_accepts_protected_endpoints_as_the_default_admin()
    {
        await using var factory = new WorkspaceApiFactory();
        using var client = factory.CreateClient();
        Assert.Equal(
            "Testing",
            factory.Services.GetRequiredService<IHostEnvironment>().EnvironmentName);

        var tables = await client.GetAsync("/api/tables");
        var me = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");

        Assert.Equal(HttpStatusCode.OK, tables.StatusCode);
        Assert.Equal("test-system-user", me.GetProperty("id").GetString());
        Assert.Contains(
            "admin",
            me.GetProperty("authgearRoles").EnumerateArray().Select(role => role.GetString()));
        Assert.Equal("admin", me.GetProperty("roles")[0].GetString());
    }

    [Fact]
    public async Task Health_and_swagger_pages_are_available()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        var health = await client.GetAsync("/health");
        var swagger = await client.GetAsync("/swagger");
        var openApi = await client.GetAsync("/openapi/v1.json");
        var workspace = await client.GetAsync("/");

        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal("healthy", await health.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, swagger.StatusCode);
        Assert.Equal("text/html", swagger.Content.Headers.ContentType?.MediaType);
        Assert.Equal(HttpStatusCode.OK, openApi.StatusCode);
        Assert.Equal(HttpStatusCode.OK, workspace.StatusCode);
        Assert.Contains(
            "TableMint 工作台",
            await workspace.Content.ReadAsStringAsync());
        using var openApiBody = JsonDocument.Parse(await openApi.Content.ReadAsStringAsync());
        var paths = openApiBody.RootElement.GetProperty("paths");
        Assert.True(paths.TryGetProperty("/api/tables", out _));
        Assert.True(paths.TryGetProperty("/api/tables/{tableId}", out _));
        Assert.True(paths.TryGetProperty("/api/tables/{tableId}/fields", out _));
        Assert.True(paths.TryGetProperty("/api/tables/{tableId}/fields/{fieldId}", out _));
        Assert.True(paths.TryGetProperty("/api/tables/{tableId}/fields/reorder", out _));
        Assert.True(paths.TryGetProperty("/api/tables/{tableId}/records", out _));
        Assert.True(paths.TryGetProperty("/api/tables/{tableId}/records/{recordId}", out _));
        Assert.True(paths.TryGetProperty("/api/workspaces", out _));
    }

    [Fact]
    public async Task Created_table_can_be_retrieved_over_http()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        var createResponse = await client.PostAsJsonAsync(
            "/api/tables",
            new { name = "專案追蹤" });

        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        Assert.NotNull(createResponse.Headers.Location);

        var getResponse = await client.GetAsync(createResponse.Headers.Location);
        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
        using var body = JsonDocument.Parse(
            await getResponse.Content.ReadAsStringAsync());
        Assert.Equal(
            "專案追蹤",
            body.RootElement.GetProperty("name").GetString());
        Assert.Equal(1, body.RootElement.GetProperty("schemaVersion").GetInt32());
    }

    [Fact]
    public async Task Table_can_be_created_with_initial_fields()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/tables",
            new
            {
                name = "專案追蹤",
                fields = new object[]
                {
                    new
                    {
                        fieldKey = "name",
                        label = "名稱",
                        type = "text",
                        required = true,
                        maxLength = 100,
                    },
                    new
                    {
                        fieldKey = "due_date",
                        label = "到期日",
                        type = "date",
                        required = false,
                    },
                },
            });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(3, body.RootElement.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(3, body.RootElement.GetProperty("version").GetInt32());
        Assert.Equal(2, body.RootElement.GetProperty("fields").GetArrayLength());
        Assert.Equal(
            "name",
            body.RootElement.GetProperty("fields")[0].GetProperty("fieldKey").GetString());
    }

    [Fact]
    public async Task Fields_can_be_reordered_over_http()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var createResponse = await client.PostAsJsonAsync(
            "/api/tables",
            new
            {
                name = "客戶名單",
                fields = new object[]
                {
                    new { fieldKey = "name", label = "姓名", type = "text", required = true },
                    new { fieldKey = "gender", label = "性別", type = "text", required = false },
                },
            });
        using var created = JsonDocument.Parse(await createResponse.Content.ReadAsStringAsync());
        var tableId = created.RootElement.GetProperty("id").GetGuid();
        var version = created.RootElement.GetProperty("version").GetInt32();
        var nameId = created.RootElement.GetProperty("fields")[0].GetProperty("id").GetGuid();
        var genderId = created.RootElement.GetProperty("fields")[1].GetProperty("id").GetGuid();

        var response = await client.PostAsJsonAsync(
            $"/api/tables/{tableId}/fields/reorder",
            new { fieldIds = new[] { genderId, nameId }, expectedVersion = version });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(
            "性別",
            body.RootElement.GetProperty("fields")[0].GetProperty("label").GetString());
        Assert.Equal(
            "姓名",
            body.RootElement.GetProperty("fields")[1].GetProperty("label").GetString());
        Assert.Equal(0, body.RootElement.GetProperty("fields")[0].GetProperty("position").GetInt32());
        Assert.Equal(1, body.RootElement.GetProperty("fields")[1].GetProperty("position").GetInt32());
        Assert.Equal(version + 1, body.RootElement.GetProperty("version").GetInt32());

        var stale = await client.PostAsJsonAsync(
            $"/api/tables/{tableId}/fields/reorder",
            new { fieldIds = new[] { nameId, genderId }, expectedVersion = version });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var staleBody = JsonDocument.Parse(await stale.Content.ReadAsStringAsync());
        Assert.Equal("table_version_conflict", staleBody.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Invalid_table_request_returns_problem_details()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/tables",
            new { name = "   " });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(
            "table_name_required",
            body.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Updating_a_missing_table_returns_not_found_problem_details()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        var response = await client.PatchAsJsonAsync(
            $"/api/tables/{Guid.NewGuid()}",
            new { name = "不存在", expectedVersion = 1 });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("table_not_found", body.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Table_can_be_listed_renamed_and_deleted_over_http()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var createResponse = await client.PostAsJsonAsync(
            "/api/tables",
            new { name = "舊名稱" });
        using var createdBody = JsonDocument.Parse(
            await createResponse.Content.ReadAsStringAsync());
        var tableId = createdBody.RootElement.GetProperty("id").GetGuid();

        var listResponse = await client.GetAsync("/api/tables");
        using var listBody = JsonDocument.Parse(
            await listResponse.Content.ReadAsStringAsync());
        Assert.Equal("舊名稱", listBody.RootElement[0].GetProperty("name").GetString());

        var updateResponse = await client.PatchAsJsonAsync(
            $"/api/tables/{tableId}",
            new { name = "新名稱", expectedVersion = 1 });
        Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);
        using var updatedBody = JsonDocument.Parse(
            await updateResponse.Content.ReadAsStringAsync());
        Assert.Equal("新名稱", updatedBody.RootElement.GetProperty("name").GetString());
        Assert.Equal(2, updatedBody.RootElement.GetProperty("version").GetInt32());

        var deleteResponse = await client.DeleteAsync(
            $"/api/tables/{tableId}?expectedVersion=2");
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await client.GetAsync($"/api/tables/{tableId}")).StatusCode);
    }

    [Fact]
    public async Task Text_field_can_be_added_over_http()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var createTableResponse = await client.PostAsJsonAsync(
            "/api/tables",
            new { name = "專案追蹤" });
        using var tableBody = JsonDocument.Parse(
            await createTableResponse.Content.ReadAsStringAsync());
        var tableId = tableBody.RootElement.GetProperty("id").GetGuid();

        var response = await client.PostAsJsonAsync(
            $"/api/tables/{tableId}/fields",
            new
            {
                fieldKey = "project_name",
                label = "專案名稱",
                type = "text",
                required = true,
                expectedVersion = 1,
                minLength = 2,
                maxLength = 100,
            });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(2, body.RootElement.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(
            "project_name",
            body.RootElement
                .GetProperty("fields")[0]
                .GetProperty("fieldKey")
                .GetString());
    }

    [Fact]
    public async Task Valid_record_can_be_created_and_retrieved_over_http()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var createTableResponse = await client.PostAsJsonAsync(
            "/api/tables",
            new { name = "專案追蹤" });
        using var tableBody = JsonDocument.Parse(
            await createTableResponse.Content.ReadAsStringAsync());
        var tableId = tableBody.RootElement.GetProperty("id").GetGuid();
        await client.PostAsJsonAsync(
            $"/api/tables/{tableId}/fields",
            new
            {
                fieldKey = "project_name",
                label = "專案名稱",
                type = "text",
                required = true,
                expectedVersion = 1,
            });

        var createResponse = await client.PostAsJsonAsync(
            $"/api/tables/{tableId}/records",
            new
            {
                data = new { project_name = "TableMint" },
            });

        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        Assert.NotNull(createResponse.Headers.Location);
        var getResponse = await client.GetAsync(createResponse.Headers.Location);
        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
        using var body = JsonDocument.Parse(await getResponse.Content.ReadAsStringAsync());
        Assert.Equal(
            "TableMint",
            body.RootElement
                .GetProperty("data")
                .GetProperty("project_name")
                .GetString());
    }

    [Fact]
    public async Task Invalid_record_patch_returns_field_errors_as_problem_details()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var createTableResponse = await client.PostAsJsonAsync(
            "/api/tables",
            new { name = "專案追蹤" });
        using var tableBody = JsonDocument.Parse(
            await createTableResponse.Content.ReadAsStringAsync());
        var tableId = tableBody.RootElement.GetProperty("id").GetGuid();
        var createRecordResponse = await client.PostAsJsonAsync(
            $"/api/tables/{tableId}/records",
            new { data = new { } });
        using var recordBody = JsonDocument.Parse(
            await createRecordResponse.Content.ReadAsStringAsync());
        var recordId = recordBody.RootElement.GetProperty("id").GetGuid();

        var response = await client.PatchAsJsonAsync(
            $"/api/tables/{tableId}/records/{recordId}",
            new
            {
                data = new { unexpected = 1 },
                expectedVersion = 1,
            });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(
            "record_validation_failed",
            body.RootElement.GetProperty("code").GetString());
        Assert.Equal(
            "unexpected",
            body.RootElement.GetProperty("errors")[0].GetProperty("fieldKey").GetString());
    }

    [Fact]
    public async Task Stale_record_version_returns_conflict_problem_details()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var tableResponse = await client.PostAsJsonAsync(
            "/api/tables",
            new { name = "並行測試" });
        using var tableBody = JsonDocument.Parse(await tableResponse.Content.ReadAsStringAsync());
        var tableId = tableBody.RootElement.GetProperty("id").GetGuid();
        var recordResponse = await client.PostAsJsonAsync(
            $"/api/tables/{tableId}/records",
            new { data = new { } });
        using var recordBody = JsonDocument.Parse(await recordResponse.Content.ReadAsStringAsync());
        var recordId = recordBody.RootElement.GetProperty("id").GetGuid();
        var endpoint = $"/api/tables/{tableId}/records/{recordId}";
        await client.PatchAsJsonAsync(endpoint, new { data = new { }, expectedVersion = 1 });

        var response = await client.PatchAsJsonAsync(
            endpoint,
            new { data = new { }, expectedVersion = 1 });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("record_version_conflict", body.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Schema_change_that_invalidates_records_reports_affected_count()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var tableResponse = await client.PostAsJsonAsync(
            "/api/tables",
            new
            {
                name = "規則測試",
                fields = new[]
                {
                    new
                    {
                        fieldKey = "name",
                        label = "名稱",
                        type = "text",
                        required = true,
                        maxLength = 100,
                    },
                },
            });
        using var tableBody = JsonDocument.Parse(await tableResponse.Content.ReadAsStringAsync());
        var tableId = tableBody.RootElement.GetProperty("id").GetGuid();
        var fieldId = tableBody.RootElement.GetProperty("fields")[0].GetProperty("id").GetGuid();
        await client.PostAsJsonAsync(
            $"/api/tables/{tableId}/records",
            new { data = new { name = "TableMint" } });

        var response = await client.PatchAsJsonAsync(
            $"/api/tables/{tableId}/fields/{fieldId}",
            new { expectedVersion = 2, maxLength = 2 });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(
            "schema_change_would_invalidate_records",
            body.RootElement.GetProperty("code").GetString());
        Assert.Equal(1, body.RootElement.GetProperty("affectedRecordCount").GetInt32());
    }

    [Fact]
    public async Task Deleting_a_field_drops_that_value_from_existing_records()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var tableResponse = await client.PostAsJsonAsync(
            "/api/tables",
            new
            {
                name = "客戶名單",
                fields = new object[]
                {
                    new { fieldKey = "name", label = "姓名", type = "text", required = true },
                    new { fieldKey = "age", label = "年齡", type = "number", numberMode = "integer" },
                },
            });
        using var tableBody = JsonDocument.Parse(await tableResponse.Content.ReadAsStringAsync());
        var tableId = tableBody.RootElement.GetProperty("id").GetGuid();
        var ageId = tableBody.RootElement.GetProperty("fields").EnumerateArray()
            .Single(field => field.GetProperty("fieldKey").GetString() == "age")
            .GetProperty("id").GetGuid();
        var version = tableBody.RootElement.GetProperty("version").GetInt32();
        var recordResponse = await client.PostAsJsonAsync(
            $"/api/tables/{tableId}/records",
            new { data = new { name = "溫立誠", age = 20 } });
        using var recordBody = JsonDocument.Parse(await recordResponse.Content.ReadAsStringAsync());
        var recordId = recordBody.RootElement.GetProperty("id").GetGuid();

        var deleteResponse = await client.DeleteAsync(
            $"/api/tables/{tableId}/fields/{ageId}?expectedVersion={version}");

        Assert.Equal(HttpStatusCode.OK, deleteResponse.StatusCode);
        using var deleted = JsonDocument.Parse(await deleteResponse.Content.ReadAsStringAsync());
        Assert.Equal(
            new[] { "name" },
            deleted.RootElement.GetProperty("fields").EnumerateArray()
                .Select(field => field.GetProperty("fieldKey").GetString()));
        var remaining = await client.GetAsync($"/api/tables/{tableId}/records/{recordId}");
        using var remainingBody = JsonDocument.Parse(await remaining.Content.ReadAsStringAsync());
        var data = remainingBody.RootElement.GetProperty("data");
        Assert.False(data.TryGetProperty("age", out _));
        Assert.Equal("溫立誠", data.GetProperty("name").GetString());
    }

    [Fact]
    public async Task Invalid_record_returns_all_recognizable_field_errors()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var tableResponse = await client.PostAsJsonAsync(
            "/api/tables",
            new
            {
                name = "驗證測試",
                fields = new object[]
                {
                    new { fieldKey = "name", label = "名稱", type = "text", required = true },
                    new
                    {
                        fieldKey = "score",
                        label = "分數",
                        type = "number",
                        required = true,
                        numberMode = "integer",
                    },
                    new { fieldKey = "due_date", label = "到期日", type = "date", required = true },
                },
            });
        using var tableBody = JsonDocument.Parse(await tableResponse.Content.ReadAsStringAsync());
        var tableId = tableBody.RootElement.GetProperty("id").GetGuid();

        var response = await client.PostAsJsonAsync(
            $"/api/tables/{tableId}/records",
            new { data = new { name = " ", score = 1.5m, due_date = "2026-02-30" } });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var codes = body.RootElement.GetProperty("errors")
            .EnumerateArray()
            .Select(error => error.GetProperty("code").GetString())
            .ToArray();
        Assert.Contains("required", codes);
        Assert.Contains("invalid_integer", codes);
        Assert.Contains("invalid_date", codes);
    }

    [Fact]
    public async Task Deleted_record_is_no_longer_available_over_http()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var createTableResponse = await client.PostAsJsonAsync(
            "/api/tables",
            new { name = "專案追蹤" });
        using var tableBody = JsonDocument.Parse(
            await createTableResponse.Content.ReadAsStringAsync());
        var tableId = tableBody.RootElement.GetProperty("id").GetGuid();
        var createRecordResponse = await client.PostAsJsonAsync(
            $"/api/tables/{tableId}/records",
            new { data = new { } });
        using var recordBody = JsonDocument.Parse(
            await createRecordResponse.Content.ReadAsStringAsync());
        var recordId = recordBody.RootElement.GetProperty("id").GetGuid();

        var deleteResponse = await client.DeleteAsync(
            $"/api/tables/{tableId}/records/{recordId}?expectedVersion=1");

        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);
        var getResponse = await client.GetAsync(
            $"/api/tables/{tableId}/records/{recordId}");
        Assert.Equal(HttpStatusCode.NotFound, getResponse.StatusCode);
    }

    [Fact]
    public async Task Records_can_be_listed_with_pagination_over_http()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var createTableResponse = await client.PostAsJsonAsync(
            "/api/tables",
            new { name = "專案追蹤" });
        using var tableBody = JsonDocument.Parse(
            await createTableResponse.Content.ReadAsStringAsync());
        var tableId = tableBody.RootElement.GetProperty("id").GetGuid();
        await client.PostAsJsonAsync(
            $"/api/tables/{tableId}/records",
            new { data = new { } });
        await client.PostAsJsonAsync(
            $"/api/tables/{tableId}/records",
            new { data = new { } });

        var response = await client.GetAsync(
            $"/api/tables/{tableId}/records?page=1&pageSize=1");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(1, body.RootElement.GetProperty("items").GetArrayLength());
        Assert.Equal(1, body.RootElement.GetProperty("page").GetInt32());
        Assert.Equal(1, body.RootElement.GetProperty("pageSize").GetInt32());
        Assert.Equal(2, body.RootElement.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task Records_can_be_filtered_by_a_typed_number_field_over_http()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var createTableResponse = await client.PostAsJsonAsync(
            "/api/tables",
            new { name = "成績" });
        using var tableBody = JsonDocument.Parse(
            await createTableResponse.Content.ReadAsStringAsync());
        var tableId = tableBody.RootElement.GetProperty("id").GetGuid();
        await client.PostAsJsonAsync(
            $"/api/tables/{tableId}/fields",
            new
            {
                fieldKey = "score",
                label = "分數",
                type = "number",
                required = true,
                expectedVersion = 1,
                numberMode = "integer",
            });
        await client.PostAsJsonAsync(
            $"/api/tables/{tableId}/records",
            new { data = new { score = 12 } });
        await client.PostAsJsonAsync(
            $"/api/tables/{tableId}/records",
            new { data = new { score = 13 } });

        var response = await client.GetAsync(
            $"/api/tables/{tableId}/records?filterField=score&filterValue=12");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var item = Assert.Single(body.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal(12, item.GetProperty("data").GetProperty("score").GetInt32());
        Assert.Equal(1, body.RootElement.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task Records_can_be_filtered_by_an_exact_date_over_http()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var tableResponse = await client.PostAsJsonAsync(
            "/api/tables",
            new
            {
                name = "日期篩選",
                fields = new[]
                {
                    new
                    {
                        fieldKey = "due_date",
                        label = "到期日",
                        type = "date",
                        required = true,
                    },
                },
            });
        using var tableBody = JsonDocument.Parse(await tableResponse.Content.ReadAsStringAsync());
        var tableId = tableBody.RootElement.GetProperty("id").GetGuid();
        await client.PostAsJsonAsync(
            $"/api/tables/{tableId}/records",
            new { data = new { due_date = "2026-09-17" } });
        await client.PostAsJsonAsync(
            $"/api/tables/{tableId}/records",
            new { data = new { due_date = "2026-09-18" } });

        var response = await client.GetAsync(
            $"/api/tables/{tableId}/records?filterField=due_date&filterValue=2026-09-17");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var item = Assert.Single(body.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal(
            "2026-09-17",
            item.GetProperty("data").GetProperty("due_date").GetString());
    }

    [Fact]
    public async Task Integer_number_field_is_enforced_over_http()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var createTableResponse = await client.PostAsJsonAsync(
            "/api/tables",
            new { name = "專案追蹤" });
        using var tableBody = JsonDocument.Parse(
            await createTableResponse.Content.ReadAsStringAsync());
        var tableId = tableBody.RootElement.GetProperty("id").GetGuid();
        var fieldResponse = await client.PostAsJsonAsync(
            $"/api/tables/{tableId}/fields",
            new
            {
                fieldKey = "quantity",
                label = "數量",
                type = "number",
                required = true,
                expectedVersion = 1,
                numberMode = "integer",
            });
        Assert.Equal(HttpStatusCode.OK, fieldResponse.StatusCode);

        var response = await client.PostAsJsonAsync(
            $"/api/tables/{tableId}/records",
            new { data = new { quantity = 1.5m } });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(
            "invalid_integer",
            body.RootElement.GetProperty("errors")[0].GetProperty("code").GetString());
    }

    [Fact]
    public async Task Date_field_is_enforced_over_http()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var createTableResponse = await client.PostAsJsonAsync(
            "/api/tables",
            new { name = "專案追蹤" });
        using var tableBody = JsonDocument.Parse(
            await createTableResponse.Content.ReadAsStringAsync());
        var tableId = tableBody.RootElement.GetProperty("id").GetGuid();
        var fieldResponse = await client.PostAsJsonAsync(
            $"/api/tables/{tableId}/fields",
            new
            {
                fieldKey = "due_date",
                label = "到期日",
                type = "date",
                required = true,
                expectedVersion = 1,
            });
        Assert.Equal(HttpStatusCode.OK, fieldResponse.StatusCode);

        var response = await client.PostAsJsonAsync(
            $"/api/tables/{tableId}/records",
            new { data = new { due_date = "2026-02-30" } });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(
            "invalid_date",
            body.RootElement.GetProperty("errors")[0].GetProperty("code").GetString());
    }

    [Fact]
    public async Task Single_select_field_is_enforced_over_http()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var createTableResponse = await client.PostAsJsonAsync(
            "/api/tables",
            new { name = "專案追蹤" });
        using var tableBody = JsonDocument.Parse(
            await createTableResponse.Content.ReadAsStringAsync());
        var tableId = tableBody.RootElement.GetProperty("id").GetGuid();
        var fieldResponse = await client.PostAsJsonAsync(
            $"/api/tables/{tableId}/fields",
            new
            {
                fieldKey = "status",
                label = "狀態",
                type = "singleSelect",
                required = true,
                expectedVersion = 1,
                options = new[]
                {
                    new { value = "open", label = "開啟", isActive = true },
                },
            });
        Assert.Equal(HttpStatusCode.OK, fieldResponse.StatusCode);

        var response = await client.PostAsJsonAsync(
            $"/api/tables/{tableId}/records",
            new { data = new { status = "closed" } });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(
            "invalid_option",
            body.RootElement.GetProperty("errors")[0].GetProperty("code").GetString());
    }

    [Fact]
    public async Task Order_record_stores_the_customer_link_with_date_and_amount()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var customer = await CreateCustomerAsync(client, "王小明", "台北市中山路");
        var orderTableId = await CreateOrderTableAsync(client, customer.TableId);

        var response = await client.PostAsJsonAsync(
            $"/api/tables/{orderTableId}/records",
            new
            {
                data = new
                {
                    order_date = "2026-10-05",
                    amount = 1200,
                    customer = customer.RecordId.ToString(),
                },
            });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var listed = await client.GetFromJsonAsync<JsonElement>(
            $"/api/tables/{orderTableId}/records");
        var data = Assert.Single(listed.GetProperty("items").EnumerateArray())
            .GetProperty("data");
        Assert.Equal(customer.RecordId.ToString(), data.GetProperty("customer").GetString());
        Assert.Equal("2026-10-05", data.GetProperty("order_date").GetString());
        Assert.Equal(1200m, data.GetProperty("amount").GetDecimal());
    }

    [Fact]
    public async Task Inbox_can_be_read_by_viewers_but_only_editors_paste_or_confirm()
    {
        await using var factory = new WorkspaceApiFactory();
        using var alice = factory.CreateClient();
        using var viewer = factory.CreateClient();
        using var editor = factory.CreateClient();
        alice.DefaultRequestHeaders.Add("X-Test-User", "alice");
        viewer.DefaultRequestHeaders.Add("X-Test-User", "viewer-erin");
        editor.DefaultRequestHeaders.Add("X-Test-User", "editor-ed");
        await FirstWorkspaceIdAsync(viewer);
        await FirstWorkspaceIdAsync(editor);
        var workspaceId = await FirstWorkspaceIdAsync(alice);
        foreach (var (client, role) in new[] { (viewer, "viewer"), (editor, "editor") })
        {
            var invite = await alice.PostAsJsonAsync($"/api/workspaces/{workspaceId}/invitations", new { role });
            var token = (await invite.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/invitations/accept", new { token })).StatusCode);
            client.DefaultRequestHeaders.Add("X-Workspace-Id", workspaceId.ToString());
        }

        // 看：可檢視的人也能看收件匣；說法規則屬於建置，只有管理者能看。
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync("/api/inbox/settings")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync("/api/inbox/items")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync("/api/inbox/rules")).StatusCode);

        // 寫：可檢視的人不能貼上、重新分析、試寫、確認、不處理或刪規則（後端擋，不靠前端隱藏按鈕）。
        var id = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync("/api/inbox/items", new { source = "LINE", text = "白紙 10 箱" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync($"/api/inbox/items/{id}/analyze", new { expectedVersion = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync($"/api/inbox/items/{id}/preview", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync($"/api/inbox/items/{id}/confirm", new { expectedVersion = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync($"/api/inbox/items/{id}/dismiss", new { expectedVersion = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.DeleteAsync($"/api/inbox/rules/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.PutAsJsonAsync("/api/inbox/settings", new { })).StatusCode);

        // 可編輯的人通過授權（這個工作區還沒設定收件匣，所以回 404 與白話代碼）；確認不存在的訊息回 404。
        var paste = await editor.PostAsJsonAsync("/api/inbox/items", new { source = "LINE", text = "白紙 10 箱" });
        Assert.Equal(HttpStatusCode.NotFound, paste.StatusCode);
        Assert.Equal("inbox_not_configured", await ProblemCodeAsync(paste));
        Assert.Equal(HttpStatusCode.NotFound, (await editor.PostAsJsonAsync($"/api/inbox/items/{id}/confirm", new { expectedVersion = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await alice.DeleteAsync($"/api/inbox/rules/{id}")).StatusCode);
        // 管理者可以設定（指到不存在的表時回驗證錯誤）。
        var settings = await alice.PutAsJsonAsync("/api/inbox/settings", new
        {
            partyTableId = Guid.NewGuid(), partyNameField = "name", orderTableId = Guid.NewGuid(), orderPartyField = "c", orderNoField = "n",
            orderDateField = "d", orderStatusField = "s", openStatus = "p", lineTableId = Guid.NewGuid(), lineOrderField = "o", lineItemField = "i",
            lineQtyField = "q", itemTableId = Guid.NewGuid(), itemNameField = "n",
        });
        Assert.Equal(HttpStatusCode.BadRequest, settings.StatusCode);
        Assert.Equal("inbox_settings_invalid", await ProblemCodeAsync(settings));
    }

    [Fact]
    public async Task Alias_rules_are_managed_by_admins_but_an_editor_can_remember_one_when_confirming()
    {
        await using var factory = new WorkspaceApiFactory();
        using var alice = factory.CreateClient();
        using var editor = factory.CreateClient();
        alice.DefaultRequestHeaders.Add("X-Test-User", "alice");
        editor.DefaultRequestHeaders.Add("X-Test-User", "editor-ed");
        await FirstWorkspaceIdAsync(editor);
        var workspaceId = await FirstWorkspaceIdAsync(alice);
        var invite = await alice.PostAsJsonAsync($"/api/workspaces/{workspaceId}/invitations", new { role = "editor" });
        var inviteToken = (await invite.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
        Assert.Equal(HttpStatusCode.OK, (await editor.PostAsJsonAsync("/api/invitations/accept", new { token = inviteToken })).StatusCode);
        editor.DefaultRequestHeaders.Add("X-Workspace-Id", workspaceId.ToString());
        alice.DefaultRequestHeaders.Add("X-Workspace-Id", workspaceId.ToString());
        Assert.Equal(HttpStatusCode.OK, (await alice.PostAsJsonAsync("/api/templates/inventory/apply", new { operationId = Guid.NewGuid(), includeSampleData = true })).StatusCode);

        // 可編輯的人確認提案時勾「記住」：規則照樣存下（確認的人可以順手存）。
        var settings = (await editor.GetFromJsonAsync<JsonElement>("/api/inbox/settings")).GetProperty("settings");
        var sample = settings.GetProperty("samples")[0];
        var submitted = await editor.PostAsJsonAsync("/api/inbox/items", new { source = sample.GetProperty("source").GetString(), text = sample.GetProperty("text").GetString() });
        Assert.Equal(HttpStatusCode.OK, submitted.StatusCode);
        var item = await submitted.Content.ReadFromJsonAsync<JsonElement>();
        var ambiguous = item.GetProperty("proposal").GetProperty("actions").EnumerateArray()
            .First(a => a.TryGetProperty("item", out var pick) && pick.ValueKind == JsonValueKind.Object && pick.GetProperty("options").GetArrayLength() > 1);
        var choice = new Dictionary<string, object> { [ambiguous.GetProperty("id").GetString()!] = new { item = ambiguous.GetProperty("item").GetProperty("options")[0].GetProperty("id").GetGuid(), remember = true } };
        var confirmed = await editor.PostAsJsonAsync($"/api/inbox/items/{item.GetProperty("id").GetGuid()}/confirm",
            new { choices = new { actions = choice }, expectedVersion = item.GetProperty("version").GetInt32() });
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);

        // 整理規則（列出、刪除）是建置：可編輯的人被拒絕，管理者可以。
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.GetAsync("/api/inbox/rules")).StatusCode);
        var rules = await alice.GetFromJsonAsync<JsonElement>("/api/inbox/rules");
        var rule = Assert.Single(rules.EnumerateArray()).GetProperty("id").GetGuid();
        Assert.Equal(0, rules[0].GetProperty("uses").GetInt32());
        // 摘要也一樣只有管理者看得到。
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.GetAsync("/api/inbox/rules/summary")).StatusCode);
        var summary = await alice.GetFromJsonAsync<JsonElement>("/api/inbox/rules/summary");
        Assert.Equal((0, 1), (summary.GetProperty("matchedThisWeek").GetInt32(), summary.GetProperty("rules").GetInt32()));
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.DeleteAsync($"/api/inbox/rules/{rule}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await alice.DeleteAsync($"/api/inbox/rules/{rule}")).StatusCode);
        Assert.Empty((await alice.GetFromJsonAsync<JsonElement>("/api/inbox/rules")).EnumerateArray());
    }

    [Fact]
    public async Task Dashboards_are_shared_in_the_workspace_and_only_admins_can_change_them()
    {
        await using var factory = new WorkspaceApiFactory();
        using var alice = factory.CreateClient();
        using var viewer = factory.CreateClient();
        using var bob = factory.CreateClient();
        alice.DefaultRequestHeaders.Add("X-Test-User", "alice");
        viewer.DefaultRequestHeaders.Add("X-Test-User", "viewer-erin");
        bob.DefaultRequestHeaders.Add("X-Test-User", "bob");
        await FirstWorkspaceIdAsync(viewer);
        var customer = await CreateCustomerAsync(alice, "王小明", "台北市中山路");
        var workspaceId = await FirstWorkspaceIdAsync(alice);
        var widget = new { id = Guid.NewGuid(), type = "kpi", title = "客戶數", tableId = customer.TableId, metric = "count", size = "small" };

        var create = await alice.PostAsJsonAsync("/api/dashboards", new { name = "總覽", widgets = new[] { widget } });
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);
        var dashboard = await create.Content.ReadFromJsonAsync<JsonElement>();
        var dashboardId = dashboard.GetProperty("id").GetGuid();
        var invalid = await alice.PostAsJsonAsync("/api/dashboards", new { name = "", widgets = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal("invalid_dashboard_name", await ProblemCodeAsync(invalid));

        var invite = await alice.PostAsJsonAsync($"/api/workspaces/{workspaceId}/invitations", new { role = "viewer" });
        var token = (await invite.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
        Assert.Equal(HttpStatusCode.OK, (await viewer.PostAsJsonAsync("/api/invitations/accept", new { token })).StatusCode);
        viewer.DefaultRequestHeaders.Add("X-Workspace-Id", workspaceId.ToString());

        var list = await viewer.GetFromJsonAsync<JsonElement>("/api/dashboards");
        Assert.Equal("總覽", list[0].GetProperty("name").GetString());
        // 第一批（04f73b7）起：一般成員只能算已保存頁面的數字（後端先檢查頁面權限）；任意未保存區塊的預覽只限管理者。
        var data = await viewer.PostAsync($"/api/dashboards/{dashboardId}/data", null);
        Assert.Equal(HttpStatusCode.OK, data.StatusCode);
        Assert.Equal(3, (await data.Content.ReadFromJsonAsync<JsonElement>())[0].GetProperty("value").GetDecimal());
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync("/api/dashboards/data", new { widgets = new[] { widget } })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await alice.PostAsJsonAsync("/api/dashboards/data", new { widgets = new[] { widget } })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync("/api/dashboards", new { name = "我的", widgets = Array.Empty<object>() })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PutAsJsonAsync($"/api/dashboards/{dashboardId}", new { name = "改名", widgets = Array.Empty<object>(), expectedVersion = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.DeleteAsync($"/api/dashboards/{dashboardId}?expectedVersion=1")).StatusCode);

        // 其他工作區看不到，也不能拿別人的表算數字。
        Assert.Equal(0, (await bob.GetFromJsonAsync<JsonElement>("/api/dashboards")).GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync($"/api/dashboards/{dashboardId}")).StatusCode);
        var foreign = await (await bob.PostAsJsonAsync("/api/dashboards/data", new { widgets = new[] { widget } })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("table_not_found", foreign[0].GetProperty("errorCode").GetString());

        var update = await alice.PutAsJsonAsync($"/api/dashboards/{dashboardId}", new { name = "總覽 2", widgets = new[] { widget }, expectedVersion = 1 });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var stale = await alice.PutAsJsonAsync($"/api/dashboards/{dashboardId}", new { name = "舊版", widgets = new[] { widget }, expectedVersion = 1 });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("dashboard_version_conflict", await ProblemCodeAsync(stale));
        Assert.Equal(HttpStatusCode.NoContent, (await alice.DeleteAsync($"/api/dashboards/{dashboardId}?expectedVersion=2")).StatusCode);
    }

    [Fact]
    public async Task Page_buttons_need_edit_permission_and_change_only_the_configured_field()
    {
        await using var factory = new WorkspaceApiFactory();
        using var alice = factory.CreateClient();
        using var viewer = factory.CreateClient();
        using var editor = factory.CreateClient();
        alice.DefaultRequestHeaders.Add("X-Test-User", "alice");
        viewer.DefaultRequestHeaders.Add("X-Test-User", "viewer-vic");
        editor.DefaultRequestHeaders.Add("X-Test-User", "editor-eve");
        await FirstWorkspaceIdAsync(viewer);
        await FirstWorkspaceIdAsync(editor);
        var customer = await CreateCustomerAsync(alice, "王小明", "台北市中山路");
        var workspaceId = await FirstWorkspaceIdAsync(alice);
        var table = await alice.GetFromJsonAsync<JsonElement>($"/api/tables/{customer.TableId}");
        var added = await alice.PostAsJsonAsync($"/api/tables/{customer.TableId}/fields", new
        {
            fieldKey = "status", label = "狀態", type = "singleSelect", required = false, expectedVersion = table.GetProperty("version").GetInt32(),
            options = new[] { new { value = "open", label = "待處理", isActive = true }, new { value = "done", label = "完成", isActive = true } },
        });
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        var fields = (await added.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("fields").EnumerateArray().ToArray();
        Guid FieldId(string key) => fields.Single(f => f.GetProperty("fieldKey").GetString() == key).GetProperty("id").GetGuid();
        var (listId, detailId, actionId) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var widgets = new object[]
        {
            new { id = listId, type = "list", title = "客戶", tableId = customer.TableId, metric = "count", size = "small" },
            new
            {
                id = detailId, type = "detail", title = "摘要", tableId = customer.TableId, metric = "count", size = "wide", followWidgetId = listId,
                detailMode = "summary", visibleFieldIds = new[] { FieldId("name"), FieldId("status") },
                actions = new[] { new { id = actionId, label = "標為完成", fieldId = FieldId("status"), value = "done" } },
            },
        };
        var create = await alice.PostAsJsonAsync("/api/dashboards", new { name = "工作", widgets });
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);
        var dashboardId = (await create.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        foreach (var (client, role) in new[] { (viewer, "viewer"), (editor, "editor") })
        {
            var invite = await alice.PostAsJsonAsync($"/api/workspaces/{workspaceId}/invitations", new { role });
            var token = (await invite.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/invitations/accept", new { token })).StatusCode);
            client.DefaultRequestHeaders.Add("X-Workspace-Id", workspaceId.ToString());
        }
        var record = await alice.GetFromJsonAsync<JsonElement>($"/api/tables/{customer.TableId}/records/{customer.RecordId}");
        var body = new { recordId = customer.RecordId, expectedVersion = record.GetProperty("version").GetInt32() };
        var url = $"/api/dashboards/{dashboardId}/widgets/{detailId}/actions/{actionId}";

        // 只能看的人按不了；可編輯的人按了只改設定好的欄位（狀態＝完成），走一般的版本檢查。
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync(url, body)).StatusCode);
        var done = await editor.PostAsJsonAsync(url, body);
        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        var saved = (await done.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Equal("done", saved.GetProperty("status").GetString());
        Assert.Equal("王小明", saved.GetProperty("name").GetString());
        var stale = await editor.PostAsJsonAsync(url, body);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("record_version_conflict", await ProblemCodeAsync(stale));
        Assert.Equal(HttpStatusCode.NotFound, (await editor.PostAsJsonAsync($"/api/dashboards/{dashboardId}/widgets/{detailId}/actions/{Guid.NewGuid()}", body)).StatusCode);
        // 使用端的「資料」只給改資料，不給改結構：可編輯的人直接呼叫改結構的 API 會被拒絕（管理者才行）。
        var schema = await alice.GetFromJsonAsync<JsonElement>($"/api/tables/{customer.TableId}");
        var addField = await editor.PostAsJsonAsync($"/api/tables/{customer.TableId}/fields", new { fieldKey = "memo", label = "備註", type = "text", required = false, expectedVersion = schema.GetProperty("version").GetInt32() });
        Assert.Equal(HttpStatusCode.Forbidden, addField.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.PatchAsJsonAsync($"/api/tables/{customer.TableId}", new { name = "改名", expectedVersion = schema.GetProperty("version").GetInt32() })).StatusCode);
        // 清單的摘要欄位是資料表設定：可編輯的人被拒絕，管理者可以。
        var firstField = schema.GetProperty("fields")[0].GetProperty("id").GetGuid();
        var summary = new { summaryFieldIds = new[] { firstField }, expectedVersion = schema.GetProperty("version").GetInt32() };
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.PatchAsJsonAsync($"/api/tables/{customer.TableId}", summary)).StatusCode);
        var summarySaved = await alice.PatchAsJsonAsync($"/api/tables/{customer.TableId}", summary);
        Assert.Equal(HttpStatusCode.OK, summarySaved.StatusCode);
        Assert.Equal(firstField, (await summarySaved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("summaryFieldIds")[0].GetGuid());
    }

    [Fact]
    public async Task Only_admins_invite_with_job_roles_and_a_note_and_can_renew_the_link()
    {
        await using var factory = new WorkspaceApiFactory();
        using var alice = factory.CreateClient();
        using var editor = factory.CreateClient();
        alice.DefaultRequestHeaders.Add("X-Test-User", "alice");
        editor.DefaultRequestHeaders.Add("X-Test-User", "editor-ed");
        await FirstWorkspaceIdAsync(editor);
        var workspaceId = await FirstWorkspaceIdAsync(alice);
        alice.DefaultRequestHeaders.Add("X-Workspace-Id", workspaceId.ToString());
        var first = await alice.PostAsJsonAsync($"/api/workspaces/{workspaceId}/invitations", new { role = "editor" });
        var firstToken = (await first.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
        Assert.Equal(HttpStatusCode.OK, (await editor.PostAsJsonAsync("/api/invitations/accept", new { token = firstToken })).StatusCode);
        editor.DefaultRequestHeaders.Add("X-Workspace-Id", workspaceId.ToString());
        var shipping = (await (await alice.PostAsJsonAsync("/api/job-roles", new { name = "出貨" })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // 可編輯的人不能邀請（也就不能藉邀請給人職務）；不是這個工作區的職務被拒絕；備註最多 60 字。
        var body = new { role = "editor", note = "小陳", jobRoleIds = new[] { shipping } };
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.PostAsJsonAsync($"/api/workspaces/{workspaceId}/invitations", body)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await alice.PostAsJsonAsync($"/api/workspaces/{workspaceId}/invitations", new { role = "editor", jobRoleIds = new[] { Guid.NewGuid() } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await alice.PostAsJsonAsync($"/api/workspaces/{workspaceId}/invitations", new { role = "editor", note = new string('長', 61) })).StatusCode);

        // 管理者可以：待接受清單看得到備註與職務。
        var created = await alice.PostAsJsonAsync($"/api/workspaces/{workspaceId}/invitations", body);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var invitation = await created.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("小陳", invitation.GetProperty("note").GetString());
        var pending = (await alice.GetFromJsonAsync<JsonElement>($"/api/workspaces/{workspaceId}/invitations")).EnumerateArray()
            .Single(item => item.GetProperty("id").GetGuid() == invitation.GetProperty("id").GetGuid());
        Assert.Equal(shipping, pending.GetProperty("jobRoleIds")[0].GetGuid());

        // 重新產生：只有管理者；舊連結作廢，新連結帶同樣的備註與職務。
        var renewUrl = $"/api/workspaces/{workspaceId}/invitations/{invitation.GetProperty("id").GetGuid()}/renew";
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.PostAsync(renewUrl, null)).StatusCode);
        var renewed = await alice.PostAsync(renewUrl, null);
        Assert.Equal(HttpStatusCode.Created, renewed.StatusCode);
        var fresh = await renewed.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(("小陳", shipping), (fresh.GetProperty("note").GetString(), fresh.GetProperty("jobRoleIds")[0].GetGuid()));
        Assert.NotEqual(invitation.GetProperty("token").GetString(), fresh.GetProperty("token").GetString());
        using var late = factory.CreateClient();
        late.DefaultRequestHeaders.Add("X-Test-User", "late-lee");
        Assert.Equal(HttpStatusCode.NotFound, (await late.PostAsJsonAsync("/api/invitations/accept", new { token = invitation.GetProperty("token").GetString() })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await alice.PostAsync(renewUrl, null)).StatusCode);
    }

    [Fact]
    public async Task Demo_identities_are_real_members_and_only_admins_can_add_them_in_the_verify_mode()
    {
        await using var factory = new WorkspaceApiFactory();
        using var alice = factory.CreateClient();
        alice.DefaultRequestHeaders.Add("X-Test-User", "alice");
        var workspaceId = await FirstWorkspaceIdAsync(alice);
        alice.DefaultRequestHeaders.Add("X-Workspace-Id", workspaceId.ToString());
        Assert.True((await alice.GetFromJsonAsync<JsonElement>("/api/auth/config")).GetProperty("demoIdentities").GetBoolean());
        foreach (var name in new[] { "業務", "老闆" })
            Assert.Equal(HttpStatusCode.OK, (await alice.PostAsJsonAsync("/api/job-roles", new { name })).StatusCode);

        var ensured = await alice.PostAsync("/api/demo/identities", null);
        Assert.Equal(HttpStatusCode.OK, ensured.StatusCode);
        Assert.All((await ensured.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray(), identity => Assert.True(identity.GetProperty("ready").GetBoolean()));

        // 老闆＝管理者自己，補上「老闆」職務（看得到老闆頁）。
        Assert.Equal("老闆", (await alice.GetFromJsonAsync<JsonElement>("/api/auth/me")).GetProperty("jobRoles")[0].GetProperty("name").GetString());
        // 切成業務：是這個工作區的可編輯成員，職務是「業務」（依名稱對到）；不能再加示範身分（只限管理者）。
        using var sales = factory.CreateClient();
        sales.DefaultRequestHeaders.Add("X-Test-User", "demo-sales");
        sales.DefaultRequestHeaders.Add("X-Workspace-Id", workspaceId.ToString());
        var me = await sales.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal("editor", me.GetProperty("roles")[0].GetString());
        Assert.Equal("業務", me.GetProperty("jobRoles")[0].GetProperty("name").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.PostAsync("/api/demo/identities", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await sales.GetAsync("/api/demo/identities")).StatusCode);
        // 再按一次不會重複加人。
        Assert.Equal(HttpStatusCode.OK, (await alice.PostAsync("/api/demo/identities", null)).StatusCode);
        Assert.Equal(4, (await alice.GetFromJsonAsync<JsonElement>($"/api/workspaces/{workspaceId}/members")).GetArrayLength());
    }

    [Fact]
    public async Task Demo_identities_do_not_exist_when_sign_in_is_required()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Authentication:BypassAuth", "false");
            builder.UseSetting("Authgear:Enabled", "true");
        });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Add("X-Test-User", "demo-sales");

        Assert.False((await client.GetFromJsonAsync<JsonElement>("/api/auth/config")).GetProperty("demoIdentities").GetBoolean());
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/api/demo/identities", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/demo/identities")).StatusCode);
    }

    [Fact]
    public async Task Column_totals_are_readable_by_viewers_and_only_accept_number_fields_in_the_workspace()

    {
        await using var factory = new WorkspaceApiFactory();
        using var alice = factory.CreateClient();
        using var viewer = factory.CreateClient();
        using var bob = factory.CreateClient();
        alice.DefaultRequestHeaders.Add("X-Test-User", "alice");
        viewer.DefaultRequestHeaders.Add("X-Test-User", "viewer-erin");
        bob.DefaultRequestHeaders.Add("X-Test-User", "bob");
        await FirstWorkspaceIdAsync(viewer);
        var customer = await CreateCustomerAsync(alice, "王小明", "台北市中山路");
        var workspaceId = await FirstWorkspaceIdAsync(alice);
        var invite = await alice.PostAsJsonAsync($"/api/workspaces/{workspaceId}/invitations", new { role = "viewer" });
        var token = (await invite.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
        Assert.Equal(HttpStatusCode.OK, (await viewer.PostAsJsonAsync("/api/invitations/accept", new { token })).StatusCode);
        viewer.DefaultRequestHeaders.Add("X-Workspace-Id", workspaceId.ToString());
        var table = await alice.GetFromJsonAsync<JsonElement>($"/api/tables/{customer.TableId}");
        var textFieldId = table.GetProperty("fields")[0].GetProperty("id").GetGuid();
        var url = $"/api/tables/{customer.TableId}/reports/totals";

        var counted = await viewer.PostAsJsonAsync(url, new { definition = new { filters = Array.Empty<object>() }, fieldIds = Array.Empty<Guid>() });
        Assert.Equal(HttpStatusCode.OK, counted.StatusCode);
        var body = await counted.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(3, body.GetProperty("count").GetInt64());
        Assert.Equal(0, body.GetProperty("sums").EnumerateObject().Count());

        var text = await alice.PostAsJsonAsync(url, new { fieldIds = new[] { textFieldId } });
        Assert.Equal(HttpStatusCode.BadRequest, text.StatusCode);
        Assert.Equal("invalid_report_field", await ProblemCodeAsync(text));
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PostAsJsonAsync(url, new { fieldIds = Array.Empty<Guid>() })).StatusCode);
    }

    [Fact]
    public async Task Viewers_can_read_history_but_only_editors_can_open_the_recycle_bin_or_restore()
    {
        await using var factory = new WorkspaceApiFactory();
        using var alice = factory.CreateClient();
        using var viewer = factory.CreateClient();
        using var bob = factory.CreateClient();
        alice.DefaultRequestHeaders.Add("X-Test-User", "alice");
        viewer.DefaultRequestHeaders.Add("X-Test-User", "viewer-hana");
        bob.DefaultRequestHeaders.Add("X-Test-User", "bob");
        await FirstWorkspaceIdAsync(viewer);
        var customer = await CreateCustomerAsync(alice, "王小明", "台北市中山路");
        var workspaceId = await FirstWorkspaceIdAsync(alice);
        var history = $"/api/tables/{customer.TableId}/records/{customer.RecordId}/history";
        var deleted = $"/api/tables/{customer.TableId}/records/deleted";
        var restore = $"/api/tables/{customer.TableId}/records/{customer.RecordId}/restore";

        Assert.Equal(HttpStatusCode.OK, (await alice.GetAsync(history)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await alice.GetAsync(deleted)).StatusCode);
        var badPage = await alice.GetAsync(deleted + "?page=1&pageSize=500");
        Assert.Equal(HttpStatusCode.BadRequest, badPage.StatusCode);
        // 這筆沒被刪除：還原回 409 而不是重複寫入。
        var notDeleted = await alice.PostAsJsonAsync(restore, new { expectedVersion = 1 });
        Assert.Equal(HttpStatusCode.Conflict, notDeleted.StatusCode);
        Assert.Equal("record_not_deleted", await ProblemCodeAsync(notDeleted));

        var invite = await alice.PostAsJsonAsync($"/api/workspaces/{workspaceId}/invitations", new { role = "viewer" });
        var token = (await invite.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
        Assert.Equal(HttpStatusCode.OK, (await viewer.PostAsJsonAsync("/api/invitations/accept", new { token })).StatusCode);
        viewer.DefaultRequestHeaders.Add("X-Workspace-Id", workspaceId.ToString());
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync(history)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync(deleted)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync(restore, new { expectedVersion = 1 })).StatusCode);

        // 其他工作區看不到這張表的紀錄與回收區。
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync(history)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync(deleted)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PostAsJsonAsync(restore, new { expectedVersion = 1 })).StatusCode);
    }

    [Fact]
    public async Task Viewer_can_list_orders_but_cannot_create_one()
    {
        await using var factory = new WorkspaceApiFactory();
        using var alice = factory.CreateClient();
        using var viewer = factory.CreateClient();
        alice.DefaultRequestHeaders.Add("X-Test-User", "alice");
        viewer.DefaultRequestHeaders.Add("X-Test-User", "viewer-carol");
        await FirstWorkspaceIdAsync(viewer);
        var customer = await CreateCustomerAsync(alice, "王小明", "台北市中山路");
        var orderTableId = await CreateOrderTableAsync(alice, customer.TableId);
        var workspaceId = await FirstWorkspaceIdAsync(alice);
        var invite = await alice.PostAsJsonAsync(
            $"/api/workspaces/{workspaceId}/invitations",
            new { role = "viewer" });
        Assert.Equal(HttpStatusCode.Created, invite.StatusCode);
        var token = (await invite.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("token").GetString();
        var accept = await viewer.PostAsJsonAsync("/api/invitations/accept", new { token });
        Assert.Equal(HttpStatusCode.OK, accept.StatusCode);

        viewer.DefaultRequestHeaders.Add("X-Workspace-Id", workspaceId.ToString());
        var list = await viewer.GetAsync($"/api/tables/{orderTableId}/records");
        var create = await viewer.PostAsJsonAsync(
            $"/api/tables/{orderTableId}/records",
            new
            {
                data = new
                {
                    order_date = "2026-10-05",
                    amount = 1200,
                    customer = customer.RecordId.ToString(),
                },
            });

        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
    }

    [Fact]
    public async Task Get_orders_does_not_return_the_order_page()
    {
        await using var factory = new WorkspaceApiFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/orders");
        var body = await response.Content.ReadAsStringAsync();

        Assert.DoesNotContain("登入後填寫訂單", body);
        Assert.DoesNotContain("帶出的客戶資料", body);
        Assert.DoesNotContain("已建立訂單", body);
    }

    [Theory]
    [InlineData("name", 201)]
    [InlineData("fieldKey", 101)]
    [InlineData("label", 201)]
    public async Task Overlong_table_names_and_field_keys_return_problem_details(
        string property,
        int length)
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var tooLong = new string('a', length);

        var response = await client.PostAsJsonAsync(
            "/api/tables",
            new
            {
                name = property == "name" ? tooLong : "專案",
                fields = new object[]
                {
                    new
                    {
                        fieldKey = property == "fieldKey" ? tooLong : "name",
                        label = property == "label" ? tooLong : "名稱",
                        type = "text",
                        required = false,
                        expectedVersion = 1,
                    },
                },
            });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Overlong_workspace_name_is_rejected_instead_of_truncated()
    {
        await using var factory = new WorkspaceApiFactory();
        using var alice = factory.CreateClient();
        alice.DefaultRequestHeaders.Add("X-Test-User", "alice");

        var response = await alice.PostAsJsonAsync(
            "/api/workspaces",
            new { name = new string('組', 201) });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(
            "workspace_name_too_long",
            body.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Link_field_rejects_malformed_and_missing_targets()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var customer = await CreateCustomerAsync(client, "王小明", "台北市中山路");
        var orderTableId = await CreateOrderTableAsync(client, customer.TableId);

        var malformed = await client.PostAsJsonAsync(
            $"/api/tables/{orderTableId}/records",
            new { data = new { order_date = "2026-10-05", amount = 1, customer = "not-an-id" } });
        var missing = await client.PostAsJsonAsync(
            $"/api/tables/{orderTableId}/records",
            new { data = new { order_date = "2026-10-05", amount = 1, customer = Guid.NewGuid().ToString() } });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, malformed.StatusCode);
        Assert.Equal("invalid_link", await FirstErrorCodeAsync(malformed));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, missing.StatusCode);
        Assert.Equal("link_target_not_found", await FirstErrorCodeAsync(missing));
    }

    [Fact]
    public async Task Link_fields_expose_and_update_the_detail_flag()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var parent = await client.PostAsJsonAsync("/api/tables", new
        {
            name = "訂單",
            fields = new object[] { new { fieldKey = "no", label = "單號", type = "text", required = false, expectedVersion = 1 } },
        });
        Assert.Equal(HttpStatusCode.Created, parent.StatusCode);
        var parentId = (await parent.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var child = await client.PostAsJsonAsync("/api/tables", new
        {
            name = "訂單明細",
            fields = new object[]
            {
                new { fieldKey = "order", label = "所屬訂單", type = "link", required = false, expectedVersion = 1, linkedTableId = parentId, isDetail = true },
                new { fieldKey = "item", label = "品項", type = "text", required = false, expectedVersion = 1 },
            },
        });
        Assert.Equal(HttpStatusCode.Created, child.StatusCode);
        var table = await child.Content.ReadFromJsonAsync<JsonElement>();
        var fields = table.GetProperty("fields").EnumerateArray().ToArray();
        var link = fields.Single(field => field.GetProperty("fieldKey").GetString() == "order");
        Assert.True(link.GetProperty("isDetail").GetBoolean());
        Assert.False(fields.Single(field => field.GetProperty("fieldKey").GetString() == "item").GetProperty("isDetail").GetBoolean());

        var tableId = table.GetProperty("id").GetGuid();
        var switched = await client.PatchAsJsonAsync(
            $"/api/tables/{tableId}/fields/{link.GetProperty("id").GetGuid()}",
            new { isDetail = false, expectedVersion = table.GetProperty("version").GetInt32() });
        Assert.Equal(HttpStatusCode.OK, switched.StatusCode);
        var after = await switched.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(after.GetProperty("fields").EnumerateArray()
            .Single(field => field.GetProperty("fieldKey").GetString() == "order").GetProperty("isDetail").GetBoolean());

        var textDetail = await client.PostAsJsonAsync($"/api/tables/{tableId}/fields", new
        {
            fieldKey = "note", label = "備註", type = "text", required = false,
            expectedVersion = after.GetProperty("version").GetInt32(), isDetail = true,
        });
        Assert.Equal(HttpStatusCode.BadRequest, textDetail.StatusCode);
        Assert.Equal("detail_requires_link", await ProblemCodeAsync(textDetail));
    }

    [Fact]
    public async Task Linked_record_and_table_cannot_be_deleted_while_referenced()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var customer = await CreateCustomerAsync(client, "王小明", "台北市中山路");
        var orderTableId = await CreateOrderTableAsync(client, customer.TableId);
        var order = await client.PostAsJsonAsync(
            $"/api/tables/{orderTableId}/records",
            new { data = new { order_date = "2026-10-05", amount = 1, customer = customer.RecordId.ToString() } });
        Assert.Equal(HttpStatusCode.Created, order.StatusCode);

        var deleteRecord = await client.DeleteAsync(
            $"/api/tables/{customer.TableId}/records/{customer.RecordId}?expectedVersion=1");
        var customerTable = await client.GetFromJsonAsync<JsonElement>(
            $"/api/tables/{customer.TableId}");
        var deleteTable = await client.DeleteAsync(
            $"/api/tables/{customer.TableId}?expectedVersion={customerTable.GetProperty("version").GetInt32()}");

        Assert.Equal(HttpStatusCode.Conflict, deleteRecord.StatusCode);
        using (var problem = JsonDocument.Parse(await deleteRecord.Content.ReadAsStringAsync()))
        {
            var root = problem.RootElement;
            Assert.Equal("record_referenced", root.GetProperty("code").GetString());
            Assert.Equal(orderTableId, root.GetProperty("referencingTableId").GetGuid());
            Assert.Equal("訂單", root.GetProperty("referencingTableName").GetString());
            Assert.Equal("客戶", root.GetProperty("referencingFieldLabel").GetString());
            Assert.Equal(1, root.GetProperty("referencingCount").GetInt32());
            using var orderBody = JsonDocument.Parse(await order.Content.ReadAsStringAsync());
            Assert.Equal(orderBody.RootElement.GetProperty("id").GetGuid(), root.GetProperty("referencingRecordId").GetGuid());
        }
        Assert.Equal(HttpStatusCode.Conflict, deleteTable.StatusCode);
        Assert.Equal("table_referenced", await ProblemCodeAsync(deleteTable));
    }

    [Fact]
    public async Task Records_can_be_fetched_by_ids_and_searched_by_text()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var customer = await CreateCustomerAsync(client, "王小明", "台北市中山路");
        var second = await CreateCustomerRecordAsync(client, customer.TableId, "陳大文");
        await CreateCustomerRecordAsync(client, customer.TableId, "100%_純文字");

        var byIds = await client.GetFromJsonAsync<JsonElement>(
            $"/api/tables/{customer.TableId}/records?ids={customer.RecordId},{second}");
        var search = await client.GetFromJsonAsync<JsonElement>(
            $"/api/tables/{customer.TableId}/records?searchField=name&search=大文");
        var wildcard = await client.GetFromJsonAsync<JsonElement>(
            $"/api/tables/{customer.TableId}/records?searchField=name&search={Uri.EscapeDataString("%_")}");
        var invalidField = await client.GetAsync(
            $"/api/tables/{customer.TableId}/records?searchField=missing&search=x");

        Assert.Equal(2, byIds.GetProperty("totalCount").GetInt32());
        Assert.Equal(
            "陳大文",
            Assert.Single(search.GetProperty("items").EnumerateArray())
                .GetProperty("data").GetProperty("name").GetString());
        Assert.Equal(1, wildcard.GetProperty("totalCount").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, invalidField.StatusCode);
    }

    [Fact]
    public async Task Link_field_cannot_point_to_a_table_in_another_workspace()
    {
        await using var factory = new WorkspaceApiFactory();
        using var alice = factory.CreateClient();
        using var bob = factory.CreateClient();
        alice.DefaultRequestHeaders.Add("X-Test-User", "alice");
        bob.DefaultRequestHeaders.Add("X-Test-User", "bob");
        var bobCustomers = await CreateCustomerAsync(bob, "Bob 的客戶", "高雄");

        var response = await alice.PostAsJsonAsync(
            "/api/tables",
            new
            {
                name = "訂單",
                fields = new object[]
                {
                    new
                    {
                        fieldKey = "customer",
                        label = "客戶",
                        type = "link",
                        required = false,
                        expectedVersion = 1,
                        linkedTableId = bobCustomers.TableId,
                    },
                },
            });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_link_target", await ProblemCodeAsync(response));
    }

    [Fact]
    public async Task Admin_invitation_lets_another_user_join_with_the_invited_role()
    {
        await using var factory = new WorkspaceApiFactory();
        using var alice = factory.CreateClient();
        using var bob = factory.CreateClient();
        alice.DefaultRequestHeaders.Add("X-Test-User", "alice");
        bob.DefaultRequestHeaders.Add("X-Test-User", "bob");
        var workspaceId = await FirstWorkspaceIdAsync(alice);
        await FirstWorkspaceIdAsync(bob);

        var invite = await alice.PostAsJsonAsync(
            $"/api/workspaces/{workspaceId}/invitations",
            new { role = "editor" });
        Assert.Equal(HttpStatusCode.Created, invite.StatusCode);
        var token = (await invite.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("token").GetString();

        var accept = await bob.PostAsJsonAsync("/api/invitations/accept", new { token });
        var reuse = await bob.PostAsJsonAsync("/api/invitations/accept", new { token });

        Assert.Equal(HttpStatusCode.OK, accept.StatusCode);
        var joined = await accept.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(workspaceId, joined.GetProperty("id").GetGuid());
        Assert.Equal("editor", joined.GetProperty("role").GetString());
        Assert.Equal(HttpStatusCode.NotFound, reuse.StatusCode);
        Assert.Equal("invitation_not_found", await ProblemCodeAsync(reuse));

        bob.DefaultRequestHeaders.Add("X-Workspace-Id", workspaceId.ToString());
        var bobCreatesTable = await bob.PostAsJsonAsync("/api/tables", new { name = "共用表單" });
        Assert.Equal(HttpStatusCode.Forbidden, bobCreatesTable.StatusCode);

        var members = await alice.GetFromJsonAsync<JsonElement>(
            $"/api/workspaces/{workspaceId}/members");
        Assert.Equal(
            ["alice", "bob"],
            members.EnumerateArray()
                .Select(member => member.GetProperty("userId").GetString()!)
                .Order()
                .ToArray());
    }

    [Fact]
    public async Task Member_management_requires_admin_and_hides_foreign_workspaces()
    {
        await using var factory = new WorkspaceApiFactory();
        using var alice = factory.CreateClient();
        using var carol = factory.CreateClient();
        alice.DefaultRequestHeaders.Add("X-Test-User", "alice");
        carol.DefaultRequestHeaders.Add("X-Test-User", "viewer-carol");
        var aliceWorkspace = await FirstWorkspaceIdAsync(alice);
        var carolWorkspace = await FirstWorkspaceIdAsync(carol);

        var outsider = await carol.GetAsync($"/api/workspaces/{aliceWorkspace}/members");
        var viewerInvites = await carol.PostAsJsonAsync(
            $"/api/workspaces/{carolWorkspace}/invitations",
            new { role = "viewer" });
        var invalidRole = await alice.PostAsJsonAsync(
            $"/api/workspaces/{aliceWorkspace}/invitations",
            new { role = "owner" });

        Assert.Equal(HttpStatusCode.NotFound, outsider.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, viewerInvites.StatusCode);
        Assert.Equal("admin_required", await ProblemCodeAsync(viewerInvites));
        Assert.Equal(HttpStatusCode.BadRequest, invalidRole.StatusCode);
        Assert.Equal("invalid_role", await ProblemCodeAsync(invalidRole));
    }

    [Fact]
    public async Task Last_admin_cannot_demote_or_remove_themselves()
    {
        await using var factory = new WorkspaceApiFactory();
        using var alice = factory.CreateClient();
        alice.DefaultRequestHeaders.Add("X-Test-User", "alice");
        var workspaceId = await FirstWorkspaceIdAsync(alice);

        var demote = await alice.PutAsJsonAsync(
            $"/api/workspaces/{workspaceId}/members/alice",
            new { role = "viewer" });
        var leave = await alice.DeleteAsync($"/api/workspaces/{workspaceId}/members/alice");

        Assert.Equal(HttpStatusCode.Conflict, demote.StatusCode);
        Assert.Equal("last_admin", await ProblemCodeAsync(demote));
        Assert.Equal(HttpStatusCode.Conflict, leave.StatusCode);
    }

    [Fact]
    public void Production_refuses_to_start_with_authentication_disabled()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("Authgear:Enabled", "false");
        });

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("not allowed in the Production environment", error.ToString());
    }

    [Fact]
    public void Production_refuses_to_start_when_authentication_bypass_is_enabled()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("Authentication:BypassAuth", "true");
        });

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains(
            "Authentication:BypassAuth is not allowed",
            error.ToString());
    }

    [Fact]
    public async Task Import_creates_a_table_and_records_from_edited_rows()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/tables/import",
            new
            {
                name = "匯入客戶",
                fields = new object[]
                {
                    new { label = "姓名", type = "text", required = true },
                    new { label = "金額", type = "number", required = false, numberMode = "decimal" },
                    new { label = "狀態", type = "singleSelect", required = false, options = new[] { "待處理", "完成" } },
                },
                rows = new[]
                {
                    new[] { "王小明", "12.5", "待處理" },
                    new string?[] { " ", null, null },
                    new[] { "林小華", "", "完成" },
                },
            });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var tableId = body.RootElement.GetProperty("id").GetGuid();
        Assert.Equal(3, body.RootElement.GetProperty("fields").GetArrayLength());
        Assert.StartsWith("f", body.RootElement.GetProperty("fields")[0].GetProperty("fieldKey").GetString());

        var records = await client.GetFromJsonAsync<JsonElement>($"/api/tables/{tableId}/records");
        Assert.Equal(2, records.GetProperty("totalCount").GetInt32());
        var nameKey = body.RootElement.GetProperty("fields")[0].GetProperty("fieldKey").GetString()!;
        var amountKey = body.RootElement.GetProperty("fields")[1].GetProperty("fieldKey").GetString()!;
        var statusKey = body.RootElement.GetProperty("fields")[2].GetProperty("fieldKey").GetString()!;
        var imported = records.GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("data"))
            .Single(data => data.GetProperty(nameKey).GetString() == "王小明");
        Assert.Equal(12.5m, imported.GetProperty(amountKey).GetDecimal());
        Assert.Equal("option_1", imported.GetProperty(statusKey).GetString());
    }

    [Fact]
    public async Task Invalid_import_does_not_leave_a_table()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/tables/import",
            new
            {
                name = "缺姓名",
                fields = new object[]
                {
                    new { label = "姓名", type = "text", required = true },
                    new { label = "備註", type = "text", required = false },
                },
                rows = new[] { new[] { "", "有備註" } },
            });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var tables = await client.GetFromJsonAsync<JsonElement>("/api/tables");
        Assert.Equal(0, tables.GetArrayLength());
    }

    [Fact]
    public async Task Field_presets_can_be_saved_and_do_not_change_existing_tables()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var createdTable = await client.PostAsJsonAsync("/api/tables", new { name = "舊表" });
        Assert.Equal(HttpStatusCode.Created, createdTable.StatusCode);

        var create = await client.PostAsJsonAsync(
            "/api/field-presets",
            new
            {
                label = "電話",
                type = "text",
                required = true,
            });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var preset = await create.Content.ReadFromJsonAsync<JsonElement>();
        var presetId = preset.GetProperty("id").GetGuid();

        var listed = await client.GetFromJsonAsync<JsonElement>("/api/field-presets");
        Assert.Equal("電話", listed[0].GetProperty("label").GetString());
        Assert.True(listed[0].GetProperty("required").GetBoolean());

        var tables = await client.GetFromJsonAsync<JsonElement>("/api/tables");
        Assert.Equal(0, tables[0].GetProperty("fields").GetArrayLength());

        var deleted = await client.DeleteAsync($"/api/field-presets/{presetId}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        var after = await client.GetFromJsonAsync<JsonElement>("/api/field-presets");
        Assert.Equal(0, after.GetArrayLength());
    }

    [Fact]
    public async Task Editor_cannot_save_a_field_preset()
    {
        await using var factory = new WorkspaceApiFactory();
        using var alice = factory.CreateClient();
        using var bob = factory.CreateClient();
        alice.DefaultRequestHeaders.Add("X-Test-User", "alice");
        bob.DefaultRequestHeaders.Add("X-Test-User", "bob");
        var workspaceId = await FirstWorkspaceIdAsync(alice);
        await FirstWorkspaceIdAsync(bob);
        var invite = await alice.PostAsJsonAsync(
            $"/api/workspaces/{workspaceId}/invitations",
            new { role = "editor" });
        var token = (await invite.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
        await bob.PostAsJsonAsync("/api/invitations/accept", new { token });
        bob.DefaultRequestHeaders.Add("X-Workspace-Id", workspaceId.ToString());

        var response = await bob.PostAsJsonAsync(
            "/api/field-presets",
            new { label = "電話", type = "text", required = false });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Xlsx_preview_skips_blank_headers()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("訂單");
        sheet.Cell(1, 1).Value = "客戶";
        sheet.Cell(1, 2).Value = "";
        sheet.Cell(1, 3).Value = "金額";
        sheet.Cell(2, 1).Value = "王小明";
        sheet.Cell(2, 3).Value = 20;
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        stream.Position = 0;
        using var content = new MultipartFormDataContent();
        var file = new StreamContent(stream);
        file.Headers.ContentType = new MediaTypeHeaderValue(
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        content.Add(file, "file", "orders.xlsx");

        var response = await client.PostAsync("/api/imports/xlsx", content);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var preview = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("訂單", preview.GetProperty("suggestedName").GetString());
        Assert.Equal(2, preview.GetProperty("fields").GetArrayLength());
        Assert.Equal("金額", preview.GetProperty("fields")[1].GetProperty("label").GetString());
        Assert.Equal("integer", preview.GetProperty("fields")[1].GetProperty("numberMode").GetString());
    }

    [Fact]
    public async Task Editor_cannot_import_a_table()
    {
        await using var factory = new WorkspaceApiFactory();
        using var alice = factory.CreateClient();
        using var bob = factory.CreateClient();
        alice.DefaultRequestHeaders.Add("X-Test-User", "alice");
        bob.DefaultRequestHeaders.Add("X-Test-User", "bob");
        var workspaceId = await FirstWorkspaceIdAsync(alice);
        await FirstWorkspaceIdAsync(bob);
        var invite = await alice.PostAsJsonAsync(
            $"/api/workspaces/{workspaceId}/invitations",
            new { role = "editor" });
        var token = (await invite.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
        await bob.PostAsJsonAsync("/api/invitations/accept", new { token });
        bob.DefaultRequestHeaders.Add("X-Workspace-Id", workspaceId.ToString());

        var response = await bob.PostAsJsonAsync(
            "/api/tables/import",
            new
            {
                name = "不該建立",
                fields = new object[] { new { label = "姓名", type = "text", required = false } },
                rows = Array.Empty<string[]>(),
            });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private static async Task<Guid> FirstWorkspaceIdAsync(HttpClient client)
    {
        var workspaces = await client.GetFromJsonAsync<JsonElement>("/api/workspaces");
        return workspaces[0].GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task Empty_display_name_is_filled_from_the_profile_and_not_replaced()
    {
        await using var factory = new WorkspaceApiFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-User", "noname-amy");
        var workspaceId = await FirstWorkspaceIdAsync(client);

        var before = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal(JsonValueKind.Null, before.GetProperty("displayName").ValueKind);

        var filled = await client.PutAsJsonAsync(
            $"/api/workspaces/{workspaceId}/members/me/display-name",
            new { displayName = " Amy " });
        var replaced = await client.PutAsJsonAsync(
            $"/api/workspaces/{workspaceId}/members/me/display-name",
            new { displayName = "其他人" });

        Assert.Equal(HttpStatusCode.OK, filled.StatusCode);
        Assert.Equal("Amy", (await filled.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("displayName").GetString());
        Assert.Equal("Amy", (await replaced.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("displayName").GetString());

        var me = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal("Amy", me.GetProperty("displayName").GetString());
        var members = await client.GetFromJsonAsync<JsonElement>($"/api/workspaces/{workspaceId}/members");
        Assert.Equal("Amy", members[0].GetProperty("displayName").GetString());
    }

    private static async Task<string?> ProblemCodeAsync(HttpResponseMessage response)
    {
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("code").GetString();
    }

    private static async Task<string?> FirstErrorCodeAsync(HttpResponseMessage response)
    {
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("errors")[0].GetProperty("code").GetString();
    }

    private sealed record CustomerFixture(Guid TableId, Guid RecordId);

    private static async Task<CustomerFixture> CreateCustomerAsync(
        HttpClient client,
        string name,
        string address)
    {
        var createTable = await client.PostAsJsonAsync(
            "/api/tables",
            new
            {
                name = "客戶",
                fields = new object[]
                {
                    new
                    {
                        fieldKey = "name",
                        label = "姓名",
                        type = "text",
                        required = true,
                        expectedVersion = 1,
                    },
                    new
                    {
                        fieldKey = "address",
                        label = "地址",
                        type = "text",
                        required = false,
                        expectedVersion = 1,
                    },
                },
            });
        Assert.Equal(HttpStatusCode.Created, createTable.StatusCode);
        using var tableBody = JsonDocument.Parse(await createTable.Content.ReadAsStringAsync());
        var tableId = tableBody.RootElement.GetProperty("id").GetGuid();
        var createRecord = await client.PostAsJsonAsync(
            $"/api/tables/{tableId}/records",
            new { data = new { name, address } });
        Assert.Equal(HttpStatusCode.Created, createRecord.StatusCode);
        using var recordBody = JsonDocument.Parse(await createRecord.Content.ReadAsStringAsync());
        return new CustomerFixture(tableId, recordBody.RootElement.GetProperty("id").GetGuid());
    }

    private static async Task<Guid> CreateCustomerRecordAsync(
        HttpClient client,
        Guid customerTableId,
        string name)
    {
        var createRecord = await client.PostAsJsonAsync(
            $"/api/tables/{customerTableId}/records",
            new { data = new { name } });
        Assert.Equal(HttpStatusCode.Created, createRecord.StatusCode);
        using var recordBody = JsonDocument.Parse(await createRecord.Content.ReadAsStringAsync());
        return recordBody.RootElement.GetProperty("id").GetGuid();
    }

    private static async Task<Guid> CreateOrderTableAsync(
        HttpClient client,
        Guid customerTableId,
        string amountMode = "decimal")
    {
        var createTable = await client.PostAsJsonAsync(
            "/api/tables",
            new
            {
                name = "訂單",
                fields = new object[]
                {
                    new
                    {
                        fieldKey = "order_date",
                        label = "日期",
                        type = "date",
                        required = true,
                        expectedVersion = 1,
                    },
                    new
                    {
                        fieldKey = "amount",
                        label = "金額",
                        type = "number",
                        required = true,
                        expectedVersion = 1,
                        numberMode = amountMode,
                    },
                    new
                    {
                        fieldKey = "customer",
                        label = "客戶",
                        type = "link",
                        required = true,
                        expectedVersion = 1,
                        linkedTableId = customerTableId,
                    },
                },
            });
        Assert.Equal(HttpStatusCode.Created, createTable.StatusCode);
        using var tableBody = JsonDocument.Parse(await createTable.Content.ReadAsStringAsync());
        return tableBody.RootElement.GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task Order_demo_seeds_master_detail_records_and_refuses_a_second_copy()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        var created = await client.PostAsync("/api/demo/orders", null);
        Assert.Equal(HttpStatusCode.NoContent, created.StatusCode);

        var tablesResponse = await client.GetAsync("/api/tables");
        Assert.Equal(HttpStatusCode.OK, tablesResponse.StatusCode);
        using var tablesBody = JsonDocument.Parse(await tablesResponse.Content.ReadAsStringAsync());
        var tables = tablesBody.RootElement.EnumerateArray().ToArray();
        Assert.Equal(
            new[] { "商品目錄", "客戶名單", "訂單主檔", "訂單明細" }.OrderBy(name => name, StringComparer.Ordinal),
            tables.Select(table => table.GetProperty("name").GetString()!).OrderBy(name => name, StringComparer.Ordinal));

        var orders = tables.Single(table => table.GetProperty("name").GetString() == "訂單主檔");
        var lines = tables.Single(table => table.GetProperty("name").GetString() == "訂單明細");
        var orderFields = orders.GetProperty("fields").EnumerateArray()
            .Select(field => field.GetProperty("fieldKey").GetString())
            .ToArray();
        Assert.Contains("customer_name", orderFields);
        Assert.DoesNotContain("product_name", orderFields);

        var orderPage = await client.GetAsync(
            $"/api/tables/{orders.GetProperty("id").GetGuid()}/records?pageSize=20");
        using var orderBody = JsonDocument.Parse(await orderPage.Content.ReadAsStringAsync());
        var order = orderBody.RootElement.GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("data").GetProperty("order_no").GetString() == "ORD20260100");
        Assert.Equal("溫立誠", order.GetProperty("lookups").GetProperty("customer_name").GetString());
        Assert.False(order.GetProperty("data").TryGetProperty("customer_name", out _));

        var linePage = await client.GetAsync(
            $"/api/tables/{lines.GetProperty("id").GetGuid()}/records?pageSize=20&filterField=order_id&filterValue={order.GetProperty("id").GetGuid()}");
        using var lineBody = JsonDocument.Parse(await linePage.Content.ReadAsStringAsync());
        var lineItems = lineBody.RootElement.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(2, lineItems.Length);
        var cable = lineItems.Single(item =>
            item.GetProperty("lookups").GetProperty("product_name").GetString() == "充電線");
        Assert.Equal("行動配件", cable.GetProperty("lookups").GetProperty("product_category").GetString());
        Assert.False(cable.GetProperty("data").TryGetProperty("product_name", out _));
        Assert.False(cable.GetProperty("data").TryGetProperty("unit_price", out _));
        Assert.Equal(199, cable.GetProperty("data").GetProperty("subtotal").GetInt32());
        Assert.Equal(2689, order.GetProperty("data").GetProperty("total_amount").GetInt32());
        Assert.Equal(199, cable.GetProperty("data").GetProperty("subtotal").GetDecimal());
        Assert.Equal(2689, order.GetProperty("data").GetProperty("total_amount").GetDecimal());

        var again = await client.PostAsync("/api/demo/orders", null);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    [Fact]
    public async Task Templates_list_previews_and_apply_once_per_operation()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        var list = await client.GetFromJsonAsync<JsonElement>("/api/templates");
        Assert.Equal(["inventory", "orders", "repairs", "events"], list.EnumerateArray().Select(t => t.GetProperty("key").GetString()));
        var repairs = list.EnumerateArray().Single(t => t.GetProperty("key").GetString() == "repairs");
        Assert.Equal("維修工單", repairs.GetProperty("mainTable").GetString());
        Assert.Contains(repairs.GetProperty("relations").EnumerateArray(), r => r.GetProperty("from").GetString() == "維修項目" && r.GetProperty("to").GetString() == "維修工單");

        var key = Guid.NewGuid();
        var first = await client.PostAsJsonAsync("/api/templates/repairs/apply", new { operationId = key, includeSampleData = true });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var main = await first.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("維修工單", main.GetProperty("name").GetString());
        var replay = await client.PostAsJsonAsync("/api/templates/repairs/apply", new { operationId = key, includeSampleData = true });
        Assert.Equal(main.GetProperty("id").GetGuid(), (await replay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid());
        Assert.Equal(4, (await client.GetFromJsonAsync<JsonElement>("/api/tables")).GetArrayLength());

        var views = await client.GetFromJsonAsync<JsonElement>($"/api/tables/{main.GetProperty("id").GetGuid()}/views");
        Assert.Equal(2, views.GetArrayLength());
        var boards = await client.GetFromJsonAsync<JsonElement>("/api/dashboards");
        Assert.Equal("維修工單總覽", Assert.Single(boards.EnumerateArray()).GetProperty("name").GetString());

        var again = await client.PostAsJsonAsync("/api/templates/repairs/apply", new { operationId = Guid.NewGuid(), includeSampleData = false });
        Assert.Equal("維修工單 2", (await again.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("name").GetString());
        Assert.Contains((await client.GetFromJsonAsync<JsonElement>("/api/dashboards")).EnumerateArray(), board => board.GetProperty("name").GetString() == "維修工單總覽 2");

        var missing = await client.PostAsJsonAsync("/api/templates/repairs/apply", new { includeSampleData = true });
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal("template_operation_required", await ProblemCodeAsync(missing));
        var unknown = await client.PostAsJsonAsync("/api/templates/nope/apply", new { operationId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task Only_admins_can_see_or_apply_templates()
    {
        await using var factory = new WorkspaceApiFactory();
        using var alice = factory.CreateClient();
        using var editor = factory.CreateClient();
        alice.DefaultRequestHeaders.Add("X-Test-User", "alice");
        editor.DefaultRequestHeaders.Add("X-Test-User", "editor-dan");
        await FirstWorkspaceIdAsync(editor);
        var workspaceId = await FirstWorkspaceIdAsync(alice);
        var invite = await alice.PostAsJsonAsync($"/api/workspaces/{workspaceId}/invitations", new { role = "editor" });
        var token = (await invite.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
        Assert.Equal(HttpStatusCode.OK, (await editor.PostAsJsonAsync("/api/invitations/accept", new { token })).StatusCode);
        editor.DefaultRequestHeaders.Add("X-Workspace-Id", workspaceId.ToString());

        Assert.Equal(HttpStatusCode.Forbidden, (await editor.GetAsync("/api/templates")).StatusCode);
        var apply = await editor.PostAsJsonAsync("/api/templates/orders/apply", new { operationId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.Forbidden, apply.StatusCode);
        alice.DefaultRequestHeaders.Add("X-Workspace-Id", workspaceId.ToString());
        Assert.Equal(0, (await alice.GetFromJsonAsync<JsonElement>("/api/tables")).GetArrayLength());
    }

    [Fact]
    public async Task Batch_creates_rows_and_dry_run_writes_nothing()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var tableId = await CreateQuantityTableAsync(client);
        var endpoint = $"/api/tables/{tableId}/records/batch";

        var dryRun = await client.PostAsJsonAsync(endpoint, new
        {
            dryRun = true,
            operations = new[] { new { data = new { name = "A", qty = 1 } } },
        });
        Assert.Equal(HttpStatusCode.OK, dryRun.StatusCode);
        Assert.Equal(0, await RecordCountAsync(client, tableId));

        var created = await client.PostAsJsonAsync(endpoint, new
        {
            operations = new[]
            {
                new { data = new { name = "A", qty = 1 } },
                new { data = new { name = "B", qty = 2 } },
            },
        });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var body = await created.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, body.GetProperty("created").GetInt32());
        Assert.Equal(2, body.GetProperty("items").GetArrayLength());
        Assert.Equal(2, await RecordCountAsync(client, tableId));
    }

    [Fact]
    public async Task Batch_reports_errors_per_row_and_rejects_the_whole_batch()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var tableId = await CreateQuantityTableAsync(client);

        var response = await client.PostAsJsonAsync($"/api/tables/{tableId}/records/batch", new
        {
            operations = new object[]
            {
                new { data = new { name = "合法", qty = 1 } },
                new { data = new { name = "", qty = "三" } },
            },
        });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("batch_validation_failed", problem.GetProperty("code").GetString());
        var row = Assert.Single(problem.GetProperty("rows").EnumerateArray());
        Assert.Equal(1, row.GetProperty("index").GetInt32());
        var keys = row.GetProperty("errors").EnumerateArray()
            .Select(error => error.GetProperty("fieldKey").GetString())
            .ToArray();
        Assert.Contains("name", keys);
        Assert.Contains("qty", keys);
        Assert.Equal(0, await RecordCountAsync(client, tableId));
    }

    [Fact]
    public async Task Batch_rejects_empty_or_oversized_batches()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var tableId = await CreateQuantityTableAsync(client);
        var endpoint = $"/api/tables/{tableId}/records/batch";

        var empty = await client.PostAsJsonAsync(endpoint, new { operations = Array.Empty<object>() });
        var tooMany = await client.PostAsJsonAsync(endpoint, new
        {
            operations = Enumerable.Range(0, 201).Select(index => new { data = new { name = $"R{index}" } }),
        });

        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
    }

    [Fact]
    public async Task Batch_update_with_stale_version_returns_conflict()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var tableId = await CreateQuantityTableAsync(client);
        var record = await (await client.PostAsJsonAsync(
                $"/api/tables/{tableId}/records",
                new { data = new { name = "A", qty = 1 } }))
            .Content.ReadFromJsonAsync<JsonElement>();
        var recordId = record.GetProperty("id").GetGuid();

        var response = await client.PostAsJsonAsync($"/api/tables/{tableId}/records/batch", new
        {
            operations = new[] { new { recordId, expectedVersion = 99, data = new { qty = 5 } } },
        });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("batch_version_conflict", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Viewer_cannot_write_through_the_batch_endpoint()
    {
        await using var factory = new WorkspaceApiFactory();
        using var alice = factory.CreateClient();
        using var viewer = factory.CreateClient();
        alice.DefaultRequestHeaders.Add("X-Test-User", "alice");
        viewer.DefaultRequestHeaders.Add("X-Test-User", "viewer-dan");
        await FirstWorkspaceIdAsync(viewer);
        var tableId = await CreateQuantityTableAsync(alice);
        var workspaceId = await FirstWorkspaceIdAsync(alice);
        var invite = await alice.PostAsJsonAsync(
            $"/api/workspaces/{workspaceId}/invitations",
            new { role = "viewer" });
        var token = (await invite.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("token").GetString();
        await viewer.PostAsJsonAsync("/api/invitations/accept", new { token });
        viewer.DefaultRequestHeaders.Add("X-Workspace-Id", workspaceId.ToString());

        var response = await viewer.PostAsJsonAsync($"/api/tables/{tableId}/records/batch", new
        {
            operations = new[] { new { data = new { name = "偷寫" } } },
        });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(0, await RecordCountAsync(alice, tableId));
    }

    [Fact]
    public async Task Formula_previews_use_the_server_calculation_and_write_nothing()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var created = await client.PostAsJsonAsync("/api/tables", new
        {
            name = "預覽表",
            fields = new object[]
            {
                new { fieldKey = "qty", label = "數量", type = "number", required = false, numberMode = "decimal" },
                new { fieldKey = "total", label = "小計", type = "formula", expression = "IF({qty} > 10, {qty} * 0.9, {qty})" },
            },
        });
        var tableId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var preview = await client.PostAsJsonAsync($"/api/tables/{tableId}/records/preview", new { data = new { qty = 20 } });
        var body = await preview.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        Assert.Equal(18m, body.GetProperty("values").GetProperty("total").GetDecimal());
        Assert.Equal(0, await RecordCountAsync(client, tableId));

        var invalid = await client.PostAsJsonAsync($"/api/tables/{tableId}/formulas/preview", new { expression = "IF({qty} > 1, 2)" });
        var result = await invalid.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(result.GetProperty("valid").GetBoolean());
        Assert.False(string.IsNullOrEmpty(result.GetProperty("error").GetString()));
    }

    [Fact]
    public async Task Formula_preview_lists_numeric_columns_and_their_values_even_with_a_syntax_error()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/demo/orders", null)).StatusCode);
        var tables = await client.GetFromJsonAsync<JsonElement>("/api/tables");
        var lines = tables.EnumerateArray().Single(table => table.GetProperty("name").GetString() == "訂單明細");
        var lineId = lines.GetProperty("id").GetGuid();
        var subtotalId = lines.GetProperty("fields").EnumerateArray()
            .Single(field => field.GetProperty("fieldKey").GetString() == "subtotal").GetProperty("id").GetGuid();

        var valid = await (await client.PostAsJsonAsync(
            $"/api/tables/{lineId}/formulas/preview",
            new { expression = "{quantity} * 2", fieldId = subtotalId, sampleSize = 3 }))
            .Content.ReadFromJsonAsync<JsonElement>();

        Assert.True(valid.GetProperty("valid").GetBoolean());
        var columns = valid.GetProperty("columns").EnumerateArray().Select(item => item.GetString()).ToArray();
        Assert.Contains("quantity", columns);
        Assert.Contains("unit_price", columns);
        Assert.DoesNotContain("product_name", columns);
        Assert.DoesNotContain("subtotal", columns);
        foreach (var sample in valid.GetProperty("samples").EnumerateArray())
        {
            var inputs = sample.GetProperty("inputs");
            Assert.Equal(inputs.GetProperty("quantity").GetDecimal() * 2, sample.GetProperty("value").GetDecimal());
            Assert.Equal(JsonValueKind.Number, inputs.GetProperty("unit_price").ValueKind);
        }

        var lineRecords = await client.GetFromJsonAsync<JsonElement>($"/api/tables/{lineId}/records?pageSize=50");
        var lastIds = lineRecords.GetProperty("items").EnumerateArray().Take(2).Select(item => item.GetProperty("id").GetGuid()).ToArray();
        var forPage = await (await client.PostAsJsonAsync(
            $"/api/tables/{lineId}/formulas/preview",
            new { expression = "{quantity} * 2", recordIds = lastIds }))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(
            lastIds.OrderBy(id => id),
            forPage.GetProperty("samples").EnumerateArray().Select(item => item.GetProperty("recordId").GetGuid()).OrderBy(id => id));

        var textLookup = await (await client.PostAsJsonAsync(
            $"/api/tables/{lineId}/formulas/preview",
            new { expression = "{product_name} * 2", sampleSize = 1 }))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(textLookup.GetProperty("valid").GetBoolean());

        var broken = await (await client.PostAsJsonAsync(
            $"/api/tables/{lineId}/formulas/preview",
            new { expression = "({quantity} * 2", sampleSize = 3 }))
            .Content.ReadFromJsonAsync<JsonElement>();

        Assert.False(broken.GetProperty("valid").GetBoolean());
        Assert.Contains("subtotal", broken.GetProperty("columns").EnumerateArray().Select(item => item.GetString()));
        Assert.Equal(3, broken.GetProperty("samples").GetArrayLength());
        Assert.All(broken.GetProperty("samples").EnumerateArray(), sample =>
            Assert.Equal(JsonValueKind.Null, sample.GetProperty("value").ValueKind));
    }

    [Fact]
    public async Task Viewer_cannot_change_a_formula()
    {
        await using var factory = new WorkspaceApiFactory();
        using var alice = factory.CreateClient();
        using var viewer = factory.CreateClient();
        alice.DefaultRequestHeaders.Add("X-Test-User", "alice");
        viewer.DefaultRequestHeaders.Add("X-Test-User", "viewer-erin");
        await FirstWorkspaceIdAsync(viewer);
        var created = await alice.PostAsJsonAsync("/api/tables", new
        {
            name = "權限公式",
            fields = new object[]
            {
                new { fieldKey = "qty", label = "數量", type = "number", required = false, numberMode = "decimal" },
                new { fieldKey = "total", label = "小計", type = "formula", expression = "{qty} * 2" },
            },
        });
        var table = await created.Content.ReadFromJsonAsync<JsonElement>();
        var fieldId = table.GetProperty("fields")[1].GetProperty("id").GetGuid();
        var workspaceId = await FirstWorkspaceIdAsync(alice);
        var invite = await alice.PostAsJsonAsync($"/api/workspaces/{workspaceId}/invitations", new { role = "viewer" });
        var token = (await invite.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
        await viewer.PostAsJsonAsync("/api/invitations/accept", new { token });
        viewer.DefaultRequestHeaders.Add("X-Workspace-Id", workspaceId.ToString());

        var response = await viewer.PutAsJsonAsync(
            $"/api/tables/{table.GetProperty("id").GetGuid()}/fields/{fieldId}/formula",
            new { expression = "{qty} * 3", expectedVersion = table.GetProperty("version").GetInt32() });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Form_layout_enforces_workspace_permissions_validation_and_version()
    {
        await using var factory = new WorkspaceApiFactory();
        using var admin = factory.CreateClient();
        using var outsider = factory.CreateClient();
        admin.DefaultRequestHeaders.Add("X-Test-User", "layout-admin");
        outsider.DefaultRequestHeaders.Add("X-Test-User", "layout-outsider");
        var id = await CreateQuantityTableAsync(admin);
        var table = await admin.GetFromJsonAsync<JsonElement>($"/api/tables/{id}");
        var version = table.GetProperty("version").GetInt32();
        var fieldId = table.GetProperty("fields")[0].GetProperty("id").GetGuid();
        var path = $"/api/tables/{id}/form-layout";
        var payload = new { expectedVersion = version, items = new[] { new { fieldId, width = 2 } } };
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.PutAsJsonAsync(path, payload)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(path,
            new { expectedVersion = version, items = new[] { new { fieldId, width = 8 } } })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync(path, payload)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(path, payload)).StatusCode);
        var saved = await admin.GetFromJsonAsync<JsonElement>($"/api/tables/{id}");
        Assert.Equal(2, saved.GetProperty("formLayout")[0].GetProperty("width").GetInt32());
        var workspaceId = await FirstWorkspaceIdAsync(admin);
        foreach (var role in new[] { "viewer", "editor" })
        {
            using var member = factory.CreateClient();
            member.DefaultRequestHeaders.Add("X-Test-User", $"layout-{role}");
            await FirstWorkspaceIdAsync(member);
            var invite = await admin.PostAsJsonAsync($"/api/workspaces/{workspaceId}/invitations", new { role });
            var token = (await invite.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
            await member.PostAsJsonAsync("/api/invitations/accept", new { token });
            member.DefaultRequestHeaders.Add("X-Workspace-Id", workspaceId.ToString());
            Assert.Equal(HttpStatusCode.OK, (await member.GetAsync($"/api/tables/{id}")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await member.PutAsJsonAsync(path, payload)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsJsonAsync($"/api/tables/{id}/automations", new { name="Denied", enabled=true })).StatusCode);
            if (role == "viewer")
            {
                Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsJsonAsync($"/api/tables/{id}/records/{Guid.NewGuid()}/approval", new { action = "submit", expectedVersion = 1 })).StatusCode);
                Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsJsonAsync($"/api/tables/{id}/views", new { name = "Forbidden", definition = new { } })).StatusCode);
                Assert.Equal(HttpStatusCode.BadRequest, (await member.PostAsJsonAsync($"/api/tables/{id}/records/query", new { definition = new { }, page = 0 })).StatusCode);
            }
            if (role == "editor")
            {
                Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsJsonAsync($"/api/tables/{id}/records/{Guid.NewGuid()}/approval", new { action = "approve", expectedVersion = 1 })).StatusCode);
                Assert.Equal(HttpStatusCode.Forbidden, (await member.PostAsJsonAsync($"/api/tables/{id}/records/{Guid.NewGuid()}/approval", new { action = "reopen", expectedVersion = 1 })).StatusCode);
                // 開關簽核是結構設定，只有管理者可以。
                var current = (await admin.GetFromJsonAsync<JsonElement>($"/api/tables/{id}")).GetProperty("version").GetInt32();
                Assert.Equal(HttpStatusCode.Forbidden, (await member.PatchAsJsonAsync($"/api/tables/{id}", new { expectedVersion = current, approvalEnabled = true })).StatusCode);
            }
        }
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.PostAsJsonAsync($"/api/tables/{id}/records/query", new { definition = new { } })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"/api/tables/{id}/views")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"/api/tables/{id}/automations")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"/api/tables/{id}/automations/logs")).StatusCode);

        // 簽核開關：預設關閉，送審回 409 approval_disabled；管理者打開後設定隨資料表讀出（開啟後送審見 ApprovalSettingTests）。
        var record = await (await admin.PostAsJsonAsync($"/api/tables/{id}/records", new { data = new { name = "簽核", qty = 1 } })).Content.ReadFromJsonAsync<JsonElement>();
        var recordId = record.GetProperty("id").GetGuid();
        Assert.False((await admin.GetFromJsonAsync<JsonElement>($"/api/tables/{id}")).GetProperty("approvalEnabled").GetBoolean());
        var blocked = await admin.PostAsJsonAsync($"/api/tables/{id}/records/{recordId}/approval", new { action = "submit", expectedVersion = record.GetProperty("version").GetInt32() });
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        Assert.Equal("approval_disabled", (await blocked.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        var tableVersion = (await admin.GetFromJsonAsync<JsonElement>($"/api/tables/{id}")).GetProperty("version").GetInt32();
        var enabled = await admin.PatchAsJsonAsync($"/api/tables/{id}", new { expectedVersion = tableVersion, approvalEnabled = true });
        Assert.Equal(HttpStatusCode.OK, enabled.StatusCode);
        Assert.True((await enabled.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("approvalEnabled").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PatchAsJsonAsync($"/api/tables/{id}", new { expectedVersion = tableVersion, approvalEnabled = false })).StatusCode);
        Assert.True((await admin.GetFromJsonAsync<JsonElement>($"/api/tables/{id}")).GetProperty("approvalEnabled").GetBoolean());

        // 刪除前檢查：可以刪回 204、不會真的刪；跨工作區 404。
        Assert.Equal(HttpStatusCode.NoContent, (await admin.GetAsync($"/api/tables/{id}/records/{recordId}/delete-check")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/tables/{id}/records/{recordId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"/api/tables/{id}/records/{recordId}/delete-check")).StatusCode);
    }

    private static async Task<Guid> CreateQuantityTableAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/api/tables", new
        {
            name = "批次表",
            fields = new object[]
            {
                new { fieldKey = "name", label = "名稱", type = "text", required = true },
                new { fieldKey = "qty", label = "數量", type = "number", required = false, numberMode = "integer" },
            },
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static async Task<int> RecordCountAsync(HttpClient client, Guid tableId) =>
        (await client.GetFromJsonAsync<JsonElement>($"/api/tables/{tableId}/records"))
            .GetProperty("totalCount").GetInt32();

    private sealed class ApiFactory : TableMintWebApplicationFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("Authgear:Enabled", "false");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<ITableRepository>();
                services.RemoveAll<IRecordRepository>();
                services.RemoveAll<ITenantContext>();
                services.RemoveAll<IClock>();
                services.AddSingleton<ITableRepository, InMemoryTableRepository>();
                services.AddSingleton<IRecordRepository, InMemoryRecordRepository>();
                services.RemoveAll<IAutomationStore>();
                services.AddSingleton<IAutomationStore, InMemoryAutomationStore>();
                services.RemoveAll<IViewRepository>();
                services.AddSingleton<IViewRepository, InMemoryViewRepository>();
                services.RemoveAll<TableMint.Application.Dashboards.IDashboardRepository>();
                services.AddSingleton<TableMint.Application.Dashboards.IDashboardRepository, InMemoryDashboardRepository>();
                services.RemoveAll<TableMint.Application.JobRoles.IJobRoleRepository>();
                services.AddSingleton<TableMint.Application.JobRoles.IJobRoleRepository, InMemoryJobRoleRepository>();
                services.RemoveAll<TableMint.Application.Imports.ITransferReceiptStore>();
                services.AddSingleton<TableMint.Application.Imports.ITransferReceiptStore, InMemoryTransferReceiptStore>();
                services.RemoveAll<IUnitOfWork>();
                services.AddSingleton<IUnitOfWork>(ImmediateUnitOfWork.Instance);
                services.AddSingleton<ITenantContext>(
                    new FixedTenantContext(Guid.Parse(
                        "11111111-1111-1111-1111-111111111111")));
                services.AddSingleton<IClock>(
                    new FixedClock(new DateTimeOffset(
                        2026,
                        9,
                        17,
                        5,
                        0,
                        0,
                        TimeSpan.Zero)));
                services.RemoveAll<IFieldPresetRepository>();
                services.AddSingleton<IFieldPresetRepository, InMemoryFieldPresetRepository>();
                services.RemoveAll<IWorkspaceProvisioner>();
                services.AddSingleton<IWorkspaceProvisioner>(
                    new FixedAdminWorkspaceProvisioner(Guid.Parse("11111111-1111-1111-1111-111111111111")));
            });
        }
    }

    private sealed class WorkspaceApiFactory : TableMintWebApplicationFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("Authgear:Enabled", "true");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<ITableRepository>();
                services.RemoveAll<IRecordRepository>();
                services.RemoveAll<IWorkspaceProvisioner>();
                services.RemoveAll<IClock>();
                services.AddSingleton<ITableRepository, InMemoryTableRepository>();
                services.AddSingleton<IRecordRepository, InMemoryRecordRepository>();
                services.RemoveAll<IAutomationStore>();
                services.AddSingleton<IAutomationStore, InMemoryAutomationStore>();
                services.RemoveAll<IViewRepository>();
                services.AddSingleton<IViewRepository, InMemoryViewRepository>();
                services.RemoveAll<TableMint.Application.History.IRecordHistoryStore>();
                services.AddSingleton<TableMint.Application.History.IRecordHistoryStore, InMemoryRecordHistoryStore>();
                services.RemoveAll<TableMint.Application.Dashboards.IDashboardRepository>();
                services.AddSingleton<TableMint.Application.Dashboards.IDashboardRepository, InMemoryDashboardRepository>();
                services.RemoveAll<TableMint.Application.JobRoles.IJobRoleRepository>();
                services.AddSingleton<TableMint.Application.JobRoles.IJobRoleRepository, InMemoryJobRoleRepository>();
                services.RemoveAll<IReportRepository>();
                services.AddSingleton<IReportRepository, FixedReportRepository>();
                services.RemoveAll<TableMint.Application.Imports.ITransferReceiptStore>();
                services.AddSingleton<TableMint.Application.Imports.ITransferReceiptStore, InMemoryTransferReceiptStore>();
                services.RemoveAll<TableMint.Application.Inbox.IInboxRepository>();
                services.AddSingleton<TableMint.Application.Inbox.IInboxRepository, InMemoryInboxRepository>();
                services.RemoveAll<IUnitOfWork>();
                services.AddSingleton<IUnitOfWork>(ImmediateUnitOfWork.Instance);
                services.RemoveAll<IWorkspaceMembership>();
                services.AddSingleton<InMemoryWorkspaceProvisioner>();
                services.AddSingleton<IWorkspaceProvisioner>(provider =>
                    provider.GetRequiredService<InMemoryWorkspaceProvisioner>());
                services.AddSingleton<IWorkspaceMembership>(provider =>
                    provider.GetRequiredService<InMemoryWorkspaceProvisioner>());
                services.AddSingleton<IClock>(
                    new FixedClock(new DateTimeOffset(
                        2026,
                        9,
                        25,
                        5,
                        0,
                        0,
                        TimeSpan.Zero)));
                services.RemoveAll<IFieldPresetRepository>();
                services.AddSingleton<IFieldPresetRepository, InMemoryFieldPresetRepository>();
            });
        }
    }

    private sealed class InMemoryWorkspaceProvisioner : IWorkspaceProvisioner, IWorkspaceMembership
    {
        private readonly Dictionary<string, List<WorkspaceAccess>> workspaces = [];
        private readonly Dictionary<string, (Guid WorkspaceId, string Role, bool Used, Guid Id, string? Note, IReadOnlyList<Guid> JobRoleIds)> invitations = [];
        private readonly Dictionary<string, string?> displayNames = [];

        public Task<IReadOnlyList<WorkspaceMember>> ListMembersAsync(
            Guid workspaceId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<WorkspaceMember>>(
                workspaces
                    .SelectMany(pair => pair.Value
                        .Where(access => access.WorkspaceId == workspaceId)
                        .Select(access => new WorkspaceMember(
                            pair.Key,
                            DisplayNameOf(pair.Key, access.WorkspaceId),
                            access.Role,
                            default)))
                    .ToArray());

        public Task<IReadOnlyList<PendingInvitation>> ListInvitationsAsync(Guid workspaceId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PendingInvitation>>(invitations.Values.Where(item => item.WorkspaceId == workspaceId && !item.Used)
                .Select(item => new PendingInvitation(item.Id, item.Role, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(7), item.Note, item.JobRoleIds)).ToArray());

        public Task RevokeInvitationAsync(Guid workspaceId, Guid invitationId, CancellationToken cancellationToken)
        {
            var token = invitations.SingleOrDefault(pair => pair.Value.Id == invitationId && pair.Value.WorkspaceId == workspaceId && !pair.Value.Used).Key
                ?? throw new NotFoundException("invitation_not_found", "Invitation was not found.");
            invitations.Remove(token);
            return Task.CompletedTask;
        }

        public Task<WorkspaceInvitation> CreateInvitationAsync(
            Guid workspaceId,
            string role,
            string createdByUserId,
            CancellationToken cancellationToken,
            string? note = null,
            IReadOnlyList<Guid>? jobRoleIds = null)
        {
            var token = Guid.NewGuid().ToString("N");
            var id = Guid.NewGuid();
            invitations.Add(token, (workspaceId, role, false, id, note, jobRoleIds ?? []));
            return Task.FromResult(new WorkspaceInvitation(
                id, workspaceId, role, DateTimeOffset.UtcNow.AddDays(7), token, note, jobRoleIds ?? []));
        }

        public Task<WorkspaceAccess> AcceptInvitationAsync(
            string token,
            string userId,
            string? displayName,
            CancellationToken cancellationToken)
        {
            if (!invitations.TryGetValue(token, out var invitation) || invitation.Used)
            {
                throw new NotFoundException("invitation_not_found", "Invitation not found.");
            }

            invitations[token] = invitation with { Used = true };
            var name = workspaces.Values
                .SelectMany(items => items)
                .First(access => access.WorkspaceId == invitation.WorkspaceId)
                .WorkspaceName;
            var access = new WorkspaceAccess(invitation.WorkspaceId, name, invitation.Role);
            // 與 PostgreSQL 相同：還沒登入過的人（例如驗證環境的示範身分）也能直接接受邀請。
            if (!workspaces.TryGetValue(userId, out var memberships)) workspaces[userId] = memberships = [];
            memberships.Add(access);
            RememberDisplayName(userId, invitation.WorkspaceId, displayName);
            return Task.FromResult(access);
        }

        public Task<WorkspaceMember> UpdateRoleAsync(
            Guid workspaceId,
            string userId,
            string role,
            CancellationToken cancellationToken)
        {
            var memberships = workspaces[userId];
            var index = memberships.FindIndex(access => access.WorkspaceId == workspaceId);
            EnsureAnotherAdminRemains(workspaceId, userId, memberships[index], role);
            memberships[index] = memberships[index] with { Role = role };
            return Task.FromResult(new WorkspaceMember(userId, null, role, default));
        }

        public Task RemoveMemberAsync(
            Guid workspaceId,
            string userId,
            CancellationToken cancellationToken)
        {
            var memberships = workspaces[userId];
            var access = memberships.Single(item => item.WorkspaceId == workspaceId);
            EnsureAnotherAdminRemains(workspaceId, userId, access, newRole: null);
            memberships.Remove(access);
            return Task.CompletedTask;
        }

        public Task<WorkspaceMember> FillDisplayNameIfEmptyAsync(
            Guid workspaceId,
            string userId,
            string? displayName,
            CancellationToken cancellationToken)
        {
            if (!workspaces.TryGetValue(userId, out var memberships) ||
                memberships.All(access => access.WorkspaceId != workspaceId))
            {
                throw new NotFoundException("member_not_found", "The user is not a member of this Workspace.");
            }

            var key = MemberKey(userId, workspaceId);
            displayNames.TryGetValue(key, out var current);
            var normalized = NormalizeDisplayName(displayName);
            if (string.IsNullOrWhiteSpace(current) && normalized is not null)
            {
                displayNames[key] = normalized;
            }

            var role = memberships.Single(access => access.WorkspaceId == workspaceId).Role;
            return Task.FromResult(new WorkspaceMember(
                userId,
                DisplayNameOf(userId, workspaceId),
                role,
                default));
        }

        private void RememberDisplayName(string userId, Guid workspaceId, string? displayName)
        {
            var key = MemberKey(userId, workspaceId);
            if (!displayNames.ContainsKey(key))
            {
                displayNames[key] = NormalizeDisplayName(displayName);
            }
        }

        private string? DisplayNameOf(string userId, Guid workspaceId) =>
            displayNames.TryGetValue(MemberKey(userId, workspaceId), out var name) ? name : null;

        private static string MemberKey(string userId, Guid workspaceId) => $"{userId}\n{workspaceId}";

        private static string? NormalizeDisplayName(string? displayName)
        {
            if (string.IsNullOrWhiteSpace(displayName))
            {
                return null;
            }

            var trimmed = displayName.Trim();
            return trimmed.Length > 200 ? trimmed[..200] : trimmed;
        }

        private void EnsureAnotherAdminRemains(
            Guid workspaceId,
            string userId,
            WorkspaceAccess current,
            string? newRole)
        {
            var otherAdmins = workspaces
                .Where(pair => pair.Key != userId)
                .SelectMany(pair => pair.Value)
                .Count(access => access.WorkspaceId == workspaceId && access.Role == "admin");
            if (current.Role == "admin" && newRole != "admin" && otherAdmins == 0)
            {
                throw new ConflictException("last_admin", "A Workspace must keep at least one admin.");
            }
        }

        public Task<WorkspaceAccess> EnsurePersonalWorkspaceAsync(
            string userId,
            string? displayName,
            CancellationToken cancellationToken)
        {
            if (!workspaces.TryGetValue(userId, out var memberships))
            {
                memberships =
                [
                    new WorkspaceAccess(
                        Guid.NewGuid(),
                        $"{displayName ?? userId}的工作區",
                        userId.StartsWith("viewer", StringComparison.Ordinal)
                            ? "viewer"
                            : "admin"),
                ];
                workspaces.Add(userId, memberships);
                RememberDisplayName(userId, memberships[0].WorkspaceId, displayName);
            }

            return Task.FromResult(memberships[0]);
        }

        public Task<IReadOnlyList<WorkspaceAccess>> ListAsync(
            string userId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<WorkspaceAccess>>(
                workspaces.TryGetValue(userId, out var memberships)
                    ? memberships
                    : []);

        public Task<WorkspaceAccess?> GetAccessAsync(
            string userId,
            Guid workspaceId,
            CancellationToken cancellationToken) =>
            Task.FromResult(
                workspaces.TryGetValue(userId, out var memberships)
                    ? memberships.SingleOrDefault(item => item.WorkspaceId == workspaceId)
                    : null);

        public Task<WorkspaceAccess> CreateAsync(
            string userId,
            string name,
            CancellationToken cancellationToken)
        {
            if (!workspaces.TryGetValue(userId, out var memberships))
            {
                memberships = [];
                workspaces.Add(userId, memberships);
            }

            var access = new WorkspaceAccess(Guid.NewGuid(), name.Trim(), "admin");
            memberships.Add(access);
            return Task.FromResult(access);
        }

        // 刪除、還原與永久刪除的權限與資料清除在 Infrastructure 的 WorkspaceDeletionTests 對 PostgreSQL 驗證；
        // 這個記憶體替身只服務其他 API 測試，被呼叫到就代表測試寫錯地方。
        public Task DeleteAsync(string userId, Guid workspaceId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("Workspace deletion is covered by WorkspaceDeletionTests.");

        public Task<IReadOnlyList<DeletedWorkspace>> ListDeletedAsync(string userId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DeletedWorkspace>>([]);

        public Task<WorkspaceAccess> RestoreAsync(string userId, Guid workspaceId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("Workspace restore is covered by WorkspaceDeletionTests.");

        public Task PurgeAsync(string userId, Guid workspaceId, string confirmName, CancellationToken cancellationToken) =>
            throw new NotSupportedException("Workspace purge is covered by WorkspaceDeletionTests.");
    }

    private sealed class InMemoryTableRepository : ITableRepository
    {
        private readonly Dictionary<(Guid TenantId, Guid TableId), Table> _tables = [];

        public Task AddAsync(Table table, CancellationToken cancellationToken)
        {
            _tables.Add((table.TenantId, table.Id), table);
            return Task.CompletedTask;
        }

        public Task<Table?> GetAsync(
            Guid tenantId,
            Guid tableId,
            CancellationToken cancellationToken)
        {
            _tables.TryGetValue((tenantId, tableId), out var table);
            return Task.FromResult(table);
        }

        public Task<IReadOnlyList<Table>> ListAsync(
            Guid tenantId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Table>>(
                _tables.Values
                    .Where(table => table.TenantId == tenantId && table.DeletedAt is null)
                    .OrderBy(table => table.Name)
                    .ToArray());

        public Task UpdateAsync(Table table, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }

    private sealed class FixedTenantContext(Guid tenantId) : ITenantContext
    {
        public Guid TenantId { get; } = tenantId;
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; } = utcNow;
    }

    private sealed class InMemoryRecordRepository : IRecordRepository
    {
        private readonly Dictionary<(Guid TenantId, Guid RecordId), DomainRecord> _records = [];

        public Task AddAsync(DomainRecord record, CancellationToken cancellationToken)
        {
            _records.Add((record.TenantId, record.Id), record);
            return Task.CompletedTask;
        }

        public Task<DomainRecord?> GetAsync(
            Guid tenantId,
            Guid tableId,
            Guid recordId,
            CancellationToken cancellationToken)
        {
            _records.TryGetValue((tenantId, recordId), out var record);
            return Task.FromResult(record?.TableId == tableId ? record : null);
        }

        public Task<RecordPage> QueryAsync(
            Guid tenantId,
            Guid tableId,
            RecordQuery query,
            CancellationToken cancellationToken)
        {
            IEnumerable<DomainRecord> matching = _records.Values
                .Where(record =>
                    record.TenantId == tenantId &&
                    record.TableId == tableId &&
                    record.DeletedAt is null);
            if (query.FilterFieldKey is not null && query.FilterValue is not null)
            {
                matching = matching.Where(record =>
                    record.Data.TryGetProperty(query.FilterFieldKey, out var value) &&
                    JsonElement.DeepEquals(value, query.FilterValue.Value));
            }
            if (query.Ids is { Count: > 0 } ids)
            {
                matching = matching.Where(record => ids.Contains(record.Id));
            }
            if (query.SearchFieldKey is not null && query.SearchText is not null)
            {
                matching = matching.Where(record =>
                    record.Data.TryGetProperty(query.SearchFieldKey, out var value) &&
                    value.ValueKind is JsonValueKind.String &&
                    value.GetString()!.Contains(query.SearchText, StringComparison.OrdinalIgnoreCase));
            }
            matching = (query.SortBy, query.SortDirection) switch
            {
                (RecordSortBy.CreatedAt, SortDirection.Ascending) => matching.OrderBy(x => x.CreatedAt),
                (RecordSortBy.UpdatedAt, SortDirection.Ascending) => matching.OrderBy(x => x.UpdatedAt),
                (RecordSortBy.UpdatedAt, SortDirection.Descending) => matching.OrderByDescending(x => x.UpdatedAt),
                _ => matching.OrderByDescending(x => x.CreatedAt),
            };
            var matched = matching.ToArray();
            return Task.FromResult(new RecordPage(
                matched.Skip((query.Page - 1) * query.PageSize)
                    .Take(query.PageSize)
                    .ToArray(),
                matched.Length));
        }

        public Task UpdateAsync(
            DomainRecord record,
            CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }

    private sealed class InMemoryFieldPresetRepository : IFieldPresetRepository
    {
        private readonly List<(Guid WorkspaceId, FieldPreset Preset)> items = [];

        public Task<IReadOnlyList<FieldPreset>> ListAsync(
            Guid workspaceId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<FieldPreset>>(
                items.Where(item => item.WorkspaceId == workspaceId)
                    .Select(item => item.Preset)
                    .ToArray());

        public Task AddAsync(
            Guid workspaceId,
            FieldPreset preset,
            CancellationToken cancellationToken)
        {
            items.Add((workspaceId, preset));
            return Task.CompletedTask;
        }

        public Task<bool> DeleteAsync(
            Guid workspaceId,
            Guid presetId,
            CancellationToken cancellationToken)
        {
            var index = items.FindIndex(item =>
                item.WorkspaceId == workspaceId && item.Preset.Id == presetId);
            if (index < 0)
            {
                return Task.FromResult(false);
            }

            items.RemoveAt(index);
            return Task.FromResult(true);
        }
    }
}
