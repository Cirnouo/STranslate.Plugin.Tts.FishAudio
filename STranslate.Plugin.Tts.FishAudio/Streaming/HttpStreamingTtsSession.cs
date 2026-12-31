using STranslate.Plugin.Tts.FishAudio.FishAudio;
using STranslate.Plugin.Tts.FishAudio.Playback;
using System.IO;
using System.Net.Http;
using System.Runtime.ExceptionServices;
using System.Threading.Channels;

namespace STranslate.Plugin.Tts.FishAudio.Streaming;

internal enum SynthesisWait { ResponseHeaders, FirstPcm, ResponseBody, Device }

internal sealed class SynthesisTimeoutException(SynthesisWait stage, int seconds)
    : TimeoutException($"Synthesis timed out waiting for {stage} after {seconds} seconds.")
{
    internal SynthesisWait Stage { get; } = stage;
    internal int Seconds { get; } = seconds;
}

internal sealed class HttpStreamingTtsSession : IStreamingTtsSession
{
    internal static readonly TimeSpan FailureDrainLimit = TimeSpan.FromSeconds(12);
    private const int HeaderSeconds = 120;
    private const int FirstPcmSeconds = 120;
    private const int BodySeconds = 30;
    private readonly StreamingLog? _log;
    private readonly HttpClient _client;
    private readonly Func<IStreamingAudioPlayer> _playerFactory;
    private readonly TimeProvider _clock;
    private readonly object _gate = new();
    private CancellationTokenSource? _running;
    private bool _disposed;
    private bool _used;

    internal HttpStreamingTtsSession(HttpClient? client = null, Func<IStreamingAudioPlayer>? playerFactory = null,
        TimeProvider? timeProvider = null, StreamingLog? log = null)
    {
        _log = log;
        _client = client ?? SynthesisHttp.Client;
        _playerFactory = playerFactory ?? (() => new StreamingAudioPlayer());
        _clock = timeProvider ?? TimeProvider.System;
    }

    private volatile bool _partialPlayback;
    public bool PartialPlayback => _partialPlayback;
    internal bool PlaybackStarted { get; private set; }

    public async Task PlayAsync(SynthesisRequest request, string text, CancellationToken cancellationToken)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_used) throw new InvalidOperationException("A session can synthesize only one request.");
            _used = true;
            _running = lifetime;
        }

        var activity = new StreamingActivity(_clock, _log);
        _log?.Start(request);
        HttpResponseMessage? response = null;
        IStreamingAudioPlayer? player = null;
        ExceptionDispatchInfo? failure = null;
        try
        {
            lifetime.Token.ThrowIfCancellationRequested();
            using var message = SynthesisHttp.CreateRequest(request, text);
            response = await SendAsync(message, lifetime.Token).ConfigureAwait(false);
            _log?.Response((int)response.StatusCode);
            activity.ReportStage(StreamingStage.ResponseHeaders);
            SynthesisHttp.ValidateResponse(response, request.AudioFormat);
            lifetime.Token.ThrowIfCancellationRequested();
            player = _playerFactory();
            await StreamAsync(response.Content, player, request.AudioFormat, activity, lifetime.Token).ConfigureAwait(false);
            activity.ReportStage(StreamingStage.Drained);
        }
        catch (Exception error) { failure = ExceptionDispatchInfo.Capture(error); }
        finally
        {
            // The response owns its content stream. Retire both resources even
            // if one throws, and preserve the first operational failure.
            try { response?.Dispose(); }
            catch (Exception error) { failure ??= ExceptionDispatchInfo.Capture(error); }
            try { player?.Dispose(); }
            catch (Exception error) { failure ??= ExceptionDispatchInfo.Capture(error); }
            lock (_gate) _running = null;
            _log?.End(activity, failure?.SourceException, lifetime.IsCancellationRequested);
        }
        lifetime.Token.ThrowIfCancellationRequested();
        failure?.Throw();
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken token)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(HeaderSeconds), _clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, deadline.Token);
        try
        {
            return await _client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, linked.Token)
                .ConfigureAwait(false);
        }
        catch (Exception) when (!token.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            throw new SynthesisTimeoutException(SynthesisWait.ResponseHeaders, HeaderSeconds);
        }
    }

    private async Task StreamAsync(HttpContent content, IStreamingAudioPlayer player,
        string format, StreamingActivity activity, CancellationToken lifetime)
    {
        using var workers = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        var token = workers.Token;
        var channel = Channel.CreateBounded<ReadOnlyMemory<byte>>(new BoundedChannelOptions(32)
        {
            SingleReader = true,
            SingleWriter = true,
            FullMode = BoundedChannelFullMode.Wait,
        });
        ExceptionDispatchInfo? failure = null;
        var headersAt = _clock.GetTimestamp();
        var started = false;
        var finished = false;
        long lastAudioTicks = 0;
        long received = 0;

        // Only an aligned PCM receive failure can seal the existing queue
        // without cancelling the player. It still fails the whole request.
        await using var drainDeadline = _clock.CreateTimer(_ => Cancel(workers), null,
            Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

        void Fail(Exception error, bool receive = false)
        {
            if (token.IsCancellationRequested ||
                Interlocked.CompareExchange(ref failure, ExceptionDispatchInfo.Capture(error), null) is not null)
                return;
            if (receive && format == "pcm" && (received & 1) == 0 && Volatile.Read(ref started)
                && error is IOException or HttpRequestException or InvalidDataException)
            {
                _partialPlayback = true;
                drainDeadline.Change(FailureDrainLimit, Timeout.InfiniteTimeSpan);
                channel.Writer.TryComplete();
            }
            else Cancel(workers);
        }

        void CheckDeadline(object? _)
        {
            if (token.IsCancellationRequested || Volatile.Read(ref failure) is not null) return;
            if (!activity.FirstPlayablePcm.IsCompletedSuccessfully
                && _clock.GetElapsedTime(headersAt) >= TimeSpan.FromSeconds(FirstPcmSeconds))
                Fail(new SynthesisTimeoutException(SynthesisWait.FirstPcm, FirstPcmSeconds));
            else if (Volatile.Read(ref started) && !Volatile.Read(ref finished)
                && activity.ActiveElapsed.Ticks - Interlocked.Read(ref lastAudioTicks) >= TimeSpan.FromSeconds(BodySeconds).Ticks)
                Fail(new SynthesisTimeoutException(SynthesisWait.ResponseBody, BodySeconds));
        }

        async Task ReceiveAsync()
        {
            try
            {
                var stream = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
                var scratch = new byte[16 * 1024];
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    var count = await stream.ReadAsync(scratch.AsMemory(), token).ConfigureAwait(false);
                    if (count == 0) break;
                    received = checked(received + count);
                    Interlocked.Exchange(ref lastAudioTicks, activity.ActiveElapsed.Ticks);
                    activity.ReportStage(StreamingStage.FirstAudio);
                    activity.AudioReceived(count);
                    _log?.Sample(activity);
                    ReadOnlyMemory<byte> block = scratch.AsSpan(0, count).ToArray();
                    if (!channel.Writer.TryWrite(block))
                    {
                        using var pressure = activity.EnterBackpressure(StreamingBackpressure.EncodedQueue);
                        await channel.Writer.WriteAsync(block, token).ConfigureAwait(false);
                    }
                }
                if (received == 0 || content.Headers.ContentLength is long expected && received != expected)
                    throw new InvalidDataException("Empty or incomplete synthesis response.");
                Volatile.Write(ref finished, true);
                activity.ReportStage(StreamingStage.Finish);
                channel.Writer.TryComplete();
            }
            catch (Exception error) { Fail(error, receive: true); }
        }

        async Task PlayAsync()
        {
            try
            {
                await player.PlayAsync(channel.Reader.ReadAllAsync(token), format, () =>
                {
                    Interlocked.Exchange(ref lastAudioTicks, activity.ActiveElapsed.Ticks);
                    PlaybackStarted = true;
                    Volatile.Write(ref started, true);
                    activity.ReportStage(StreamingStage.PlaybackStarted);
                }, activity, token).ConfigureAwait(false);
                if (!PartialPlayback && (!Volatile.Read(ref finished) || !Volatile.Read(ref started)
                    || !activity.FirstPlayablePcm.IsCompletedSuccessfully))
                    throw new InvalidDataException("Synthesis ended without complete playback.");
            }
            catch (Exception error) { Fail(error); }
        }

        var poll = TimeSpan.FromMilliseconds(100);
        await using (var watchdog = _clock.CreateTimer(CheckDeadline, null, poll, poll))
        {
            // Install playback before a synchronous stream can fill the queue.
            await Task.WhenAll(PlayAsync(), ReceiveAsync()).ConfigureAwait(false);
        }
        lifetime.ThrowIfCancellationRequested();
        failure?.Throw();
    }

    private static void Cancel(CancellationTokenSource source)
    {
        try { source.Cancel(); }
        catch (AggregateException) { /* A callback cannot replace the primary failure. */ }
        catch (ObjectDisposedException) { /* Completion won the race. */ }
    }

    public void Dispose()
    {
        CancellationTokenSource? running;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            running = _running;
        }
        if (running is not null) Cancel(running);
    }
}
