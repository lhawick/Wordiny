using System.Net;
using System.Text;
using System.Text.Json;
using Wordiny.Api.Services;

namespace Wordiny.Api.Tests;

public class OxilorResponseTests
{
    [Theory]
    [InlineData("", "Минск")]
    [InlineData(",\"parentRegions\":[]", "Минск")]
    [InlineData(",\"parentRegions\":null", "Минск")]
    [InlineData(",\"parentRegions\":[null,{\"name\":null},{\"name\":\"\"},{\"name\":\"минск\"},{\"name\":\"Беларусь\"}]", "Минск, Беларусь")]
    [InlineData(",\"parentRegions\":[{\"name\":\"Беларусь\"},{\"name\":\"Европа\"}]", "Минск, Беларусь, Европа")]
    public async Task Missing_or_incomplete_parents_preserve_available_location(string parents, string expected)
    {
        var service = Create("[{\"name\":\"Минск\",\"type\":\"city\",\"timezone\":\"Europe/Minsk\"" + parents + "}]");

        var cities = await service.FindCitiesByNameAsync(" Минск ");

        Assert.Equal(new CityData(expected, "Europe/Minsk"), Assert.Single(cities));
    }

    [Fact]
    public async Task Malformed_entries_do_not_hide_valid_candidates()
    {
        var service = Create("""
            [null, {"name":null,"type":"city"}, {"name":"Минск","type":null},
             {"name":"Минск","type":"city","timezone":null},
             {"name":"Минск","type":"city","timezone":"Unknown/Timezone"},
             {"name":"Минск","type":"city","timezone":"Europe/Minsk"}]
            """);

        Assert.Single(await service.FindCitiesByNameAsync("Минск"));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("not json")]
    public async Task Invalid_response_is_an_error_not_an_empty_search(string json)
    {
        await Assert.ThrowsAsync<JsonException>(() => Create(json).FindCitiesByNameAsync("Минск"));
    }

    private static OxilorApiService Create(string json) => new(new HttpClient(new ResponseHandler(json))
        { BaseAddress = new Uri("https://example.com/") });

    private sealed class ResponseHandler(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
    }
}
