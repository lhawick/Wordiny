using System.Text.Json;
using System.Web;

namespace Wordiny.Api.Services;

internal record CityData(string Name, string TimeZone);

internal interface IOxilorApiService
{
    Task<CityData[]> FindCitiesByNameAsync(string cityName, CancellationToken token = default);
}

internal class OxilorApiService : IOxilorApiService
{
    private readonly HttpClient _httpClient;

    private static JsonSerializerOptions _jsonSerializerOptions = new JsonSerializerOptions
    {
        PropertyNameCaseInsensitive = true
    };

    public OxilorApiService(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<CityData[]> FindCitiesByNameAsync(string cityName, CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cityName, nameof(cityName));

        var trimmedCityName = cityName.Trim();

        var query = HttpUtility.ParseQueryString(string.Empty);
        query["searchTerm"] = trimmedCityName;
        query["type"] = "city";

        using var request = new HttpRequestMessage(HttpMethod.Get, $"search-regions?{query}");
        using var response = await _httpClient.SendAsync(request, token);

        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"Error fetching city data from Oxilor API. Status code: {response.StatusCode}",
                null,
                response.StatusCode);
        }

        await using var responseStream = await response.Content.ReadAsStreamAsync(token);

        var regionsData = JsonSerializer.Deserialize<Region?[]>(responseStream, _jsonSerializerOptions);

        if (regionsData is null)
        {
            throw new JsonException("Expected an array of regions from Oxilor API");
        }

        return regionsData
            .OfType<Region>()
            .Where(x => string.Equals(x.Type, "city", StringComparison.OrdinalIgnoreCase))
            // Только точные соответствия по названию города
            .Where(x => string.Equals(x.Name, trimmedCityName, StringComparison.OrdinalIgnoreCase))
            .Where(x => !string.IsNullOrWhiteSpace(x.TimeZone)
                && TimeZoneInfo.TryFindSystemTimeZoneById(x.TimeZone, out _))
            .Select(rd =>
            {
                // Parent entries contain names and IDs, but no reliable continent marker.
                // Preserve available names instead of blindly discarding the last entry.
                var parents = (rd.ParentRegions ?? [])
                    .OfType<ParentRegion>()
                    .Select(r => r.Name)
                    .Where(name => !string.IsNullOrWhiteSpace(name)
                        && !string.Equals(name, rd.Name, StringComparison.OrdinalIgnoreCase));
                var fullCityLocation = string.Join(", ", new[] { rd.Name }.Concat(parents));
                return new CityData(fullCityLocation, rd.TimeZone!);
            })
            .Take(8)
            .ToArray();
    }

    private class Region
    {
        public string? Name { get; set; }
        public string? Type { get; set; }
        public string? TimeZone { get; set; }
        public ParentRegion?[]? ParentRegions { get; set; }
    }

    private class ParentRegion
    {
        public string? Name { get; set; }
    }
}