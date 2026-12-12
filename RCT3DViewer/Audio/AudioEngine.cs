using System.Collections.Concurrent;
using System.Diagnostics;
using System.Numerics;

namespace RCT3D.Audio;

/// <summary>OpenAL coordinates, in caller-defined consistent world units. Pitch is a frequency multiplier.</summary>
internal readonly record struct AudioSourceParameters(Vector3 Position, float Gain = 1, float Pitch = 1,
    float ReferenceDistance = 1, float MaxDistance = 10000, float Rolloff = 1);

internal readonly record struct AudioPlaybackError(string Key, Exception Exception);

/// <summary>Independent positional audio mixer. All native calls and stream decoding run on its dedicated thread.</summary>
internal sealed class AudioEngine : IDisposable
{
    private const int BufferFrames = 4096, BuffersPerSource = 4;

    private readonly BlockingCollection<Action> _commands = new();
    private readonly ConcurrentQueue<AudioPlaybackError> _errors = new();
    private readonly object _gate = new();
    private readonly Thread _thread;
    private readonly Dictionary<string, Source> _sources = new(StringComparer.Ordinal);
    private readonly HashSet<string> _finished = new(StringComparer.Ordinal);
    private readonly int _sourceLimit;
    private readonly AudioWorkerProfile _profile = new();
    private Action? _pendingUpdate;
    private Exception? _workerFailure;
    private Exception? _cleanupFailure;

    private OpenAlNative _al = null!;
    private bool _disposed, _paused;


    private AudioEngine(int sourceLimit)
    {
        if (sourceLimit is < 1 or > 256) throw new ArgumentOutOfRangeException(nameof(sourceLimit));

        _sourceLimit = sourceLimit;
        var initialized = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _thread = new Thread(() => Run(initialized)) { IsBackground = true, Name = "RCT3D audio" };
        _thread.Start();

        initialized.Task.GetAwaiter().GetResult();
    }

    /// <summary>Opens the default device. Throws on missing native dependencies or unavailable output.</summary>
    public static AudioEngine Create(int sourceLimit = 64) => new(sourceLimit);

    public AudioWorkerProfile Profile => _profile;
    public Exception? WorkerFailure => Volatile.Read(ref _workerFailure);

    public void PublishUpdate(Action update)
    {
        if (Volatile.Read(ref _workerFailure) is not null) return;
        if (Interlocked.Exchange(ref _pendingUpdate, update) is null)
            _commands.Add(ProcessPendingUpdate);
    }

    private void ProcessPendingUpdate() => Interlocked.Exchange(ref _pendingUpdate, null)?.Invoke();

    public void SetListener(Vector3 position, Vector3 forward, Vector3 up, float gain = 1)
    {
        if (!Finite(position) || !Finite(forward) || !Finite(up) || !float.IsFinite(gain) || gain < 0 || gain > 16 ||
            forward.LengthSquared() < 1e-12f || up.LengthSquared() < 1e-12f)
            throw new ArgumentException("Invalid listener position, orientation or gain.");

        forward = Vector3.Normalize(forward); up = Vector3.Normalize(up);

        if (!Finite(forward) || !Finite(up) || forward.LengthSquared() < 0.99f || up.LengthSquared() < 0.99f ||
            Vector3.Cross(forward, up).LengthSquared() < 1e-8f)
            throw new ArgumentException("Listener orientation must be normalizable and forward and up must not be parallel.");

        Invoke(() => _al.Listener(position, forward, up, gain));
    }

    /// <summary>Creates or updates a keyed source. A different asset or loop mode restarts it from the beginning.</summary>
    public void SetSource(string key, AudioAsset asset, AudioSourceParameters parameters, bool loop = true)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(asset);

        Validate(parameters);

        Invoke(() => {
            if (_sources.TryGetValue(key, out var current)) {
                if (ReferenceEquals(current.Asset, asset) && current.Loop == loop) {
                    _al.Configure(current.Id, parameters);
                    return;
                }

                _sources.Remove(key); current.Dispose();
            }

            if (_finished.Contains(key)) return;

            var reserved = _sources.Count + _finished.Count;
            if (reserved >= _sourceLimit) throw new InvalidOperationException($"Audio source limit ({_sourceLimit}) reached; consume finished notifications or stop sources.");
            
            var source = new Source(_al, asset, parameters, loop);

            try {
                if (!_paused) source.Play();

                _sources.Add(key, source);
                _finished.Remove(key);
            }
            catch {
                source.Dispose();
                throw;
            }
        });
    }

    public void StopSource(string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);

        Invoke(() => {
            _finished.Remove(key);
            if (_sources.Remove(key, out var source)) source.Dispose();
        });
    }

    public void StopAll() => Invoke(ClearSources);

    /// <summary>Consumes a natural non-looping completion, if present. Stops, replacements and errors are not completions.</summary>
    public bool TryTakeFinishedSource(string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);

        var finished = false;
        Invoke(() => finished = _finished.Remove(key));
        return finished;
    }

    /// <summary>Pause or resume all sources without advancing their stream positions.</summary>
    public void SetPaused(bool paused) => Invoke(() =>
    {
        if (_paused == paused) return;
        _paused = paused;

        foreach (var pair in _sources.ToArray())
            if (!pair.Value.Paused) { if (paused) pair.Value.Pause(); else UpdateSource(pair.Key, pair.Value); }
    });

    /// <summary>Pause or resume one source; global pause takes precedence. Missing keys are ignored.</summary>
    public void SetSourcePaused(string key, bool paused)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);

        Invoke(() => {
            if (!_sources.TryGetValue(key, out var source) || source.Paused == paused) return;

            source.Paused = paused;

            if (!_paused) {
                if (paused) source.Pause();
                else UpdateSource(key, source);
            }
        });
    }

    /// <summary>Returns and clears a background decode/playback error. Failed sources are stopped and removed.</summary>
    public bool TryDequeueError(out AudioPlaybackError error) => _errors.TryDequeue(out error);

    private static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    private static void Validate(AudioSourceParameters p)
    {
        if (!Finite(p.Position) || !float.IsFinite(p.Gain) || p.Gain < 0 || p.Gain > 16 ||
            !float.IsFinite(p.Pitch) || p.Pitch < 0.125f || p.Pitch > 4 ||
            !float.IsFinite(p.ReferenceDistance) || p.ReferenceDistance <= 0 ||
            !float.IsFinite(p.MaxDistance) || p.MaxDistance < p.ReferenceDistance ||
            !float.IsFinite(p.Rolloff) || p.Rolloff < 0)
            throw new ArgumentException("Invalid source position, gain, pitch or attenuation distances.");
    }

    private void Invoke(Action action)
    {
        if (Thread.CurrentThread != _thread)
            throw new InvalidOperationException("Audio operations must run on the audio thread.");
        action();
    }

    private void Run(TaskCompletionSource initialized)
    {
        try {
            _al = new OpenAlNative();
            initialized.SetResult();
        }
        catch (Exception ex) {
            initialized.SetException(ex);
            return;
        }

        try {
            var nextUpdate = Stopwatch.GetTimestamp();

            while (!_commands.IsCompleted) {
                var hasCommand = _commands.TryTake(out var command, 10);
                var service = Stopwatch.GetTimestamp() >= nextUpdate;
                if (!hasCommand && !service) continue;

                var start = _profile.BeginCycle();
                if (hasCommand) command!();
                if (service) {
                    Update();
                    nextUpdate = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 50;
                }
                _profile.EndCycle(start);
            }
        }
        catch (Exception ex) {
            Volatile.Write(ref _workerFailure, ex);
        }
        finally {
            try {
                try {
                    ClearSources();
                }
                finally {
                    _al.Dispose();
                }
            }
            catch (Exception ex) {
                _cleanupFailure = ex;
                var failure = Volatile.Read(ref _workerFailure);
                Volatile.Write(ref _workerFailure, failure is null ? ex : new AggregateException(failure, ex));
            }
        }
    }

    private void Update()
    {
        if (_paused) return;

        foreach (var pair in _sources.ToArray())
            if (!pair.Value.Paused) UpdateSource(pair.Key, pair.Value);
    }

    private void UpdateSource(string key, Source source)
    {
        try {
            if (!source.Update()) {
                _sources.Remove(key); source.Dispose();
                if (!source.Loop) _finished.Add(key);
            }
        }
        catch (Exception ex) {
            _sources.Remove(key); source.Dispose();
            _errors.Enqueue(new AudioPlaybackError(key, ex));
            while (_errors.Count > 128) _errors.TryDequeue(out _);
        }
    }

    private void ClearSources()
    {
        foreach (var source in _sources.Values) source.Dispose();

        _sources.Clear();
        _finished.Clear();
    }

    public void Dispose()
    {
        lock (_gate) {
            if (_disposed) return;
            _disposed = true;

            Interlocked.Exchange(ref _pendingUpdate, null);
            _commands.CompleteAdding();
        }

        _thread.Join();
        _commands.Dispose();
        if (_cleanupFailure is { } failure)
            throw new InvalidOperationException("Failed to shut down the audio engine.", failure);
    }

    private sealed class Source : IDisposable
    {
        private readonly OpenAlNative _al;
        private readonly AudioAsset.Decoder _decoder;
        private readonly uint[] _buffers = new uint[BuffersPerSource];
        private readonly short[] _samples = new short[BufferFrames];

        private bool _ended;
        public uint Id { get; private set; }
        public AudioAsset Asset { get; }
        public bool Loop { get; }
        public bool Paused { get; set; }

        public Source(OpenAlNative al, AudioAsset asset, AudioSourceParameters parameters, bool loop)
        {
            _al = al;
            Asset = asset;
            Loop = loop;
            _decoder = asset.OpenDecoder();

            try {
                Id = al.GenSource();
                al.Configure(Id, parameters);

                for (var i = 0; i < _buffers.Length; i++) {
                    _buffers[i] = al.GenBuffer();
                    if (Fill(_buffers[i])) al.Queue(Id, _buffers[i]);
                }

                if (al.Get(Id, 0x1015) == 0) throw new InvalidDataException("Audio stream contains no samples.");
            }
            catch {
                Dispose();
                throw;
            }
        }

        private bool Fill(uint buffer)
        {
            if (_ended) return false;

            var filled = 0;
            while (filled < _samples.Length) {
                var count = _decoder.ReadMono(_samples, filled);

                if (count == 0 && Loop) {
                    _decoder.Rewind();
                    count = _decoder.ReadMono(_samples, filled);
                    if (count == 0) throw new InvalidDataException("Looping audio stream contains no samples after rewind.");
                }

                if (count == 0) {
                    _ended = true;
                    break;
                }

                filled += count;
            }

            if (filled == 0) return false;

            _al.Buffer(buffer, _samples, filled, _decoder.SampleRate);
            return true;
        }

        public void Play() { if (_al.Get(Id, 0x1015) > 0) _al.Play(Id); }

        public void Pause() => _al.Pause(Id);

        public bool Update()
        {
            var processed = _al.Get(Id, 0x1016);
            for (var i = 0; i < processed; i++) {
                var buffer = _al.Unqueue(Id);
                if (Fill(buffer)) _al.Queue(Id, buffer);
            }
            
            var queued = _al.Get(Id, 0x1015);
            if (queued == 0) return false;

            if (_al.Get(Id, 0x1010) != 0x1012) _al.Play(Id);
            return true;
        }

        public void Dispose()
        {
            if (Id != 0) {
                _al.Stop(Id);
                _al.DeleteSource(Id);
                Id = 0;
            }

            foreach (var buffer in _buffers) _al.DeleteBuffer(buffer);

            _decoder.Dispose();
        }
    }
}
