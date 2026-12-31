using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace UniNet.Application.Services;

public interface IMeetingProviderClient
{
    Task<bool> IsJitsiAvailableAsync(Uri room, CancellationToken ct);
    Task<(string Id, string Url)> CreateGoogleRoomAsync(CancellationToken ct);
}

public sealed class MeetingProviderClient(HttpClient http, IConfiguration config) : IMeetingProviderClient
{
    public async Task<bool> IsJitsiAvailableAsync(Uri room, CancellationToken ct)
    {
        try
        {
            using var response = await http.GetAsync(room, HttpCompletionOption.ResponseHeadersRead, ct);
            return response.IsSuccessStatusCode || (int)response.StatusCode is >= 300 and < 400;
        }
        catch (HttpRequestException) { return false; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return false; }
    }

    public async Task<(string Id, string Url)> CreateGoogleRoomAsync(CancellationToken ct)
    {
        try
        {
            using var tokenResponse = await http.PostAsync("https://oauth2.googleapis.com/token", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = config["GoogleMeet:ClientId"]!,
                ["client_secret"] = config["GoogleMeet:ClientSecret"]!,
                ["refresh_token"] = config["GoogleMeet:RefreshToken"]!,
                ["grant_type"] = "refresh_token"
            }), ct);
            if (!tokenResponse.IsSuccessStatusCode) throw Unavailable();
            using var token = await JsonDocument.ParseAsync(await tokenResponse.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            var accessToken = token.RootElement.GetProperty("access_token").GetString();
            if (string.IsNullOrWhiteSpace(accessToken)) throw Unavailable();
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://meet.googleapis.com/v2/spaces");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            // Do not make rooms public by default; organizer must verify access/host settings.
            request.Content = config["GoogleMeet:AccessType"] == "OPEN"
                ? JsonContent.Create(new { config = new { accessType = "OPEN" } })
                : JsonContent.Create(new { });
            using var result = await http.SendAsync(request, ct);
            if (!result.IsSuccessStatusCode) throw Unavailable();
            using var room = await JsonDocument.ParseAsync(await result.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            var id = room.RootElement.GetProperty("name").GetString();
            var url = room.RootElement.GetProperty("meetingUri").GetString();
            if (id is null || !id.StartsWith("spaces/", StringComparison.Ordinal) || id.Length > 200 ||
                url is null || url.Length > 500 || !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                uri.Scheme != "https" || uri.Host != "meet.google.com" || uri.UserInfo.Length != 0 || !uri.IsDefaultPort)
                throw Unavailable();
            return (id, url);
        }
        catch (HttpRequestException) { throw Unavailable(); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw Unavailable(); }
        catch (JsonException) { throw Unavailable(); }
        catch (KeyNotFoundException) { throw Unavailable(); }
        catch (InvalidOperationException) { throw Unavailable(); }
    }

    private static MeetingException Unavailable() => new("GOOGLE_MEET_UNAVAILABLE", "Không thể tạo phòng Google Meet. Vui lòng thử lại hoặc sử dụng Jitsi.", 503);
}
