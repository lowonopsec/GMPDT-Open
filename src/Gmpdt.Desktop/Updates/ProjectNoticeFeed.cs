// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace PaintClone;

internal sealed record ProjectNotice(string Id, string Title, string Message, bool ShowDownloads);

internal sealed class ProjectNoticeFeed
{
    internal const int MaxBytes = 8192;
    internal static readonly Uri Endpoint = new(
        "https://raw.githubusercontent.com/lowonopsec/GMPDT-Open/refs/heads/main/.github/project-notice.json");
    private static readonly HttpClient Http = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    });
    private readonly HttpClient client;

    internal ProjectNoticeFeed(HttpClient? client = null) => this.client = client ?? Http;

    internal async Task<ProjectNotice?> CheckAsync(Version version, string? commit, string platform, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        using var response = await client.GetAsync(Endpoint, HttpCompletionOption.ResponseHeadersRead, deadline.Token)
            .ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > MaxBytes) throw new InvalidDataException("Notice feed too large.");
        using var stream = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
        byte[] buffer = new byte[MaxBytes + 1];
        int length = await stream.ReadAtLeastAsync(buffer, buffer.Length, false,
            deadline.Token).ConfigureAwait(false);
        if (length > MaxBytes) throw new InvalidDataException("Notice feed too large.");
        return Parse(buffer.AsMemory(0, length), version, commit, platform, DateTimeOffset.UtcNow);
    }

    internal static ProjectNotice? Parse(ReadOnlyMemory<byte> json, Version version, string? commit, string platform,
        DateTimeOffset now)
    {
        if (json.Length > MaxBytes) throw new InvalidDataException("Notice feed too large.");
        using var parsed = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 6 });
        var root = parsed.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("schema", out var schema) || schema.ValueKind != JsonValueKind.Number ||
            !schema.TryGetInt32(out int n) || n != 1)
            return null;
        if (!root.TryGetProperty("notice", out var item) || item.ValueKind != JsonValueKind.Object ||
            item.EnumerateObject().Select(p => p.Name).Distinct(StringComparer.Ordinal).Count() != item.EnumerateObject().Count())
            return null;

        string? id = Value(item, "id", 64), title = Value(item, "title", 96),
            message = Value(item, "message", 700);
        if (!ValidId(id) || title is null || message is null ||
            !TryTimestamp(Value(item, "startsUtc", 20), out var starts) ||
            !TryTimestamp(Value(item, "expiresUtc", 20), out var expires) ||
            starts > now || now >= expires || expires <= starts || expires - starts > TimeSpan.FromDays(90))
            return null;
        if (item.TryGetProperty("platform", out _) && Value(item, "platform", 10) != platform) return null;
        if (item.TryGetProperty("commit", out _) &&
            (Value(item, "commit", 40) is not { } c || !Updater.UpdateFeed.IsLowerHex(c, 40) || c != commit))
            return null;
        if (item.TryGetProperty("minVersion", out _) &&
            (!TryVersion(Value(item, "minVersion", 32), out var min) || version < min))
            return null;
        if (item.TryGetProperty("beforeVersion", out _) &&
            (!TryVersion(Value(item, "beforeVersion", 32), out var max) || version >= max))
            return null;
        bool downloads = item.TryGetProperty("showDownloads", out var action) && action.ValueKind == JsonValueKind.True;
        return new ProjectNotice(id!, title, message, downloads);
    }

    internal static bool ValidId(string? id) => id is { Length: > 0 and <= 64 } &&
        id.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');

    private static string? Value(JsonElement item, string key, int limit) =>
        item.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String &&
        v.GetString() is { } s && !string.IsNullOrWhiteSpace(s) && s.Length <= limit &&
        !s.Any(c => char.IsControl(c) && c != '\n') ? s : null;

    private static bool TryTimestamp(string? text, out DateTimeOffset value) =>
        DateTimeOffset.TryParseExact(text, "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out value);

    private static bool TryVersion(string? text, out Version value)
    {
        value = new Version(0, 0, 0);
        if (!Version.TryParse(text, out var parsed) || parsed.Build < 0 || parsed.Revision != -1) return false;
        value = parsed;
        return true;
    }
}