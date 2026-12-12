using System.Net;
using System.Text.Json;

namespace GitHubAccelerator.Core.Dns;

public static class DohJsonParser
{
    public static IReadOnlyList<IPAddress> Parse(string json, string expectedHost)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (!root.TryGetProperty("Status", out var status) || status.ValueKind != JsonValueKind.Number || status.GetInt32() != 0)
            {
                return Array.Empty<IPAddress>();
            }

            if (!root.TryGetProperty("Answer", out var answers) || answers.ValueKind != JsonValueKind.Array)
            {
                return Array.Empty<IPAddress>();
            }

            var result = new List<IPAddress>();
            foreach (var answer in answers.EnumerateArray())
            {
                if (!answer.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.Number)
                {
                    continue;
                }

                var typeNumber = type.GetInt32();
                if (typeNumber is not (1 or 28))
                {
                    continue;
                }

                if (!answer.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                if (IPAddress.TryParse(data.GetString(), out var ip))
                {
                    result.Add(ip);
                }
            }

            return result;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            return Array.Empty<IPAddress>();
        }
    }
}
