using RCT3D.Interop.Models;
using RCT3D.Simulation;
using System.Runtime.InteropServices;
using System.Text;

namespace RCT3D.Interop;

public sealed unsafe class LibOpenRCT2 : IDisposable
{
    private const string LibName = "libopenrct2";
    private const uint ExpectedAbiVersion = 70;
    private const int DateTextCapacity = 1024;
    private const int StatusTextCapacity = 1024;
    private const int ExpectedTrackElementDataSize = 45;
    private const int ExpectedPeepDataSize = 26;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate uint GetAbiVersionDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int InitializeDelegate(byte* openRCT2Path, out IntPtr context);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int LoadParkDelegate(IntPtr context, byte* parkPath);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetMapDimensionsDelegate(IntPtr context, int* width, int* height);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int CopySurfaceDataDelegate(IntPtr context, RctTileSurfaceData* output, ulong capacity);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetPathCountDelegate(IntPtr context, out ulong count);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int CopyPathDataDelegate(IntPtr context, RctTilePathData* output, ulong capacity);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int CopyObjectIdentitiesDelegate(IntPtr context, byte* output, ulong capacity, out ulong requiredCapacity);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetTreeCountDelegate(IntPtr context, out ulong count);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int CopyTreeDataDelegate(IntPtr context, RctTreeSceneryData* output, ulong capacity);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetSmallSceneryCountDelegate(IntPtr context, out ulong count);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int CopySmallSceneryDataDelegate(IntPtr context, RctSmallSceneryData* output, ulong capacity);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetWallSceneryCountDelegate(IntPtr context, out ulong count);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int CopyWallSceneryDataDelegate(IntPtr context, RctWallSceneryData* output, ulong capacity);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetObstacleCountDelegate(IntPtr context, out ulong count);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int CopyObstacleDataDelegate(IntPtr context, RctTileObstacleData* output, ulong capacity);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetTrackCountDelegate(IntPtr context, out ulong count);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int CopyTrackDataDelegate(IntPtr context, RctTrackElementData* output, ulong capacity);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetRideEntranceCountDelegate(IntPtr context, out ulong count);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int CopyRideEntranceDataDelegate(IntPtr context, RctRideEntranceData* output, ulong capacity);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int CopyPaletteDataDelegate(IntPtr context, RctPaletteEntry* output, ulong capacity);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int CopyPeepRenderSecondaryBaseRemapDelegate(IntPtr context, byte* output, ulong capacity);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int PeepRenderCatalogDelegate(IntPtr context, uint* ids, ulong capacity, out ulong count, out ulong version);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int PeepRenderRemapsDelegate(IntPtr context, byte* output, ulong capacity, out uint colourCount);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int PeepRenderSpriteDelegate(IntPtr context, uint id, out RctPeepRenderSpriteInfo info, byte* indices, byte* coverage, ulong capacity);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int CopyPeepRenderDataDelegate(IntPtr context, RctPeepRenderData* output, ulong capacity);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int AdvanceSimulationDelegate(IntPtr context);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int PauseStateDelegate(IntPtr context, int* isPaused);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetTimeOfDayHoursDelegate(IntPtr context, float* hours);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetParkStatusDelegate(IntPtr context, RctParkStatus* output,
        byte* dateText, uint dateCapacity, out uint dateLength,
        byte* moneyText, uint moneyCapacity, out uint moneyLength,
        byte* temperatureText, uint temperatureCapacity, out uint temperatureLength);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetVehicleCountDelegate(IntPtr context, out ulong count);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int CopyVehicleDataDelegate(IntPtr context, RctVehicleData* output, ulong capacity);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int CopyVehicleAudioDelegate(IntPtr context, RctVehicleAudio* output, ulong capacity);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int CopyRideAudioDelegate(IntPtr context, RctRideAudio* output, ulong capacity);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ReadMusicAssetDelegate(IntPtr context, ushort rideId, uint track, ulong offset,
        byte* output, ulong capacity, out ulong totalSize, out ulong bytesRead);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ReadSoundAssetDelegate(IntPtr context, byte soundId, ulong offset, byte* output, ulong capacity,
        out ulong totalSize, out ulong bytesRead, out uint kind, out uint sampleIndex, out int modifier);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int CopyVehiclePathSamplesDelegate(IntPtr context, RctVehiclePathSample* output, ulong capacity);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetVehicleLookAheadDelegate(IntPtr context, ushort entityId, float distance,
        out RctVehiclePathSample start, out RctVehiclePathSample end, out float amount, out int available);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int CreatePeepDelegate(IntPtr context, int x, int y, int z, out ushort entityId);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int MovePeepDelegate(IntPtr context, ushort entityId, int x, int y, int z, byte direction);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int TakeControlPeepDelegate(IntPtr context, ushort entityId, int x, int y, int z, byte direction);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ReleasePeepDelegate(IntPtr context, ushort entityId);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int EnterRideDelegate(IntPtr context, ushort entityId, ushort rideId, byte stationIndex);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetPeepDataDelegate(IntPtr context, ushort entityId, RctPeepData* output);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int RemovePeepDelegate(IntPtr context, ushort entityId);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr GetLastErrorDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ShutdownDelegate(IntPtr context);

    private readonly IntPtr _nativeHandle;
    private readonly LoadParkDelegate _loadPark;
    private readonly GetMapDimensionsDelegate _getMapDimensions;
    private readonly CopySurfaceDataDelegate _copySurfaceData;
    private readonly GetPathCountDelegate _getPathCount;
    private readonly CopyPathDataDelegate _copyPathData;
    private readonly CopyObjectIdentitiesDelegate _copyObjectIdentities;
    private readonly GetTreeCountDelegate _getTreeCount;
    private readonly CopyTreeDataDelegate _copyTreeData;
    private readonly GetSmallSceneryCountDelegate _getSmallSceneryCount;
    private readonly CopySmallSceneryDataDelegate _copySmallSceneryData;
    private readonly GetWallSceneryCountDelegate _getWallSceneryCount;
    private readonly CopyWallSceneryDataDelegate _copyWallSceneryData;
    private readonly GetObstacleCountDelegate _getObstacleCount;
    private readonly CopyObstacleDataDelegate _copyObstacleData;
    private readonly GetTrackCountDelegate _getTrackCount;
    private readonly CopyTrackDataDelegate _copyTrackData;
    private readonly GetRideEntranceCountDelegate _getRideEntranceCount;
    private readonly CopyRideEntranceDataDelegate _copyRideEntranceData;
    private readonly CopyPaletteDataDelegate _copyPaletteData;
    private readonly CopyPaletteDataDelegate _copyWaterColour;
    private readonly CopyPaletteDataDelegate _copyPeepRenderPalette;
    private readonly CopyPeepRenderSecondaryBaseRemapDelegate _copyPeepRenderSecondaryBaseRemap;
    private readonly PeepRenderCatalogDelegate _getPeepRenderCatalog;
    private readonly PeepRenderRemapsDelegate _copyPeepRenderRemaps;
    private readonly PeepRenderSpriteDelegate _copyPeepRenderSprite;
    private readonly GetVehicleCountDelegate _getPeepRenderCount;
    private readonly CopyPeepRenderDataDelegate _copyPeepRenderData;
    private readonly AdvanceSimulationDelegate _advanceSimulation;
    private readonly PauseStateDelegate _getPauseState;
    private readonly PauseStateDelegate _togglePause;
    private readonly GetTimeOfDayHoursDelegate _getTimeOfDayHours;
    private readonly GetParkStatusDelegate _getParkStatus;
    private readonly GetVehicleCountDelegate _getVehicleCount;
    private readonly CopyVehicleDataDelegate _copyVehicleData;
    private readonly CopyVehicleAudioDelegate _copyVehicleAudio;
    private readonly GetVehicleCountDelegate _getRideAudioCount;
    private readonly CopyRideAudioDelegate _copyRideAudio;
    private readonly ReadMusicAssetDelegate _readMusicAsset;
    private readonly ReadSoundAssetDelegate _readSoundAsset;
    private readonly GetVehicleCountDelegate _getVehiclePathSampleCount;
    private readonly CopyVehiclePathSamplesDelegate _copyVehiclePathSamples;
    private readonly GetVehicleLookAheadDelegate _getVehicleLookAhead;
    private readonly CreatePeepDelegate _createPeep;
    private readonly MovePeepDelegate _movePeep;
    private readonly TakeControlPeepDelegate _takeControlPeep;
    private readonly ReleasePeepDelegate _releasePeep;
    private readonly EnterRideDelegate _enterRide;
    private readonly GetPeepDataDelegate _getPeepData;
    private readonly RemovePeepDelegate _removePeep;
    private readonly GetLastErrorDelegate _getLastError;
    private readonly ShutdownDelegate _shutdown;
    private readonly string _libraryPath;

    private IntPtr _context;
    private bool _disposed;

    public static string DefaultLibraryPath => Path.Combine(AppContext.BaseDirectory,
        LibName + (OperatingSystem.IsWindows() ? ".dll" : OperatingSystem.IsLinux() ? ".so" : ".dylib"));


    public LibOpenRCT2(string libraryPath, string openRCT2Path)
    {
        var trackElementDataSize = Marshal.SizeOf<RctTrackElementData>();
        if (trackElementDataSize != ExpectedTrackElementDataSize
            || Marshal.OffsetOf<RctTrackElementData>(nameof(RctTrackElementData.ObjectIdHash)).ToInt32() != 36
            || Marshal.OffsetOf<RctTrackElementData>(nameof(RctTrackElementData.Invisible)).ToInt32() != 40
            || Marshal.OffsetOf<RctTrackElementData>(nameof(RctTrackElementData.MazeEntry)).ToInt32() != 41
            || Marshal.OffsetOf<RctTrackElementData>(nameof(RctTrackElementData.MazeStyle)).ToInt32() != 43
            || Marshal.OffsetOf<RctTrackElementData>(nameof(RctTrackElementData.IsInvertedVariant)).ToInt32() != 44)
            throw new InvalidOperationException($"Managed track element data has an invalid layout for adapter ABI {ExpectedAbiVersion}; expected {ExpectedTrackElementDataSize} bytes, ObjectIdHash at offset 36, Invisible at offset 40, MazeEntry at offset 41, MazeStyle at offset 43, and IsInvertedVariant at offset 44.");

        var peepDataSize = Marshal.SizeOf<RctPeepData>();
        if (peepDataSize != ExpectedPeepDataSize)
            throw new InvalidOperationException($"Managed peep data has size {peepDataSize}; expected {ExpectedPeepDataSize} bytes for adapter ABI {ExpectedAbiVersion}.");

        _libraryPath = Path.GetFullPath(libraryPath);
        if (!NativeLoader.TryLoadNativeLibrary(_libraryPath, out _nativeHandle, out var error))
            throw new InvalidOperationException(error);

        try {
            var getAbiVersion = Bind<GetAbiVersionDelegate>("rct3d_openrct2_get_abi_version");
            var version = getAbiVersion();

            if (version != ExpectedAbiVersion)
                throw new InvalidOperationException($"Unsupported OpenRCT2 adapter ABI version {version}; expected {ExpectedAbiVersion}. Loaded library: '{_libraryPath}'.");
            
            if (Marshal.SizeOf<RctTileSurfaceData>() != 20
                || Marshal.OffsetOf<RctTileSurfaceData>(nameof(RctTileSurfaceData.SurfacePaletteIndex)).ToInt32() != 18
                || Marshal.OffsetOf<RctTileSurfaceData>(nameof(RctTileSurfaceData.ParkFences)).ToInt32() != 19)
                throw new InvalidOperationException("RCTTileSurfaceData must be 20 bytes with SurfacePaletteIndex at offset 18 and ParkFences at offset 19 to match the OpenRCT2 adapter ABI.");

            if (Marshal.SizeOf<RctTilePathData>() != 29)
                throw new InvalidOperationException("RCTTilePathData must be 29 bytes to match the OpenRCT2 adapter ABI.");

            if (Marshal.SizeOf<RctTreeSceneryData>() != 20)
                throw new InvalidOperationException("RCTTreeSceneryData must be 20 bytes to match the OpenRCT2 adapter ABI.");
            if (Marshal.SizeOf<RctSmallSceneryData>() != 20)
                throw new InvalidOperationException("RCTSmallSceneryData must be 20 bytes to match the OpenRCT2 adapter ABI.");
            if (Marshal.SizeOf<RctWallSceneryData>() != 20)
                throw new InvalidOperationException("RCTWallSceneryData must be 20 bytes to match the OpenRCT2 adapter ABI.");

            if (Marshal.SizeOf<RctTileObstacleData>() != 17
                || Marshal.OffsetOf<RctTileObstacleData>(nameof(RctTileObstacleData.SupportZ)).ToInt32() != 13)
                throw new InvalidOperationException("RCTTileObstacleData must be 17 bytes with SupportZ at offset 13 to match the OpenRCT2 adapter ABI.");

            if (Marshal.SizeOf<RctVehicleData>() != 72
                || Marshal.OffsetOf<RctVehicleData>(nameof(RctVehicleData.BodyPaletteIndex)).ToInt32() != 19
                || Marshal.OffsetOf<RctVehicleData>(nameof(RctVehicleData.TrimPaletteIndex)).ToInt32() != 55
                || Marshal.OffsetOf<RctVehicleData>(nameof(RctVehicleData.ObjectIdHash)).ToInt32() != 60
                || Marshal.OffsetOf<RctVehicleData>(nameof(RctVehicleData.RotationFrameMask)).ToInt32() != 66
                || Marshal.OffsetOf<RctVehicleData>(nameof(RctVehicleData.SpinPosition)).ToInt32() != 68
                || Marshal.OffsetOf<RctVehicleData>(nameof(RctVehicleData.HasIndependentSpin)).ToInt32() != 69
                || Marshal.OffsetOf<RctVehicleData>(nameof(RctVehicleData.IsReversed)).ToInt32() != 70
                || Marshal.OffsetOf<RctVehicleData>(nameof(RctVehicleData.TertiaryPaletteIndex)).ToInt32() != 71)
                throw new InvalidOperationException("RCTVehicleData must match the 72-byte OpenRCT2 adapter ABI layout.");

            if (Marshal.SizeOf<RctRideEntranceData>() != 19
                || Marshal.OffsetOf<RctRideEntranceData>(nameof(RctRideEntranceData.StationObjectIdHash)).ToInt32() != 15)
                throw new InvalidOperationException("RCTRideEntranceData must match the 19-byte OpenRCT2 adapter ABI layout.");

            if (Marshal.SizeOf<RctPaletteEntry>() != 4)
                throw new InvalidOperationException("RCTPaletteEntry must be 4 bytes to match the OpenRCT2 adapter ABI.");
            if (Marshal.SizeOf<RctParkStatus>() != 37)
                throw new InvalidOperationException("RCTParkStatus must be 37 bytes to match the OpenRCT2 adapter ABI.");
            if (Marshal.SizeOf<RctVehicleAudio>() != 30 || Marshal.SizeOf<RctRideAudio>() != 56
                || Marshal.OffsetOf<RctRideAudio>(nameof(RctRideAudio.MusicStoppedByBreakdown)).ToInt32() != 55)
                throw new InvalidOperationException("Managed audio snapshots do not match the OpenRCT2 adapter ABI.");

            var initialize = Bind<InitializeDelegate>("rct3d_openrct2_initialize");
            if (Marshal.SizeOf<RctPeepRenderData>() != 50 || Marshal.SizeOf<RctPeepRenderSpriteInfo>() != 9)
                throw new InvalidOperationException("Managed peep render data does not match the OpenRCT2 adapter ABI.");
            if (Marshal.SizeOf<RctVehiclePathSample>() != 48
                || Marshal.OffsetOf<RctVehiclePathSample>(nameof(RctVehiclePathSample.TrackLocationX)).ToInt32() != 28)
                throw new InvalidOperationException("RCTVehiclePathSample must match the 48-byte OpenRCT2 adapter ABI layout.");

            _loadPark = Bind<LoadParkDelegate>("rct3d_openrct2_load_park");
            _getMapDimensions = Bind<GetMapDimensionsDelegate>("rct3d_openrct2_get_map_dimensions");
            _copySurfaceData = Bind<CopySurfaceDataDelegate>("rct3d_openrct2_copy_surface_data");
            _getPathCount = Bind<GetPathCountDelegate>("rct3d_openrct2_get_path_count");
            _copyPathData = Bind<CopyPathDataDelegate>("rct3d_openrct2_copy_path_data");
            _copyObjectIdentities = Bind<CopyObjectIdentitiesDelegate>("rct3d_openrct2_copy_object_identities");
            _getTreeCount = Bind<GetTreeCountDelegate>("rct3d_openrct2_get_tree_count");
            _copyTreeData = Bind<CopyTreeDataDelegate>("rct3d_openrct2_copy_tree_data");
            _getSmallSceneryCount = Bind<GetSmallSceneryCountDelegate>("rct3d_openrct2_get_small_scenery_count");
            _copySmallSceneryData = Bind<CopySmallSceneryDataDelegate>("rct3d_openrct2_copy_small_scenery_data");
            _getWallSceneryCount = Bind<GetWallSceneryCountDelegate>("rct3d_openrct2_get_wall_scenery_count");
            _copyWallSceneryData = Bind<CopyWallSceneryDataDelegate>("rct3d_openrct2_copy_wall_scenery_data");
            _getObstacleCount = Bind<GetObstacleCountDelegate>("rct3d_openrct2_get_obstacle_count");
            _copyObstacleData = Bind<CopyObstacleDataDelegate>("rct3d_openrct2_copy_obstacle_data");
            _getTrackCount = Bind<GetTrackCountDelegate>("rct3d_openrct2_get_track_count");
            _copyTrackData = Bind<CopyTrackDataDelegate>("rct3d_openrct2_copy_track_data");
            _getRideEntranceCount = Bind<GetRideEntranceCountDelegate>("rct3d_openrct2_get_ride_entrance_count");
            _copyRideEntranceData = Bind<CopyRideEntranceDataDelegate>("rct3d_openrct2_copy_ride_entrance_data");
            _copyPaletteData = Bind<CopyPaletteDataDelegate>("rct3d_openrct2_copy_palette_data");
            _copyWaterColour = Bind<CopyPaletteDataDelegate>("rct3d_openrct2_copy_water_colour");
            _copyPeepRenderPalette = Bind<CopyPaletteDataDelegate>("rct3d_openrct2_copy_peep_render_palette");
            _copyPeepRenderSecondaryBaseRemap = Bind<CopyPeepRenderSecondaryBaseRemapDelegate>("rct3d_openrct2_copy_peep_render_secondary_base_remap");
            _getPeepRenderCatalog = Bind<PeepRenderCatalogDelegate>("rct3d_openrct2_get_peep_render_catalog");
            _copyPeepRenderRemaps = Bind<PeepRenderRemapsDelegate>("rct3d_openrct2_copy_peep_render_remaps");
            _copyPeepRenderSprite = Bind<PeepRenderSpriteDelegate>("rct3d_openrct2_copy_peep_render_sprite");
            _getPeepRenderCount = Bind<GetVehicleCountDelegate>("rct3d_openrct2_get_peep_render_count");
            _copyPeepRenderData = Bind<CopyPeepRenderDataDelegate>("rct3d_openrct2_copy_peep_render_data");
            _advanceSimulation = Bind<AdvanceSimulationDelegate>("rct3d_openrct2_advance_simulation");
            _getPauseState = Bind<PauseStateDelegate>("rct3d_openrct2_get_pause_state");
            _togglePause = Bind<PauseStateDelegate>("rct3d_openrct2_toggle_pause");
            _getTimeOfDayHours = Bind<GetTimeOfDayHoursDelegate>("rct3d_openrct2_get_time_of_day_hours");
            _getParkStatus = Bind<GetParkStatusDelegate>("rct3d_openrct2_get_park_status");
            _getVehicleCount = Bind<GetVehicleCountDelegate>("rct3d_openrct2_get_vehicle_count");
            _copyVehicleData = Bind<CopyVehicleDataDelegate>("rct3d_openrct2_copy_vehicle_data");
            _copyVehicleAudio = Bind<CopyVehicleAudioDelegate>("rct3d_openrct2_copy_vehicle_audio");
            _getRideAudioCount = Bind<GetVehicleCountDelegate>("rct3d_openrct2_get_ride_audio_count");
            _copyRideAudio = Bind<CopyRideAudioDelegate>("rct3d_openrct2_copy_ride_audio");
            _readMusicAsset = Bind<ReadMusicAssetDelegate>("rct3d_openrct2_read_music_asset");
            _readSoundAsset = Bind<ReadSoundAssetDelegate>("rct3d_openrct2_read_sound_asset");
            _getVehiclePathSampleCount = Bind<GetVehicleCountDelegate>("rct3d_openrct2_get_vehicle_path_sample_count");
            _copyVehiclePathSamples = Bind<CopyVehiclePathSamplesDelegate>("rct3d_openrct2_copy_vehicle_path_samples");
            _getVehicleLookAhead = Bind<GetVehicleLookAheadDelegate>("rct3d_openrct2_get_vehicle_look_ahead");
            _createPeep = Bind<CreatePeepDelegate>("rct3d_openrct2_create_peep");
            _movePeep = Bind<MovePeepDelegate>("rct3d_openrct2_move_peep");
            _takeControlPeep = Bind<TakeControlPeepDelegate>("rct3d_openrct2_take_control_peep");
            _releasePeep = Bind<ReleasePeepDelegate>("rct3d_openrct2_release_peep");
            _enterRide = Bind<EnterRideDelegate>("rct3d_openrct2_enter_ride");
            _getPeepData = Bind<GetPeepDataDelegate>("rct3d_openrct2_get_peep_data");
            _removePeep = Bind<RemovePeepDelegate>("rct3d_openrct2_remove_peep");
            _getLastError = Bind<GetLastErrorDelegate>("rct3d_openrct2_get_last_error");
            _shutdown = Bind<ShutdownDelegate>("rct3d_openrct2_shutdown");

            var openRCT2PathUtf8 = Encoding.UTF8.GetBytes(openRCT2Path + '\0');

            fixed (byte* openRCT2PathPointer = openRCT2PathUtf8) {
                var status = initialize(openRCT2PathPointer, out var context);
                ThrowIfFailed(status);
                _context = context;
            }
        }
        catch {
            NativeLibrary.Free(_nativeHandle);
            throw;
        }
    }

    public void LoadPark(string parkPath)
    {
        var pathUtf8 = Encoding.UTF8.GetBytes(parkPath + '\0');

        fixed (byte* pathPointer = pathUtf8)
            ThrowIfFailed(_loadPark(_context, pathPointer));
    }

    public (int Width, int Height) GetDimensions()
    {
        int width = 0;
        int height = 0;
        ThrowIfFailed(_getMapDimensions(_context, &width, &height));
        return (width, height);
    }

    public void CopySurfaceData(Span<RctTileSurfaceData> output)
    {
        fixed (RctTileSurfaceData* pointer = output)
            ThrowIfFailed(_copySurfaceData(_context, pointer, (ulong)output.Length));
    }

    public ulong GetPathCount()
    {
        ThrowIfFailed(_getPathCount(_context, out var count));
        return count;
    }

    public void CopyPathData(Span<RctTilePathData> output)
    {
        fixed (RctTilePathData* pointer = output)
            ThrowIfFailed(_copyPathData(_context, pointer, (ulong)output.Length));
    }

    public ObjectIdentityCatalog ReadObjectIdentities()
    {
        ThrowIfFailed(_copyObjectIdentities(_context, null, 0, out var required));
        if (required == 0 || required > int.MaxValue)
            throw new InvalidDataException($"OpenRCT2 returned invalid object identity catalog size {required}.");
        var buffer = new byte[(int)required];
        ulong copied;
        fixed (byte* pointer = buffer)
            ThrowIfFailed(_copyObjectIdentities(_context, pointer, required, out copied));
        if (copied != required || buffer[^1] != 0)
            throw new InvalidDataException("OpenRCT2 object identity catalog size or terminator changed during copying.");
        return ObjectIdentityCatalog.Parse(buffer.AsSpan(0, buffer.Length - 1));
    }

    public ulong GetTreeCount()
    {
        ThrowIfFailed(_getTreeCount(_context, out var count));
        return count;
    }

    public void CopyTreeData(Span<RctTreeSceneryData> output)
    {
        fixed (RctTreeSceneryData* pointer = output)
            ThrowIfFailed(_copyTreeData(_context, pointer, (ulong)output.Length));
    }

    public ulong GetSmallSceneryCount()
    {
        ThrowIfFailed(_getSmallSceneryCount(_context, out var count));
        return count;
    }

    public void CopySmallSceneryData(Span<RctSmallSceneryData> output)
    {
        fixed (RctSmallSceneryData* pointer = output)
            ThrowIfFailed(_copySmallSceneryData(_context, pointer, (ulong)output.Length));
    }

    public ulong GetWallSceneryCount()
    {
        ThrowIfFailed(_getWallSceneryCount(_context, out var count));
        return count;
    }

    public void CopyWallSceneryData(Span<RctWallSceneryData> output)
    {
        fixed (RctWallSceneryData* pointer = output)
            ThrowIfFailed(_copyWallSceneryData(_context, pointer, (ulong)output.Length));
    }

    public ulong GetObstacleCount()
    {
        ThrowIfFailed(_getObstacleCount(_context, out var count));
        return count;
    }

    public void CopyObstacleData(Span<RctTileObstacleData> output)
    {
        fixed (RctTileObstacleData* pointer = output)
            ThrowIfFailed(_copyObstacleData(_context, pointer, (ulong)output.Length));
    }

    public ulong GetTrackCount()
    {
        ThrowIfFailed(_getTrackCount(_context, out var count));
        return count;
    }

    public void CopyTrackData(Span<RctTrackElementData> output)
    {
        fixed (RctTrackElementData* pointer = output)
            ThrowIfFailed(_copyTrackData(_context, pointer, (ulong)output.Length));
    }

    public ulong GetRideEntranceCount()
    {
        ThrowIfFailed(_getRideEntranceCount(_context, out var count));
        return count;
    }

    public void CopyRideEntranceData(Span<RctRideEntranceData> output)
    {
        fixed (RctRideEntranceData* pointer = output)
            ThrowIfFailed(_copyRideEntranceData(_context, pointer, (ulong)output.Length));
    }

    public void CopyPaletteData(Span<RctPaletteEntry> output)
    {
        fixed (RctPaletteEntry* pointer = output)
            ThrowIfFailed(_copyPaletteData(_context, pointer, (ulong)output.Length));
    }

    public RctPaletteEntry ReadWaterColour()
    {
        RctPaletteEntry colour = default;
        ThrowIfFailed(_copyWaterColour(_context, &colour, 1));
        return colour;
    }

    public (RctPaletteEntry[] Palette, int ColourCount, byte[] Remaps, byte[] SecondaryBaseRemap) ReadPeepRenderPalette()
    {
        var palette = new RctPaletteEntry[256];
        fixed (RctPaletteEntry* p = palette)
            ThrowIfFailed(_copyPeepRenderPalette(_context, p, 256));
        ThrowIfFailed(_copyPeepRenderRemaps(_context, null, 0, out var colourCount));
        var remaps = new byte[checked((int)colourCount * 256)];
        fixed (byte* p = remaps)
            ThrowIfFailed(_copyPeepRenderRemaps(_context, p, (ulong)remaps.Length, out _));
        var secondaryBaseRemap = new byte[256];
        fixed (byte* p = secondaryBaseRemap)
            ThrowIfFailed(_copyPeepRenderSecondaryBaseRemap(_context, p, 256));
        return (palette, (int)colourCount, remaps, secondaryBaseRemap);
    }

    public ulong GetPeepRenderCatalogVersion()
    {
        ThrowIfFailed(_getPeepRenderCatalog(_context, null, 0, out _, out var version));
        return version;
    }

    public (ulong Version, uint[] Ids) ReadPeepRenderCatalog()
    {
        ThrowIfFailed(_getPeepRenderCatalog(_context, null, 0, out var count, out var version));
        if (count > int.MaxValue) throw new InvalidOperationException("Peep sprite catalog is too large.");
        var ids = new uint[(int)count];
        if (count != 0) {
            ulong actual, actualVersion;
            fixed (uint* p = ids)
                ThrowIfFailed(_getPeepRenderCatalog(_context, p, count, out actual, out actualVersion));
            if (actual != count || actualVersion != version)
                throw new InvalidOperationException("Peep catalog changed during its read.");
        }
        return (version, ids);
    }

    public (RctPeepRenderSpriteInfo Info, byte[] Indices, byte[] Coverage) ReadPeepRenderSprite(uint id)
    {
        ThrowIfFailed(_copyPeepRenderSprite(_context, id, out var info, null, null, 0));
        var size = checked(info.Width * info.Height);
        var indices = new byte[size];
        var coverage = new byte[size];
        fixed (byte* i = indices)
        fixed (byte* c = coverage)
            ThrowIfFailed(_copyPeepRenderSprite(_context, id, out info, i, c, (ulong)size));
        return (info, indices, coverage);
    }

    public RctPeepRenderData[] ReadPeepRenderData()
    {
        ThrowIfFailed(_getPeepRenderCount(_context, out var count));
        if (count > int.MaxValue) throw new InvalidOperationException("Too many peep entities.");
        var result = new RctPeepRenderData[(int)count];
        fixed (RctPeepRenderData* p = result)
            ThrowIfFailed(_copyPeepRenderData(_context, p, count));
        return result;
    }

    public void AdvanceSimulation() => ThrowIfFailed(_advanceSimulation(_context));

    public RctVehiclePathSample[] ReadVehiclePathSamples()
    {
        ThrowIfFailed(_getVehiclePathSampleCount(_context, out var count));

        if (count > int.MaxValue)
            throw new InvalidOperationException($"OpenRCT2 returned too many vehicle path samples: {count}.");

        var samples = new RctVehiclePathSample[(int)count];

        fixed (RctVehiclePathSample* pointer = samples)
            ThrowIfFailed(_copyVehiclePathSamples(_context, pointer, count));

        return samples;
    }

    public bool TryGetVehicleLookAhead(ushort entityId, float nativeDistance,
        out RctVehiclePathSample start, out RctVehiclePathSample end, out float amount)
    {
        ThrowIfFailed(_getVehicleLookAhead(_context, entityId, nativeDistance, out start, out end, out amount, out var available));
        return available != 0;
    }

    public bool GetPauseState()
    {
        var isPaused = 0;
        ThrowIfFailed(_getPauseState(_context, &isPaused));
        return isPaused != 0;
    }

    public bool TogglePause()
    {
        var isPaused = 0;
        ThrowIfFailed(_togglePause(_context, &isPaused));
        return isPaused != 0;
    }

    public float GetTimeOfDayHours()
    {
        var hours = 0.0f;
        ThrowIfFailed(_getTimeOfDayHours(_context, &hours));
        return hours;
    }

    public ParkStatusSnapshot GetParkStatus()
    {
        RctParkStatus status = default;
        byte* dateBuffer = stackalloc byte[DateTextCapacity];
        byte* moneyBuffer = stackalloc byte[StatusTextCapacity];
        byte* temperatureBuffer = stackalloc byte[StatusTextCapacity];
        ThrowIfFailed(_getParkStatus(_context, &status,
            dateBuffer, DateTextCapacity, out var dateLength,
            moneyBuffer, StatusTextCapacity, out var moneyLength,
            temperatureBuffer, StatusTextCapacity, out var temperatureLength));

        return new ParkStatusSnapshot(status,
            DecodeStatusText(dateBuffer, dateLength, DateTextCapacity, "date"),
            DecodeStatusText(moneyBuffer, moneyLength, StatusTextCapacity, "currency"),
            DecodeStatusText(temperatureBuffer, temperatureLength, StatusTextCapacity, "temperature"));
    }

    private static string DecodeStatusText(byte* buffer, uint length, int capacity, string field)
    {
        if (length == 0 || length >= capacity || buffer[length] != 0)
            throw new InvalidOperationException($"OpenRCT2 returned an invalid localized park {field} length.");

        try {
            return new UTF8Encoding(false, true).GetString(new ReadOnlySpan<byte>(buffer, (int)length));
        }
        catch (DecoderFallbackException ex) {
            throw new InvalidOperationException($"OpenRCT2 returned invalid UTF-8 localized park {field} text.", ex);
        }
    }

    public ulong GetVehicleCount()
    {
        ThrowIfFailed(_getVehicleCount(_context, out var count));
        return count;
    }

    public void CopyVehicleData(Span<RctVehicleData> output)
    {
        fixed (RctVehicleData* pointer = output)
            ThrowIfFailed(_copyVehicleData(_context, pointer, (ulong)output.Length));
    }

    public RctVehicleAudio[] ReadVehicleAudio()
    {
        var count = GetVehicleCount();
        if (count > int.MaxValue) throw new InvalidOperationException($"Too many vehicle audio records: {count}.");
        var result = new RctVehicleAudio[(int)count];

        fixed (RctVehicleAudio* pointer = result)
            ThrowIfFailed(_copyVehicleAudio(_context, pointer, count));

        return result;
    }

    public RctRideAudio[] ReadRideAudio()
    {
        ThrowIfFailed(_getRideAudioCount(_context, out var count));
        if (count > int.MaxValue) throw new InvalidOperationException($"Too many ride audio records: {count}.");
        var result = new RctRideAudio[(int)count];

        fixed (RctRideAudio* pointer = result)
            ThrowIfFailed(_copyRideAudio(_context, pointer, count));

        return result;
    }

    public byte[] ReadMusicAsset(ushort rideId, uint track)
    {
        ThrowIfFailed(_readMusicAsset(_context, rideId, track, 0, null, 0, out var length, out _));
        if (length == 0 || length > Audio.AudioAsset.MaxEncodedBytes)
            throw new InvalidOperationException($"Invalid or oversized music asset: {length} bytes.");

        var data = new byte[(int)length];
        fixed (byte* pointer = data) {
            ThrowIfFailed(_readMusicAsset(_context, rideId, track, 0, pointer, length, out var actual, out var read));
            if (actual != length || read != length) throw new InvalidOperationException("Music asset changed while reading.");
        }

        return data;
    }

    public (byte[] Data, uint Kind, uint SampleIndex, int Modifier) ReadSoundAsset(byte soundId)
    {
        ThrowIfFailed(_readSoundAsset(_context, soundId, 0, null, 0, out var length, out _, out var kind, out var index, out var modifier));
        
        if (length == 0 || length > Audio.AudioAsset.MaxEncodedBytes)
            throw new InvalidOperationException($"Invalid or oversized sound asset: {length} bytes.");
        
        var data = new byte[(int)length];

        fixed (byte* pointer = data) {
            ThrowIfFailed(_readSoundAsset(_context, soundId, 0, pointer, length, out var actual, out var read, out var actualKind, out var actualIndex, out var actualModifier));
            if (actual != length || read != length || kind != actualKind || index != actualIndex || modifier != actualModifier)
                throw new InvalidOperationException("Sound asset changed while reading.");
        }

        return (data, kind, index, modifier);
    }

    public ushort CreatePeep(int x, int y, int z)
    {
        ThrowIfFailed(_createPeep(_context, x, y, z, out var entityId));
        return entityId;
    }

    public void MovePeep(ushort entityId, int x, int y, int z, byte direction) =>
        ThrowIfFailed(_movePeep(_context, entityId, x, y, z, direction));

    public void TakeControlPeep(ushort entityId, int x, int y, int z, byte direction) =>
        ThrowIfFailed(_takeControlPeep(_context, entityId, x, y, z, direction));

    public void ReleasePeep(ushort entityId) => ThrowIfFailed(_releasePeep(_context, entityId));

    public void EnterRide(ushort entityId, ushort rideId, byte stationIndex) =>
        ThrowIfFailed(_enterRide(_context, entityId, rideId, stationIndex));

    public RctPeepData GetPeepData(ushort entityId)
    {
        RctPeepData output = default;
        ThrowIfFailed(_getPeepData(_context, entityId, &output));
        return output;
    }

    public void RemovePeep(ushort entityId) => ThrowIfFailed(_removePeep(_context, entityId));

    private T Bind<T>(string name) where T : Delegate
    {
        if (!NativeLibrary.TryGetExport(_nativeHandle, name, out var address))
            throw new EntryPointNotFoundException($"The loaded {LibName} at '{_libraryPath}' does not export {name}; rebuild or select the ABI {ExpectedAbiVersion} adapter.");

        return Marshal.GetDelegateForFunctionPointer<T>(address);
    }

    private void ThrowIfFailed(int status)
    {
        if (status == 0) return;

        var errorPointer = _getLastError();
        var message = errorPointer == IntPtr.Zero ? "Unknown native error." : Marshal.PtrToStringUTF8(errorPointer);
        throw new InvalidOperationException($"OpenRCT2 adapter failed with status {status}: {message}");
    }

    public void Dispose()
    {
        if (_disposed) return;

        try {
            if (_context != IntPtr.Zero)
                ThrowIfFailed(_shutdown(_context));
        }
        finally {
            _context = IntPtr.Zero;
            _disposed = true;
            NativeLibrary.Free(_nativeHandle);
        }
    }
}
