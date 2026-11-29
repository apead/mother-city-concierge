namespace AGUIShowcase.Web.Services;

public static class AgentTransports
{
    public const string Sse = "sse";
    public const string Protobuf = "protobuf";
}

/// <summary>What actually went over the wire for one run: negotiated media type and body size.</summary>
public sealed class WireStats
{
    private long _bytes;

    public string? MediaType { get; set; }

    public long Bytes => Interlocked.Read(ref _bytes);

    internal void Add(int count) => Interlocked.Add(ref _bytes, count);

    /// <summary>The stats object for the run in flight on this async flow.</summary>
    internal static readonly AsyncLocal<WireStats?> Current = new();
}

/// <summary>
/// Records the negotiated Content-Type and counts response body bytes, so the UI can show the
/// size difference between SSE (JSON text) and protobuf for the same conversation.
/// </summary>
public sealed class WireStatsHandler : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken);

        if (WireStats.Current.Value is { } stats && response.Content is { } original)
        {
            stats.MediaType = original.Headers.ContentType?.MediaType;
            var counted = new StreamContent(new CountingStream(await original.ReadAsStreamAsync(cancellationToken), stats));
            foreach (var header in original.Headers)
            {
                counted.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }

            response.Content = counted;
        }

        return response;
    }

    private sealed class CountingStream(Stream inner, WireStats stats) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = inner.Read(buffer, offset, count);
            stats.Add(n);
            return n;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var n = await inner.ReadAsync(buffer, cancellationToken);
            stats.Add(n);
            return n;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}

internal static class MediaTypeExtensions
{
    public static string ToFriendlyTransport(this string? mediaType) => mediaType switch
    {
        "text/event-stream" => "SSE",
        "application/vnd.ag-ui.event+proto" => "Protobuf",
        null => "—",
        _ => mediaType,
    };
}
