using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading.Channels;

// An HTTP boundary that records the actual request without buffering the
// response. A test can supply the next fragment, clean EOF or a read failure.
internal sealed class SynthesisHttpDouble : HttpMessageHandler
{
    internal readonly SynthesisBodyStream Body = new();
    internal readonly HttpResponseMessage Response;
    internal int Calls;
    internal JsonElement Json;
    internal string? Model;
    internal string? Authorization;
    internal Uri? Endpoint;
    internal HttpMethod? Method;
    internal string? ContentType;
    internal Func<CancellationToken, Task>? BeforeHeaders;

    internal SynthesisHttpDouble(string mediaType = "audio/pcm", HttpStatusCode status = HttpStatusCode.OK)
    {
        Response = new HttpResponseMessage(status) { Content = new StreamContent(Body) };
        Response.Content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
    }

    internal HttpClient CreateClient() => new(this) { Timeout = Timeout.InfiniteTimeSpan };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        Interlocked.Increment(ref Calls);
        Endpoint = request.RequestUri;
        Method = request.Method;
        Authorization = request.Headers.Authorization?.ToString();
        Model = request.Headers.GetValues("model").Single();
        ContentType = request.Content!.Headers.ContentType?.MediaType;
        using var doc = JsonDocument.Parse(await request.Content.ReadAsByteArrayAsync(token));
        Json = doc.RootElement.Clone();
        if (BeforeHeaders is not null) await BeforeHeaders(token);
        return Response;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) Response.Dispose();
        base.Dispose(disposing);
    }
}

internal sealed class SynthesisBodyStream : Stream
{
    private readonly Channel<(byte[] Data, Exception? Failure)> _input = Channel.CreateUnbounded<(byte[], Exception?)>();
    private ReadOnlyMemory<byte> _pending;
    internal int Reads;
    internal bool Disposed;
    internal Exception? DisposeFailure;
    internal void Send(byte[] data) => _input.Writer.TryWrite((data, null));
    internal void Finish() => Send([]);
    internal void Fail(Exception error) => _input.Writer.TryWrite(([], error));

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref Reads);
        if (_pending.IsEmpty)
        {
            var (bytes, failure) = await _input.Reader.ReadAsync(cancellationToken);
            if (failure is not null) throw failure;
            _pending = bytes;
        }
        var count = Math.Min(_pending.Length, buffer.Length);
        _pending[..count].CopyTo(buffer);
        _pending = _pending[count..];
        return count;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !Disposed)
        {
            Disposed = true;
            if (DisposeFailure is not null) throw DisposeFailure;
        }
        base.Dispose(disposing);
    }
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
