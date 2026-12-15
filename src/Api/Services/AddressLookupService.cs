using System.Globalization;
using System.Text.Json;

namespace Api.Services;

/// <summary>Turns a latitude/longitude into a readable address. Empty when none can be found.</summary>
public sealed class AddressLookupService
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _configuration;

    public AddressLookupService(IHttpClientFactory httpClientFactory, IConfiguration configuration)
    {
        _httpClientFactory = httpClientFactory;
        _configuration = configuration;
    }

    public async Task<string> FindAsync(string? latitudeValue, string? longitudeValue, CancellationToken cancellationToken)
    {
        if (!double.TryParse(latitudeValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var latitude) ||
            !double.TryParse(longitudeValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var longitude) ||
            latitude is < -90 or > 90 || longitude is < -180 or > 180)
        {
            return string.Empty;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var client = _httpClientFactory.CreateClient();

        try
        {
            var apiKey = _configuration["ThirdParty:GoogleMaps:ApiKey"];
            if (string.IsNullOrWhiteSpace(apiKey)) apiKey = Environment.GetEnvironmentVariable("GOOGLE_MAPS_API_KEY");
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                var googleUrl = $"https://maps.googleapis.com/maps/api/geocode/json?latlng={latitude.ToString(CultureInfo.InvariantCulture)},{longitude.ToString(CultureInfo.InvariantCulture)}&key={Uri.EscapeDataString(apiKey)}";
                using var googleResponse = await client.GetAsync(googleUrl, timeout.Token);
                if (googleResponse.IsSuccessStatusCode)
                {
                    using var document = JsonDocument.Parse(await googleResponse.Content.ReadAsStreamAsync(timeout.Token));
                    if (document.RootElement.TryGetProperty("results", out var results) &&
                        results.ValueKind == JsonValueKind.Array && results.GetArrayLength() > 0 &&
                        results[0].TryGetProperty("formatted_address", out var formattedAddress))
                    {
                        var address = formattedAddress.GetString();
                        if (!string.IsNullOrWhiteSpace(address)) return address.Trim();
                    }
                }
            }

            // Key-free fallback keeps check-in and punch-in compatible with the already-published app.
            var nominatimUrl = $"https://nominatim.openstreetmap.org/reverse?format=jsonv2&lat={latitude.ToString(CultureInfo.InvariantCulture)}&lon={longitude.ToString(CultureInfo.InvariantCulture)}&zoom=18&addressdetails=1";
            using var request = new HttpRequestMessage(HttpMethod.Get, nominatimUrl);
            request.Headers.UserAgent.ParseAdd("FieldKonnect/1.0 (support@ksbindia.co.in)");
            using var response = await client.SendAsync(request, timeout.Token);
            if (!response.IsSuccessStatusCode) return string.Empty;
            using var fallbackDocument = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(timeout.Token));
            return fallbackDocument.RootElement.TryGetProperty("display_name", out var displayName)
                ? displayName.GetString()?.Trim() ?? string.Empty
                : string.Empty;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return string.Empty;
        }
        catch (HttpRequestException)
        {
            return string.Empty;
        }
        catch (JsonException)
        {
            return string.Empty;
        }
    }
}
