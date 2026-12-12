using RCT3D.Loading;
using RCT3D.Interop;
using RCT3D.Interop.Models;
using System.Collections.Concurrent;
using System.Diagnostics;

namespace RCT3D.Simulation;

public sealed class SimulationBridge : IDisposable
{
    private readonly BlockingCollection<Action<LibOpenRCT2>> requests = new();
    private readonly TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Lock sync = new();
    private readonly Lock peepRenderSync = new();
    private readonly Thread worker;

    private bool isDisposed;
    private Exception? shutdownException;
    private Exception? simulationFailure;
    private bool parkLoaded;
    private bool isPaused;
    private float gameTimeOfDayHours;
    private ParkStatusSnapshot? parkStatus;
    private VehicleSnapshotPair? vehicleSnapshots;
    private AudioSnapshot? audioSnapshot;
    private PeepRenderSnapshot? peepRenderSnapshot;
    private PeepPalette? peepPalette;
    private PeepSpriteCatalog? peepCatalog;
    private long parkGeneration;
    private RctVehiclePathSample[] vehiclePathSamples = [];
    private PeepSnapshot? peepSnapshot;
    private int activePeepEntityId = -1;
    private float rideCameraLookAheadDistanceNative;
    private bool peepRenderingEnabled = true;
    private long peepRenderRevision;

    public bool PeepRenderingEnabled {
        get => Volatile.Read(ref peepRenderingEnabled);
        set {
            lock (peepRenderSync) {
                if (peepRenderingEnabled == value) return;
                Volatile.Write(ref peepRenderingEnabled, value);
                peepRenderRevision++;
                if (!value) Volatile.Write(ref peepRenderSnapshot, null);
            }
        }
    }

    public VehicleSnapshotPair? VehicleSnapshots => Volatile.Read(ref vehicleSnapshots);
    public AudioSnapshot? Audio => Volatile.Read(ref audioSnapshot);
    public PeepRenderSnapshot? PeepRender => Volatile.Read(ref parkLoaded) ? Volatile.Read(ref peepRenderSnapshot) : null;
    public PeepPalette? PeepPalette => Volatile.Read(ref parkLoaded) ? Volatile.Read(ref peepPalette) : null;
    public ReadOnlyMemory<RctVehiclePathSample> VehiclePathSamples => Volatile.Read(ref vehiclePathSamples);
    public ushort? ActivePeepEntityId { get { var id = Volatile.Read(ref activePeepEntityId); return id < 0 ? null : (ushort)id; } }
    public PeepSnapshot? Peep => Volatile.Read(ref peepSnapshot);
    public float? GameTimeOfDayHours => Volatile.Read(ref parkLoaded) ? Volatile.Read(ref gameTimeOfDayHours) : null;
    public bool? IsPaused => Volatile.Read(ref parkLoaded) ? Volatile.Read(ref isPaused) : null;
    public ParkStatusSnapshot? ParkStatus => Volatile.Read(ref parkLoaded) ? Volatile.Read(ref parkStatus) : null;
    public Exception? SimulationFailure => Volatile.Read(ref simulationFailure);

    public float RideCameraLookAheadDistanceNative {
        get => Volatile.Read(ref rideCameraLookAheadDistanceNative);
        set => Volatile.Write(ref rideCameraLookAheadDistanceNative, value);
    }


    public SimulationBridge(string libraryPath, string openRCT2Path)
    {
        worker = new Thread(() => WorkerLoop(libraryPath, openRCT2Path)) {
            Name = "OpenRCT2 worker",
            IsBackground = true,
        };

        worker.Start();

        try {
            started.Task.GetAwaiter().GetResult();
        }
        catch {
            worker.Join();
            throw;
        }
    }

    internal Task<ParkSnapshot> LoadParkAsync(string savePath, ParkLoadProgress progress)
    {
        var completion = new TaskCompletionSource<ParkSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);

        lock (sync) {
            ObjectDisposedException.ThrowIf(isDisposed, this);

            requests.Add(openRCT2 => {
                try {
                    var                    task = progress.BeginTask(ParkLoadPhase.Native, 0, 10, "Loading park file...");

                    Volatile.Write(ref parkLoaded, false);
                    Volatile.Write(ref parkStatus, null);
                    Volatile.Write(ref vehicleSnapshots, null);
                    Volatile.Write(ref audioSnapshot, null);
                    Volatile.Write(ref peepRenderSnapshot, null);
                    Volatile.Write(ref peepPalette, null);
                    peepCatalog = null;
                    Volatile.Write(ref vehiclePathSamples, []);
                    Volatile.Write(ref peepSnapshot, null);
                    Volatile.Write(ref activePeepEntityId, -1);
                    Volatile.Write(ref simulationFailure, null);
                    openRCT2.LoadPark(savePath);

                    task.Complete();
                    task = progress.BeginTask(ParkLoadPhase.Native, 1, 10, "Reading park surface data...");
                    var (width, height) = openRCT2.GetDimensions();
                    if (width <= 0 || height <= 0 || (long)width * height > int.MaxValue)
                        throw new InvalidOperationException($"OpenRCT2 returned invalid map dimensions {width}x{height}.");

                    var surfaceData = new RctTileSurfaceData[checked(width * height)];
                    openRCT2.CopySurfaceData(surfaceData);

                    task.Complete();
                    task = progress.BeginTask(ParkLoadPhase.Native, 2, 10, "Reading path data...");
                    var pathCount = openRCT2.GetPathCount();
                    if (pathCount > int.MaxValue)
                        throw new InvalidOperationException($"OpenRCT2 returned too many path elements: {pathCount}.");

                    var pathData = new RctTilePathData[(int)pathCount];
                    openRCT2.CopyPathData(pathData);
                    var objectIdentities = openRCT2.ReadObjectIdentities();

                    task.Complete();
                    task = progress.BeginTask(ParkLoadPhase.Native, 3, 10, "Reading tree scenery data...");
                    var treeCount = openRCT2.GetTreeCount();
                    if (treeCount > int.MaxValue)
                        throw new InvalidOperationException($"OpenRCT2 returned too many tree scenery elements: {treeCount}.");

                    var treeData = new RctTreeSceneryData[(int)treeCount];
                    openRCT2.CopyTreeData(treeData);

                    task.Complete();
                    task = progress.BeginTask(ParkLoadPhase.Native, 4, 10, "Reading small scenery data...");
                    var smallSceneryCount = openRCT2.GetSmallSceneryCount();
                    if (smallSceneryCount > int.MaxValue)
                        throw new InvalidOperationException($"OpenRCT2 returned too many small scenery elements: {smallSceneryCount}.");

                    var smallSceneryData = new RctSmallSceneryData[(int)smallSceneryCount];
                    openRCT2.CopySmallSceneryData(smallSceneryData);

                    task.Complete();
                    task = progress.BeginTask(ParkLoadPhase.Native, 5, 10, "Reading wall scenery data...");
                    var wallSceneryCount = openRCT2.GetWallSceneryCount();
                    if (wallSceneryCount > int.MaxValue)
                        throw new InvalidOperationException($"OpenRCT2 returned too many wall scenery elements: {wallSceneryCount}.");

                    var wallSceneryData = new RctWallSceneryData[(int)wallSceneryCount];
                    openRCT2.CopyWallSceneryData(wallSceneryData);

                    task.Complete();
                    task = progress.BeginTask(ParkLoadPhase.Native, 6, 10, "Reading scenery and entrance clearance data...");
                    var obstacleCount = openRCT2.GetObstacleCount();
                    if (obstacleCount > int.MaxValue)
                        throw new InvalidOperationException($"OpenRCT2 returned too many obstacle elements: {obstacleCount}.");

                    var obstacleData = new RctTileObstacleData[(int)obstacleCount];
                    openRCT2.CopyObstacleData(obstacleData);

                    task.Complete();
                    task = progress.BeginTask(ParkLoadPhase.Native, 7, 10, "Reading ride track and palette data...");
                    var trackCount = openRCT2.GetTrackCount();
                    if (trackCount > int.MaxValue)
                        throw new InvalidOperationException($"OpenRCT2 returned too many monorail track elements: {trackCount}.");

                    var trackData = new RctTrackElementData[(int)trackCount];
                    openRCT2.CopyTrackData(trackData);

                    task.Complete();
                    task = progress.BeginTask(ParkLoadPhase.Native, 8, 10, "Reading ride entrance and exit tiles...");
                    var rideEntranceCount = openRCT2.GetRideEntranceCount();
                    if (rideEntranceCount > int.MaxValue)
                        throw new InvalidOperationException($"OpenRCT2 returned too many ride entrance and exit tiles: {rideEntranceCount}.");

                    var rideEntranceData = new RctRideEntranceData[(int)rideEntranceCount];
                    openRCT2.CopyRideEntranceData(rideEntranceData);

                    var paletteData = new RctPaletteEntry[256];
                    openRCT2.CopyPaletteData(paletteData);
                    var waterColour = openRCT2.ReadWaterColour();

                    Volatile.Write(ref isPaused, openRCT2.GetPauseState());
                    Volatile.Write(ref gameTimeOfDayHours, openRCT2.GetTimeOfDayHours());
                    Volatile.Write(ref parkStatus, openRCT2.GetParkStatus());
                    Volatile.Write(ref vehicleSnapshots, new VehicleSnapshotPair(null, ReadVehicleSnapshot(openRCT2)));
                    parkGeneration++;
                    if (PeepRenderingEnabled) PublishPeepRenderSnapshot(openRCT2);
                    PublishAudioSnapshot(openRCT2);
                    task.Complete();
                    task = progress.BeginTask(ParkLoadPhase.Native, 9, 10, "Reading native vehicle paths...");
                    Volatile.Write(ref vehiclePathSamples, openRCT2.ReadVehiclePathSamples());
                    Volatile.Write(ref parkLoaded, true);
                    task.Complete();
                    completion.TrySetResult(new ParkSnapshot(width, height, surfaceData, pathData, treeData, smallSceneryData, wallSceneryData, trackData, rideEntranceData, paletteData, waterColour, obstacleData, objectIdentities));
                }
                catch (Exception ex) {
                    completion.TrySetException(ex);
                }
            });
        }

        return completion.Task;
    }

    public Task<ushort> CreatePeepAsync(int x, int y, int z)
    {
        var completion = new TaskCompletionSource<ushort>(TaskCreationOptions.RunContinuationsAsynchronously);

        lock (sync) {
            ObjectDisposedException.ThrowIf(isDisposed, this);
            if (!Volatile.Read(ref parkLoaded)) {
                completion.TrySetException(new InvalidOperationException("No park is loaded."));
                return completion.Task;
            }

            requests.Add(openRCT2 => {
                try {
                    var entityId = openRCT2.CreatePeep(x, y, z);
                    Volatile.Write(ref activePeepEntityId, entityId);
                    Volatile.Write(ref peepSnapshot, ToPeepSnapshot(openRCT2.GetPeepData(entityId)));
                    completion.TrySetResult(entityId);
                }
                catch (Exception ex) {
                    completion.TrySetException(ex);
                }
            });
        }

        return completion.Task;
    }

    public void MovePeep(ushort entityId, int x, int y, int z, byte direction)
    {
        lock (sync) {
            ObjectDisposedException.ThrowIf(isDisposed, this);
            if (!Volatile.Read(ref parkLoaded) || Volatile.Read(ref activePeepEntityId) != entityId) return;

            requests.Add(openRCT2 => {
                try {
                    openRCT2.MovePeep(entityId, x, y, z, direction);
                    Volatile.Write(ref peepSnapshot, ToPeepSnapshot(openRCT2.GetPeepData(entityId)));
                }
                catch (Exception ex) {
                    Volatile.Write(ref simulationFailure, ex);
                }
            });
        }
    }

    public Task EnterRideAsync(ushort entityId, ushort rideId, byte stationIndex)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        lock (sync) {
            ObjectDisposedException.ThrowIf(isDisposed, this);
            if (!Volatile.Read(ref parkLoaded) || Volatile.Read(ref activePeepEntityId) != entityId) {
                completion.TrySetException(new InvalidOperationException("The Peep Mode guest is not active."));
                return completion.Task;
            }

            requests.Add(openRCT2 => {
                try {
                    openRCT2.EnterRide(entityId, rideId, stationIndex);
                    Volatile.Write(ref peepSnapshot, ToPeepSnapshot(openRCT2.GetPeepData(entityId)));
                    completion.TrySetResult();
                }
                catch (Exception ex) {
                    completion.TrySetException(ex);
                }
            });
        }

        return completion.Task;
    }

    public Task TakeControlPeepAsync(ushort entityId, int x, int y, int z, byte direction)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        lock (sync) {
            ObjectDisposedException.ThrowIf(isDisposed, this);
            if (!Volatile.Read(ref parkLoaded) || Volatile.Read(ref activePeepEntityId) != entityId) {
                completion.TrySetException(new InvalidOperationException("The Peep Mode guest is not active."));
                return completion.Task;
            }

            requests.Add(openRCT2 => {
                try {
                    openRCT2.TakeControlPeep(entityId, x, y, z, direction);
                    Volatile.Write(ref peepSnapshot, ToPeepSnapshot(openRCT2.GetPeepData(entityId)));
                    completion.TrySetResult();
                }
                catch (Exception ex) {
                    completion.TrySetException(ex);
                }
            });
        }

        return completion.Task;
    }

    public void ReleasePeep(ushort entityId)
    {
        lock (sync) {
            ObjectDisposedException.ThrowIf(isDisposed, this);
            if (Volatile.Read(ref activePeepEntityId) != entityId) return;

            requests.Add(openRCT2 => {
                try {
                    openRCT2.ReleasePeep(entityId);
                    Volatile.Write(ref activePeepEntityId, -1);
                    Volatile.Write(ref peepSnapshot, null);
                }
                catch (Exception ex) {
                    Volatile.Write(ref simulationFailure, ex);
                }
            });
        }
    }

    public void RemovePeep(ushort entityId)
    {
        lock (sync) {
            ObjectDisposedException.ThrowIf(isDisposed, this);
            if (Volatile.Read(ref activePeepEntityId) != entityId) return;

            requests.Add(openRCT2 => {
                try {
                    openRCT2.RemovePeep(entityId);
                    Volatile.Write(ref activePeepEntityId, -1);
                    Volatile.Write(ref peepSnapshot, null);
                }
                catch (Exception ex) {
                    Volatile.Write(ref simulationFailure, ex);
                }
            });
        }
    }

    public void TogglePause()
    {
        lock (sync) {
            ObjectDisposedException.ThrowIf(isDisposed, this);
            if (!Volatile.Read(ref parkLoaded)) return;

            requests.Add(openRCT2 => {
                try {
                    Volatile.Write(ref isPaused, openRCT2.TogglePause());
                }
                catch (Exception ex) {
                    Volatile.Write(ref simulationFailure, ex);
                }
            });
        }
    }

    private void WorkerLoop(string libraryPath, string openRCT2Path)
    {
        LibOpenRCT2? openRCT2 = null;

        try {
            openRCT2 = new LibOpenRCT2(libraryPath, openRCT2Path);

            started.TrySetResult();

            var updateInterval = Math.Max(1L, Stopwatch.Frequency / 40);
            long nextUpdate = 0;

            while (true) {
                var timeoutMilliseconds = Timeout.Infinite;

                if (Volatile.Read(ref parkLoaded)) {
                    var remaining = nextUpdate - Stopwatch.GetTimestamp();

                    timeoutMilliseconds = remaining <= 0
                        ? 0
                        : Math.Clamp((int)Math.Ceiling(remaining * 1000.0 / Stopwatch.Frequency), 1, 25);
                }

                if (requests.TryTake(out var request, timeoutMilliseconds))
                    request(openRCT2);
                else if (requests.IsCompleted)
                    break;

                if (!Volatile.Read(ref parkLoaded)) {
                    nextUpdate = 0;
                    continue;
                }

                var now = Stopwatch.GetTimestamp();
                if (nextUpdate == 0) {
                    nextUpdate = now + updateInterval;
                }
                else if (now >= nextUpdate) {
                    try {
                        openRCT2.AdvanceSimulation();

                        Volatile.Write(ref gameTimeOfDayHours, openRCT2.GetTimeOfDayHours());
                        Volatile.Write(ref parkStatus, openRCT2.GetParkStatus());
                        PublishVehicleSnapshot(openRCT2);
                        PublishAudioSnapshot(openRCT2);
                        if (PeepRenderingEnabled) PublishPeepRenderSnapshot(openRCT2);
                        PublishPeepSnapshot(openRCT2);
                        nextUpdate += updateInterval;

                        if (now - nextUpdate > updateInterval * 4)
                            nextUpdate = now + updateInterval;
                    }
                    catch (Exception ex) {
                        Volatile.Write(ref simulationFailure, ex);
                        Volatile.Write(ref vehicleSnapshots, null);
                        Volatile.Write(ref audioSnapshot, null);
                        Volatile.Write(ref peepRenderSnapshot, null);
                        Volatile.Write(ref peepPalette, null);
                        peepCatalog = null;
                        Volatile.Write(ref parkLoaded, false);
                        nextUpdate = 0;
                    }
                }
            }
        }
        catch (Exception ex) {
            started.TrySetException(ex);
        }
        finally {
            try {
                openRCT2?.Dispose();
            }
            catch (Exception ex) {
                shutdownException = ex;
            }
        }
    }

    private void PublishVehicleSnapshot(LibOpenRCT2 openRCT2)
    {
        var previous = Volatile.Read(ref vehicleSnapshots)?.Current;
        var current = ReadVehicleSnapshot(openRCT2);
        Volatile.Write(ref vehicleSnapshots, new VehicleSnapshotPair(previous, current));
    }

    private void PublishAudioSnapshot(LibOpenRCT2 openRCT2) =>
        Volatile.Write(ref audioSnapshot, new AudioSnapshot(parkGeneration, openRCT2.ReadVehicleAudio(), openRCT2.ReadRideAudio()));

    private void PublishPeepRenderSnapshot(LibOpenRCT2 openRCT2)
    {
        long revision;
        lock (peepRenderSync) {
            if (!peepRenderingEnabled) return;
            revision = peepRenderRevision;
        }
        if (Volatile.Read(ref peepPalette) is null) {
            var (colours, count, remaps, secondaryBaseRemap) = openRCT2.ReadPeepRenderPalette();
            Volatile.Write(ref peepPalette, new PeepPalette(parkGeneration, colours, count, remaps, secondaryBaseRemap));
        }
        var version = openRCT2.GetPeepRenderCatalogVersion();
        var snapshot = new PeepRenderSnapshot(parkGeneration, version, Stopwatch.GetTimestamp(), openRCT2.ReadPeepRenderData());
        lock (peepRenderSync) {
            if (peepRenderingEnabled && revision == peepRenderRevision)
                Volatile.Write(ref peepRenderSnapshot, snapshot);
        }
    }

    public Task<PeepSpriteCatalog> ReadPeepCatalogAsync(long generation)
    {
        var completion = new TaskCompletionSource<PeepSpriteCatalog>(TaskCreationOptions.RunContinuationsAsynchronously);

        lock (sync) {
            ObjectDisposedException.ThrowIf(isDisposed, this);

            requests.Add(openRCT2 => {
                try {
                    if (!Volatile.Read(ref parkLoaded) || parkGeneration != generation)
                        throw new InvalidOperationException("The park changed before its peep catalog was read.");
                    if (!PeepRenderingEnabled)
                        throw new OperationCanceledException("Peep rendering was disabled before the catalog was read.");

                    var (version, ids) = openRCT2.ReadPeepRenderCatalog();

                    if (Volatile.Read(ref peepRenderSnapshot)?.CatalogVersion != version)
                        PublishPeepRenderSnapshot(openRCT2);

                    if (peepCatalog is null || peepCatalog.ParkGeneration != generation || peepCatalog.CatalogVersion != version) {
                        var sprites = new PeepSprite[ids.Length];
                        for (var n = 0; n < ids.Length; n++) {
                            if (!PeepRenderingEnabled)
                                throw new OperationCanceledException("Peep rendering was disabled during catalog extraction.");
                            var (info, indices, coverage) = openRCT2.ReadPeepRenderSprite(ids[n]);
                            sprites[n] = new PeepSprite(ids[n], info.Width, info.Height, info.OffsetX, info.OffsetY, info.IsAccessory != 0, indices, coverage);
                        }

                        peepCatalog = new PeepSpriteCatalog(generation, version, sprites);
                    }

                    completion.TrySetResult(peepCatalog);
                }
                catch (Exception ex) {
                    completion.TrySetException(ex);
                }
            });
        }

        return completion.Task;
    }

    public Task<SoundAsset> ReadSoundAssetAsync(long generation, byte soundId) => RequestAudioAsset(generation, openRCT2 => {
        var (data, kind, index, modifier) = openRCT2.ReadSoundAsset(soundId);
        return new SoundAsset(data, kind, index, modifier);
    });

    public Task<byte[]> ReadMusicAssetAsync(long generation, ushort rideId, uint track) =>
        RequestAudioAsset(generation, openRCT2 => openRCT2.ReadMusicAsset(rideId, track));

    private Task<T> RequestAudioAsset<T>(long generation, Func<LibOpenRCT2, T> read)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);

        lock (sync) {
            ObjectDisposedException.ThrowIf(isDisposed, this);

            requests.Add(openRCT2 => {
                try {
                    if (!Volatile.Read(ref parkLoaded) || parkGeneration != generation)
                        throw new InvalidOperationException("The park changed before its audio asset was read.");
                    completion.TrySetResult(read(openRCT2));
                }
                catch (Exception ex) {
                    completion.TrySetException(ex);
                }
            });
        }

        return completion.Task;
    }

    private void PublishPeepSnapshot(LibOpenRCT2 openRCT2)
    {
        var entityId = Volatile.Read(ref activePeepEntityId);
        if (entityId < 0) return;

        try {
            Volatile.Write(ref peepSnapshot, ToPeepSnapshot(openRCT2.GetPeepData((ushort)entityId)));
        }
        catch (Exception ex) {
            Volatile.Write(ref simulationFailure, ex);
            Volatile.Write(ref peepSnapshot, null);
            Volatile.Write(ref activePeepEntityId, -1);
        }
    }

    private static PeepSnapshot ToPeepSnapshot(RctPeepData data) => new(
        data.EntityId, data.X, data.Y, data.Z, data.State, data.RideId,
        data.StationIndex, data.TrainIndex, data.CarIndex, data.SeatIndex, data.TrainHeadEntityId, data.VehicleEntityId);

    private VehicleSnapshot ReadVehicleSnapshot(LibOpenRCT2 openRCT2)
    {
        var count = openRCT2.GetVehicleCount();
        if (count > int.MaxValue)
            throw new InvalidOperationException($"OpenRCT2 returned too many positioned ride vehicles: {count}.");

        var vehicles = new RctVehicleData[(int)count];
        openRCT2.CopyVehicleData(vehicles);
        VehicleLookAheadSnapshot? lookAhead = null;
        var distance = RideCameraLookAheadDistanceNative;
        var peep = Peep;

        if (float.IsFinite(distance) && distance is > 0.0f and <= 128.0f
            && peep is not null && peep.EntityId == Volatile.Read(ref activePeepEntityId)
            && (NativePeepState)peep.State == NativePeepState.OnRide
            && openRCT2.TryGetVehicleLookAhead(peep.VehicleEntityId, distance, out var start, out var end, out var amount)) {
            lookAhead = new VehicleLookAheadSnapshot(peep.VehicleEntityId, distance, start, end, amount);
        }

        return new VehicleSnapshot(Stopwatch.GetTimestamp(), vehicles, lookAhead);
    }

    public void Dispose()
    {
        lock (sync) {
            if (isDisposed) return;

            isDisposed = true;
            requests.CompleteAdding();
        }

        worker.Join();
        requests.Dispose();
        if (shutdownException is not null)
            throw new InvalidOperationException("Failed to shut down OpenRCT2 on its worker thread.", shutdownException);
    }
}

internal enum NativePeepState : byte
{
    QueuingFront = 2,
    OnRide = 3,
    LeavingRide = 4,
    Walking = 5,
    Queuing = 6,
    EnteringRide = 7,
}
