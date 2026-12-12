using RCT3D.Camera;
using RCT3D.Interop.Models;
using RCT3D.Render;
using RCT3D.Render.Park;
using RCT3D.Render.UI;
using RCT3D.Simulation;
using System.Collections.Concurrent;
using System.Numerics;

namespace RCT3D.Audio;

internal sealed class ParkAudioController : IDisposable
{
    private const float MaximumDistance = 150.0f;
    private const int MaximumSources = 32;

    private readonly SimulationBridge simulation;
    private readonly ViewerUiController ui;
    private readonly Dictionary<byte, Task<AudioAsset>> sounds = new();
    private readonly Dictionary<(ushort RideId, ushort ObjectIndex, uint Track), Task<AudioAsset>> music = new();
    private readonly Dictionary<ushort, MusicState> musicStates = new();
    private readonly HashSet<string> activeSources = new();
    private readonly HashSet<string> reportedFailures = new();
    private readonly ConcurrentQueue<string> errors = new();

    private AudioEngine? engine;
    private long generation = -1;
    private long inputEpoch;
    private long workerEpoch = -1;
    private long? inputGeneration;
    private bool inputReady;
    private bool disabled;
    private bool workerStopped;

    public ParkAudioController(SimulationBridge simulation, ViewerUiController ui)
    {
        this.simulation = simulation;
        this.ui = ui;

        try {
            engine = AudioEngine.Create(MaximumSources);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException or NotSupportedException or BadImageFormatException) {
            disabled = true;
            ui.ShowAudioError($"Audio playback is unavailable: {ex.Message}");
        }
    }

    public void Update(CameraManager camera, ParkSceneController scene, FramePerformanceStatistics? statistics)
    {
        while (errors.TryDequeue(out var error)) ui.ShowAudioError(error);
        if (disabled || engine is null) return;
        if (engine.WorkerFailure is { } failure) {
            disabled = true;
            if (statistics is not null) statistics.AudioWorker = new TimingStatistics(0, null, null);
            ui.ShowAudioError($"Audio playback stopped: {failure.Message}");
            return;
        }
        if (Volatile.Read(ref workerStopped)) {
            disabled = true;
            engine.Profile.Configure(false, statistics?.Generation ?? 0, inputEpoch);
            if (statistics is not null) statistics.AudioWorker = new TimingStatistics(0, null, null);
            return;
        }

        var audio = scene.IsReady ? simulation.Audio : null;
        var ready = audio is not null;
        var currentGeneration = audio?.ParkGeneration;
        if (ready != inputReady || currentGeneration != inputGeneration) {
            inputEpoch++;
            inputReady = ready;
            inputGeneration = currentGeneration;
        }

        engine.Profile.Configure(statistics?.Enabled == true && ready, statistics?.Generation ?? 0, inputEpoch);
        var positions = audio is null ? [] : new Vector3[audio.Vehicles.Length];
        if (audio is not null) {
            for (var i = 0; i < positions.Length; i++) {
                var vehicle = audio.Vehicles[i];
                if (vehicle.Sound1Class is not (1 or 2) && vehicle.Sound2Class is not (1 or 2)) continue;
                positions[i] = scene.TryGetVehiclePose(vehicle.EntityId, vehicle.RideId, out var pose)
                    ? pose.Position : NativePosition(vehicle.X, vehicle.Y, vehicle.Z);
            }
        }

        var frame = new AudioFrame(inputEpoch, audio, simulation.VehicleSnapshots, positions,
            camera.Position, camera.Front, camera.Up, scene.IsPaused == true,
            ui.AudioMuted, ui.EffectsVolume, ui.MusicVolume);
        engine.PublishUpdate(() => ProcessFrame(frame));
        if (statistics is { Enabled: true })
            statistics.AudioWorker = engine.Profile.GetStatistics(statistics.Generation);
    }

    private void ProcessFrame(AudioFrame frame)
    {
        if (Volatile.Read(ref workerStopped)) return;
        try {
            if (workerEpoch != frame.Epoch) {
                Reset();
                workerEpoch = frame.Epoch;
            }
            UpdateCore(frame);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or ArgumentException or NotSupportedException) {
            errors.Enqueue($"Audio playback stopped: {ex.Message}");
            Volatile.Write(ref workerStopped, true);
            engine!.StopAll();
        }
    }

    private void UpdateCore(AudioFrame frame)
    {
        var audio = frame.Audio;
        if (audio is null) {
            Reset();
            return;
        }

        if (audio.ParkGeneration != generation) {
            Reset();
            generation = audio.ParkGeneration;
        }

        engine!.SetListener(Mirror(frame.Position), Mirror(frame.Forward), Mirror(frame.Up), frame.Muted ? 0.0f : 1.0f);
        engine.SetPaused(frame.Paused);

        while (engine.TryDequeueError(out var error))
            ReportOnce($"playback:{error.Key}", $"Audio source {error.Key} failed: {error.Exception.Message}");

        var heads = new HashSet<ushort>();
        if (frame.Vehicles is { } snapshots)
            foreach (var vehicle in snapshots.Current.Vehicles.Span)
                if (vehicle.EntityId == vehicle.TrainHeadEntityId)
                    heads.Add(vehicle.EntityId);

        var candidates = new List<Candidate>();
        for (var i = 0; i < audio.Vehicles.Length; i++) {
            var vehicle = audio.Vehicles[i];
            if (!heads.Contains(vehicle.EntityId)) continue;
            var position = frame.VehiclePositions[i];
            AddVehicleCandidate(candidates, frame.Position, vehicle, position, false, frame.EffectsVolume);
            AddVehicleCandidate(candidates, frame.Position, vehicle, position, true, frame.EffectsVolume);
        }

        foreach (var ride in audio.Rides) {
            if (ride.Status != 1 || ride.MusicEnabled == 0 || ride.StationValid == 0 || ride.TrackCount == 0 || ride.SampleRate <= 0)
                continue;

            if (ride.MusicStoppedByBreakdown != 0)
                continue;

            var position = NativePosition(ride.StationX, ride.StationY, ride.StationZ);
            var distance = Vector3.DistanceSquared(frame.Position, position);
            if (distance > MaximumDistance * MaximumDistance) continue;

            if (!musicStates.TryGetValue(ride.RideId, out var state)
                || state.ObjectIndex != ride.MusicObjectIndex || state.TrackCount != ride.TrackCount) {
                state = new MusicState(ride.MusicObjectIndex, ride.TrackCount, ride.TuneId < ride.TrackCount ? ride.TuneId : 0u);
                musicStates[ride.RideId] = state;
            }

            var sourceKey = $"music:{ride.RideId}:{ride.MusicObjectIndex}:{state.Track}";
            if (activeSources.Contains(sourceKey) && engine.TryTakeFinishedSource(sourceKey))
                state.Track = (state.Track + 1) % state.TrackCount;

            if (state.UnavailableTracks.Count >= state.TrackCount) continue;
            while (state.UnavailableTracks.Contains(state.Track))
                state.Track = (state.Track + 1) % state.TrackCount;
            sourceKey = $"music:{ride.RideId}:{ride.MusicObjectIndex}:{state.Track}";

            var assetKey = (ride.RideId, ride.MusicObjectIndex, state.Track);
            candidates.Add(new Candidate(sourceKey, () => GetMusic(assetKey), position, frame.MusicVolume,
                Math.Clamp(ride.SampleRate / 22050.0f, 0.125f, 4.0f), distance, assetKey, ride.TrackCount == 1));
        }

        var desired = new HashSet<string>();
        var ready = new List<(Candidate Candidate, AudioAsset Asset)>();
        var neededMusic = new HashSet<(ushort RideId, ushort ObjectIndex, uint Track)>();

        foreach (var candidate in candidates.OrderBy(c => c.Distance).Take(MaximumSources)) {
            if (candidate.MusicKey is { } musicKey) neededMusic.Add(musicKey);
            if (reportedFailures.Contains($"playback:{candidate.Key}")) {
                if (candidate.MusicKey is { } failedKey) MarkMusicUnavailable(failedKey);
                continue;
            }

            var task = candidate.Load();
            if (!task.IsCompleted) continue;

            if (task.IsFaulted || task.IsCanceled) {
                var reason = task.IsCanceled ? "Asset loading was canceled." : task.Exception!.GetBaseException().Message;
                ReportOnce(candidate.Key, $"Could not load {candidate.Key}: {reason}");
                if (candidate.MusicKey is { } failedKey) MarkMusicUnavailable(failedKey);
                continue;
            }

            desired.Add(candidate.Key);
            ready.Add((candidate, task.Result));
        }

        foreach (var key in activeSources)
            if (!desired.Contains(key)) engine.StopSource(key);

        foreach (var (candidate, asset) in ready) {
            try {
                engine.SetSource(candidate.Key, asset,
                    new AudioSourceParameters(Mirror(candidate.Position), candidate.Gain, candidate.Pitch, 9.0f, MaximumDistance), candidate.Loop);
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or ArgumentException or NotSupportedException) {
                desired.Remove(candidate.Key);
                ReportOnce($"playback:{candidate.Key}", $"Audio source {candidate.Key} failed: {ex.Message}");
                if (candidate.MusicKey is { } failedKey) MarkMusicUnavailable(failedKey);
            }
        }

        activeSources.Clear();
        activeSources.UnionWith(desired);

        foreach (var key in music.Keys.ToArray())
            if (!neededMusic.Contains(key) && music[key].IsCompleted) {
                var task = music[key];
                if (task.IsFaulted || task.IsCanceled) {
                    var reason = task.IsCanceled ? "Asset loading was canceled." : task.Exception!.GetBaseException().Message;
                    ReportOnce($"music:{key.RideId}:{key.ObjectIndex}:{key.Track}",
                        $"Could not load music:{key.RideId}:{key.ObjectIndex}:{key.Track}: {reason}");
                    MarkMusicUnavailable(key);
                }
                music.Remove(key);
            }
    }

    private void MarkMusicUnavailable((ushort RideId, ushort ObjectIndex, uint Track) key)
    {
        if (!musicStates.TryGetValue(key.RideId, out var state)
            || state.ObjectIndex != key.ObjectIndex || key.Track >= state.TrackCount)
            return;

        if (state.UnavailableTracks.Add(key.Track) && state.UnavailableTracks.Count >= state.TrackCount)
            ReportOnce($"music-unavailable:{key.RideId}:{key.ObjectIndex}",
                $"No playable music tracks remain for ride {key.RideId} (music object {key.ObjectIndex}); music is disabled for this playlist until the park is reloaded or its music selection changes.");
    }

    private void AddVehicleCandidate(List<Candidate> candidates, Vector3 listener, RctVehicleAudio vehicle, Vector3 position, bool secondary, float effectsVolume)
    {
        var kind = secondary ? vehicle.Sound2Class : vehicle.Sound1Class;
        if (kind is not (1 or 2)) return;

        var id = secondary ? vehicle.Sound2Id : vehicle.Sound1Id;
        var volume = secondary ? vehicle.Sound2Volume : vehicle.Sound1Volume;
        var distance = Vector3.DistanceSquared(listener, position);
        if (distance > MaximumDistance * MaximumDistance) return;

        var velocity = Math.Abs((long)vehicle.Velocity);
        if (vehicle.FrequencyDoubled != 0) velocity *= 2;
        var frequency = ((velocity >> 5) * 5512 >> 14) + 11025;
        if (secondary) frequency = Math.Min(frequency * 2 - 3248, 25700);
        else if (id is 57 or 65) frequency = frequency / 2 + 4000;
        var pitch = Math.Clamp(frequency / 22050.0f, 0.125f, 4.0f);
        var gain = MathF.Pow(10.0f, (volume * 255 / 8.0f - 8191) / 2000.0f) * effectsVolume;
        candidates.Add(new Candidate($"vehicle:{vehicle.EntityId}:{(secondary ? 2 : 1)}:{id}", () => GetSound(id), position, gain, pitch, distance, null, true));
    }

    private Task<AudioAsset> GetSound(byte id)
    {
        if (!sounds.TryGetValue(id, out var task)) {
            task = LoadSoundAsync(generation, id);
            sounds.Add(id, task);
        }

        return task;
    }

    private Task<AudioAsset> GetMusic((ushort RideId, ushort ObjectIndex, uint Track) key)
    {
        if (!music.TryGetValue(key, out var task)) {
            task = LoadMusicAsync(generation, key.RideId, key.Track);
            music.Add(key, task);
        }

        return task;
    }

    private async Task<AudioAsset> LoadSoundAsync(long park, byte id)
    {
        var source = await simulation.ReadSoundAssetAsync(park, id).ConfigureAwait(false);

        return await Task.Run(() => source.Kind switch {
            1 => CssSampleReader.Read(source.Data, source.SampleIndex),
            2 => AudioAsset.FromBytes(source.Data),
            _ => throw new InvalidDataException($"Unsupported native audio asset kind {source.Kind}.")
        }).ConfigureAwait(false);
    }

    private async Task<AudioAsset> LoadMusicAsync(long park, ushort rideId, uint track)
    {
        var data = await simulation.ReadMusicAssetAsync(park, rideId, track).ConfigureAwait(false);
        return await Task.Run(() => AudioAsset.FromBytes(data)).ConfigureAwait(false);
    }

    private void ReportOnce(string key, string error)
    {
        if (reportedFailures.Add(key)) errors.Enqueue(error);
    }

    private void Reset()
    {
        if (generation == -1) return;

        engine!.StopAll();
        activeSources.Clear();
        sounds.Clear();
        music.Clear();
        musicStates.Clear();
        reportedFailures.Clear();
        generation = -1;
    }

    private static Vector3 NativePosition(int x, int y, int z) =>
        new(x * WorldUnits.NativeUnit, z * WorldUnits.NativeUnit, y * WorldUnits.NativeUnit);

    private static Vector3 Mirror(Vector3 value) => new(-value.X, value.Y, value.Z);

    public void Dispose()
    {
        engine?.Dispose();

        engine = null;
        disabled = true;
    }

    private sealed class MusicState(ushort objectIndex, uint trackCount, uint track)
    {
        public ushort ObjectIndex { get; } = objectIndex;
        public uint TrackCount { get; } = trackCount;
        public uint Track { get; set; } = track;
        public HashSet<uint> UnavailableTracks { get; } = new();
    }

    private sealed record AudioFrame(long Epoch, AudioSnapshot? Audio, VehicleSnapshotPair? Vehicles, Vector3[] VehiclePositions,
        Vector3 Position, Vector3 Forward, Vector3 Up, bool Paused, bool Muted, float EffectsVolume, float MusicVolume);

    private readonly record struct Candidate(string Key, Func<Task<AudioAsset>> Load, Vector3 Position,
        float Gain, float Pitch, float Distance, (ushort RideId, ushort ObjectIndex, uint Track)? MusicKey, bool Loop);
}
