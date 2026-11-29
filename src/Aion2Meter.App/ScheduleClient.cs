using System.Net;
using System.Net.Http;
using System.Text;

namespace Aion2Meter.App;

/// <summary>Asks the server for the default times of the week (아티쟁 and 나흐마 per game server, read from the update note); nothing about the user is sent.</summary>
internal static class ScheduleClient
{
    /// <summary>The server's JSON, or null (no answer, not configured, refused).</summary>
    public static async Task<string?> FetchAsync()
    {
        if (!DataUploader.Configured) return null;
        try
        {
            using var client = DataUploader.NewClient(TimeSpan.FromSeconds(15));
            using var request = new HttpRequestMessage(HttpMethod.Post, DataUploader.Url("/schedule")) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
            DataUploader.Authorize(request);
            using var response = await client.SendAsync(request);
            if (response.StatusCode == HttpStatusCode.UpgradeRequired) { Log.Write("schedule: this version is no longer accepted (426)"); return null; }
            return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync() : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.IO.IOException)
        {
            return null;   // no connection: tried again at the next round
        }
    }
}
