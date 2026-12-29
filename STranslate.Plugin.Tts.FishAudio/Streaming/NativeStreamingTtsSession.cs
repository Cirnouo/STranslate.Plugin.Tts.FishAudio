using System.Buffers;
using System.IO;
using System.Net.WebSockets;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading.Channels;
using STranslate.Plugin.Tts.FishAudio.Configuration;
using STranslate.Plugin.Tts.FishAudio.Playback;

namespace STranslate.Plugin.Tts.FishAudio.Streaming;

internal sealed class NativeStreamingTtsSession : IStreamingTtsSession
{
    // At 88,200 bytes/s the encoded queue holds under six seconds, the PCM ring five.
    internal static readonly TimeSpan FailureDrainLimit = TimeSpan.FromSeconds(12);
    public bool PartialPlayback { get; private set; }

    private readonly Func<SynthesisRequest, IFishAudioSocket> _socketFactory;
    private readonly Func<IStreamingAudioPlayer> _playerFactory;
    private readonly TimeProvider _clock;
    private readonly Action<StreamingObservation>? _observer;
    private readonly Action<StreamingFailure>? _failureObserver;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly object _gate = new();
    private bool _running;
    private int _used;
    private int _disposed;

    internal NativeStreamingTtsSession(
        Func<SynthesisRequest, IFishAudioSocket>? socketFactory = null,
        Func<IStreamingAudioPlayer>? playerFactory = null,
        TimeProvider? timeProvider = null,
        Action<StreamingObservation>? observer = null,
        Action<StreamingFailure>? failureObserver = null)
    {
        _socketFactory = socketFactory ?? (request => new FishAudioSocket(request));
        _playerFactory = playerFactory ?? (() => new StreamingAudioPlayer());
        _clock = timeProvider ?? TimeProvider.System;
        _observer = observer;
        _failureObserver = failureObserver;
    }

    public Task PlayAsync(SynthesisRequest request, string text, CancellationToken cancellationToken) =>
        PlayAsync(request, new StringStreamingTextSource(text), cancellationToken);

    internal async Task PlayAsync(SynthesisRequest request, IStreamingTextSource source, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed != 0, this);
            if (_used != 0) throw new InvalidOperationException("A streaming session can synthesize only one request.");
            _used = 1;
            _running = true;
        }
        var activity = new StreamingActivity(_clock);
        SessionState? state = null;
        StreamingFailure? connectionFailure = null;
        var lifetimeToken = _lifetime.Token;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetimeToken);
        var token = cancellation.Token;
        try
        {
            token.ThrowIfCancellationRequested();
            ValidateRequest(request);
            using var socket = _socketFactory(request);
            using var transport = CancellationTokenSource.CreateLinkedTokenSource(token);
            var networkToken = transport.Token;
            using var abortOnCancellation = networkToken.Register(() => Abort(socket));
            try { await ConnectAsync(socket, token).ConfigureAwait(false); }
            catch (Exception) when (!token.IsCancellationRequested)
            {
                connectionFailure = activity.CaptureFailure(StreamingFailureKind.Connect);
                throw;
            }
            var connectedAt = _clock.GetTimestamp();
            activity.ReportStage(StreamingStage.Connected);
            IStreamingAudioPlayer player;
            try { player = _playerFactory(); }
            catch { Abort(socket); throw; }
            using var ownedPlayer = player;
            state = new SessionState(socket, cancellation, activity, connectedAt);
            var channel = Channel.CreateBounded<ReadOnlyMemory<byte>>(new BoundedChannelOptions(32)
            {
                SingleReader = true,
                SingleWriter = true,
                FullMode = BoundedChannelFullMode.Wait,
                AllowSynchronousContinuations = false,
            });

            await using var drainDeadline = _clock.CreateTimer(_ => Cancel(cancellation), null,
                Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

            bool TryDrainReceivedPcm(Exception failure)
            {
                // Only the receiver can seal a complete sequence of accepted audio messages.
                if (failure is not (InvalidDataException or WebSocketException or IOException)
                    || request.AudioFormat != "pcm" || state.PartialSample || token.IsCancellationRequested
                    || !state.PlaybackStarted.Task.IsCompletedSuccessfully)
                    return false;

                PartialPlayback = true;
                drainDeadline.Change(FailureDrainLimit, Timeout.InfiniteTimeSpan);
                Cancel(transport);
                channel.Writer.TryComplete();
                return true;
            }

            // Receive and playback start before sending. A failed receiver can retire the
            // network workers alone while the player still owns the accepted PCM.
            var receiver = GuardAsync(StreamingFailureKind.Receive,
                () => ReceiveAsync(state, channel.Writer, networkToken), state, networkToken, TryDrainReceivedPcm);
            var audio = GuardAsync(StreamingFailureKind.Playback, async () =>
            {
                await player.PlayAsync(channel.Reader.ReadAllAsync(token), request.AudioFormat, () =>
                {
                    activity.ReportStage(StreamingStage.PlaybackStarted);
                    Interlocked.Exchange(ref state.LastAudioActiveTicks, activity.ActiveElapsed.Ticks);
                    state.PlaybackStarted.TrySetResult();
                }, activity, token).ConfigureAwait(false);
                if (PartialPlayback) return;
                if (!state.Finished.Task.IsCompletedSuccessfully || !activity.FirstPlayablePcm.IsCompletedSuccessfully
                    || !state.PlaybackStarted.Task.IsCompletedSuccessfully)
                    throw new InvalidDataException("Fish Audio streaming ended without playable audio.");
            }, state, token);
            var sender = GuardAsync(StreamingFailureKind.Send,
                () => SendAsync(request, source, state, networkToken), state, networkToken);
            var watchdog = GuardAsync(StreamingFailureKind.Watchdog, () => WatchAsync(state, networkToken), state, networkToken);
            await Task.WhenAll(receiver, audio, sender, watchdog).ConfigureAwait(false);
            if (state.Failure is null)
            {
                token.ThrowIfCancellationRequested();
                activity.ReportStage(StreamingStage.Drained);
            }
        }
        catch (Exception) when (state?.Failure is not null)
        {
            // Disposing a transport or player must not replace the first worker failure.
        }
        finally
        {
            lock (_gate)
            {
                _running = false;
                if (_disposed != 0) _lifetime.Dispose();
            }
            if (_observer is not null)
                foreach (var observation in activity.Observations)
                    try { _observer(observation); } catch { /* Diagnostics cannot alter playback. */ }
            if ((state?.FailureSnapshot ?? connectionFailure) is { } failure)
                try { _failureObserver?.Invoke(failure); } catch { /* Preserve the original failure. */ }
        }
        // User cancellation and ownership changes interrupt even an in-progress failure drain.
        cancellationToken.ThrowIfCancellationRequested();
        lifetimeToken.ThrowIfCancellationRequested();
        state?.Failure?.Throw();
    }

    private static void ValidateRequest(SynthesisRequest request)
    {
        ValidateModel(request);
        if (request.AudioFormat is not "pcm" and not "mp3")
            throw new InvalidOperationException("The Fish Audio streaming audio format is unsupported.");
    }

    private static void ValidateModel(SynthesisRequest request)
    {
        // The provider silently selects a paid default for a missing or unknown model.
        // Exact policy membership is therefore a pre-connection invariant, never a fallback.
        if (!FishAudioModelPolicy.IsSupported(request.Model))
            throw new InvalidOperationException("The selected Fish Audio streaming model is unavailable.");
    }

    private async Task ConnectAsync(IFishAudioSocket socket, CancellationToken cancellationToken)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15), _clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        using var abort = linked.Token.Register(() => Abort(socket));
        try { await socket.ConnectAsync(linked.Token).ConfigureAwait(false); }
        catch
        {
            Abort(socket);
            cancellationToken.ThrowIfCancellationRequested();
            if (deadline.IsCancellationRequested) throw new TimeoutException("Fish Audio streaming connection timed out.");
            throw;
        }
    }

    private async Task SendAsync(SynthesisRequest request, IStreamingTextSource source, SessionState state, CancellationToken token)
    {
        async ValueTask Send(ReadOnlyMemory<byte> message)
        {
            token.ThrowIfCancellationRequested();
            try { await state.Socket.SendBinaryAsync(message, token).ConfigureAwait(false); }
            catch (Exception) when (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
        }
        await Send(FishAudioStreamingProtocol.Start(request)).ConfigureAwait(false);
        var reader = new StreamingTextReader(source);
        var firstWindow = true;
        var prefixSent = false;
        while (reader.HasRemaining)
        {
            token.ThrowIfCancellationRequested();
            var chunk = reader.ReadNext(firstWindow ? StreamingTextReader.FirstWindowScalars : 300);
            firstWindow = false;
            await Send(FishAudioStreamingProtocol.Text(chunk.Text)).ConfigureAwait(false);
            state.Activity.TextSent(chunk.Text.EnumerateRunes().Count());
            if (chunk.FlushSafe)
            {
                await Send(FishAudioStreamingProtocol.Control("flush")).ConfigureAwait(false);
                state.Activity.FlushSent();
                if (!prefixSent)
                {
                    prefixSent = true;
                    state.Activity.ReportStage(StreamingStage.PrefixSent);
                    if (!chunk.IsFinal) await state.PlaybackStarted.Task.WaitAsync(token).ConfigureAwait(false);
                }
            }
        }
        state.Activity.ReportStop(StopProgress.Sending);
        await Send(FishAudioStreamingProtocol.Control("stop")).ConfigureAwait(false);
        state.Activity.ReportStop(StopProgress.Sent);
    }

    private async Task ReceiveAsync(SessionState state, ChannelWriter<ReadOnlyMemory<byte>> writer, CancellationToken token)
    {
        var message = new byte[FishAudioStreamingProtocol.MaximumMessageBytes];
        var fragment = new byte[FishAudioStreamingProtocol.AudioBlockBytes];
        var length = 0;
        while (true)
        {
                ValueWebSocketReceiveResult result;
                try { result = await state.Socket.ReceiveAsync(fragment, token).ConfigureAwait(false); }
                catch (Exception) when (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
                if (result.MessageType == WebSocketMessageType.Close)
                    throw state.ProtocolError(StreamingFailureKind.ClosedBeforeFinish, "Fish Audio streaming closed before a successful finish.");
                if (result.MessageType != WebSocketMessageType.Binary)
                    throw state.ProtocolError(StreamingFailureKind.NonBinaryMessage, "Fish Audio expected a binary message.");
                if (result.Count > message.Length - length)
                    throw state.ProtocolError(StreamingFailureKind.OversizedMessage, "Fish Audio returned an oversized streaming message.");
                fragment.AsMemory(0, result.Count).CopyTo(message.AsMemory(length));
                length += result.Count;
                if (!result.EndOfMessage) continue;
                FishAudioServerEvent received;
                try { received = FishAudioStreamingProtocol.Decode(message.AsMemory(0, length)); }
                catch (InvalidDataException)
                {
                    state.ReceiveFailure = StreamingFailureKind.InvalidMessage;
                    throw;
                }
                length = 0;
                switch (received.Event)
                {
                    case "audio":
                        state.PartialSample ^= (received.Audio.Length & 1) != 0;
                        state.Activity.AudioReceived(received.Audio.Length);
                        if (received.Audio.Length == 0) break;
                        state.Activity.ReportStage(StreamingStage.FirstAudio);
                        Interlocked.Exchange(ref state.LastAudioActiveTicks, state.Activity.ActiveElapsed.Ticks);
                        var audio = received.Audio;
                        while (!audio.IsEmpty)
                        {
                            var count = (int)Math.Min(audio.Length, FishAudioStreamingProtocol.AudioBlockBytes);
                            var owned = audio.Slice(0, count).ToArray();
                            audio = audio.Slice(count);
                            if (!writer.TryWrite(owned))
                            {
                                using var pressure = state.Activity.EnterBackpressure(StreamingBackpressure.EncodedQueue);
                                await writer.WriteAsync(owned, token).ConfigureAwait(false);
                            }
                        }
                        break;
                    case "finish":
                        if (received.Reason != "stop")
                            throw state.ProtocolError(received.Reason == "error" ? StreamingFailureKind.ErrorFinish : StreamingFailureKind.UnexpectedFinish,
                                "Fish Audio streaming returned an unsuccessful or unexpected finish.");
                        if (!state.Activity.StopInitiated)
                            throw state.ProtocolError(StreamingFailureKind.PrematureFinish, "Fish Audio streaming finished before stop.");
                        state.Activity.ReportStage(StreamingStage.Finish);
                        state.Finished.TrySetResult();
                        writer.TryComplete();
                        return;
                    default:
                        throw state.ProtocolError(StreamingFailureKind.RemoteError, "Fish Audio streaming reported a remote error.");
                }
        }
    }

    private async Task WatchAsync(SessionState state, CancellationToken token)
    {
        while (!state.Finished.Task.IsCompleted)
        {
            token.ThrowIfCancellationRequested();
            if (!state.Activity.FirstPlayablePcm.IsCompletedSuccessfully
                && _clock.GetElapsedTime(state.ConnectedAt) >= TimeSpan.FromSeconds(120))
                throw new TimeoutException("Fish Audio streaming produced no playable PCM within 120 seconds.");
            if (state.PlaybackStarted.Task.IsCompletedSuccessfully
                && state.Activity.ActiveElapsed - TimeSpan.FromTicks(Interlocked.Read(ref state.LastAudioActiveTicks)) >= TimeSpan.FromSeconds(30))
                throw new TimeoutException("Fish Audio streaming received no audio for 30 active seconds.");
            try { await state.Finished.Task.WaitAsync(TimeSpan.FromMilliseconds(100), _clock, token).ConfigureAwait(false); }
            catch (TimeoutException) { }
        }
    }

    private static async Task GuardAsync(StreamingFailureKind kind, Func<Task> worker, SessionState state,
        CancellationToken token, Func<Exception, bool>? tryDrain = null)
    {
        try { await worker().ConfigureAwait(false); }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested)
            {
                // An inline continuation can dispose the token registration before its
                // abort callback runs. Retire the socket without cancelling a PCM drain.
                Abort(state.Socket);
                return;
            }
            if (Interlocked.CompareExchange(ref state.Failure, ExceptionDispatchInfo.Capture(ex), null) is not null) return;

            state.FailureSnapshot = state.Activity.CaptureFailure(kind == StreamingFailureKind.Receive ? state.ReceiveFailure : kind);
            try
            {
                if (tryDrain?.Invoke(ex) == true) return;
            }
            catch { /* Failed drain setup still requires immediate cancellation. */ }
            Cancel(state.Cancellation);
        }
    }

    private static void Cancel(CancellationTokenSource source)
    {
        try { source.Cancel(); }
        catch (AggregateException) { /* Cancellation callbacks cannot replace the first failure. */ }
    }

    private static void Abort(IFishAudioSocket socket)
    {
        try { socket.Abort(); } catch { /* Cleanup cannot replace the original failure. */ }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed != 0) return;
            _disposed = 1;
            try { _lifetime.Cancel(); }
            finally { if (!_running) _lifetime.Dispose(); }
        }
    }

    private sealed class SessionState(IFishAudioSocket socket, CancellationTokenSource cancellation, StreamingActivity activity, long connectedAt)
    {
        internal IFishAudioSocket Socket { get; } = socket;
        internal CancellationTokenSource Cancellation { get; } = cancellation;
        internal StreamingActivity Activity { get; } = activity;
        internal long ConnectedAt { get; } = connectedAt;
        internal TaskCompletionSource PlaybackStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Finished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal long LastAudioActiveTicks = activity.ActiveElapsed.Ticks;
        internal bool PartialSample;
        internal ExceptionDispatchInfo? Failure;
        internal StreamingFailure? FailureSnapshot;
        internal StreamingFailureKind ReceiveFailure = StreamingFailureKind.Receive;

        internal InvalidDataException ProtocolError(StreamingFailureKind kind, string message)
        {
            ReceiveFailure = kind;
            return new InvalidDataException(message);
        }
    }
}
