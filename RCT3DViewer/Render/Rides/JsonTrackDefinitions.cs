using RCT3D.Interop.Models;
using RCT3D.Render.Rides.TrackDefinitions;
using RCT3D.Render.Rides.Tracks;

namespace RCT3D.Render.Rides;

internal static class JsonTrackDefinitions
{
    public static readonly JsonTrackDefinition MiniSteel = new("mini-steel-track.json", (_, lod) => MiniSteelTrack.BuildStructure(lod));
    public static readonly JsonTrackDefinition BoatHire = new("boat-hire-track.json");
    public static readonly JsonTrackDefinition MiniSuspended = new("mini-suspended-coaster-track.json");
    public static readonly JsonTrackDefinition SingleRail = new("single-rail-track.json");
    public static readonly JsonTrackDefinition SuspendedSwinging = new("suspended-swinging-track.json");
    public static readonly JsonTrackDefinition Heartline = new("heartline-twister-track.json");
    public static readonly JsonTrackDefinition Hybrid = new("hybrid-coaster-track.json");
    public static readonly JsonTrackDefinition MineRide = new("mine-ride-track.json", MineRideTrack.BuildStructure);
    public static readonly JsonTrackDefinition Spiral = new("spiral-roller-coaster-track.json", SpiralTrack.BuildStructure);
    public static readonly JsonTrackDefinition Steeplechase = new("steeplechase-track.json", SteeplechaseTrack.BuildStructure);
    public static readonly JsonTrackDefinition AirPoweredVertical = new("air-powered-vertical-track.json");
    public static readonly JsonTrackDefinition ArrowTubular = new("arrow-tubular-track.json", ArrowTubularTrack.BuildStructure);
    public static readonly JsonTrackDefinition Corkscrew = new(RideRailProfile.CorkscrewRollerCoasterFileName, ArrowTubularTrack.BuildStructure);
    public static readonly JsonTrackDefinition BoxSpine = new("box-spine-track.json");
    public static readonly JsonTrackDefinition Schwarzkopf = new("schwarzkopf-track.json");
    public static readonly JsonTrackDefinition SteelWildMouse = new("steel-wild-mouse-track.json");
    public static readonly JsonTrackDefinition MultiDimension = new("multi-dimension-track.json");
    public static readonly JsonTrackDefinition LogFlume = new("log-flume-track.json", LogFlumeTrack.BuildStructure);
    public static readonly JsonTrackDefinition MiniatureRailway = new("miniature-railway-track.json");
    public static readonly JsonTrackDefinition MineTrain = new("mine-train-track.json");
    public static readonly JsonTrackDefinition InvertedRollerCoaster = new("inverted-roller-coaster-track.json", InvertedRollerCoasterTrack.BuildStructure);
    public static readonly JsonTrackDefinition CompactInverted = new("compact-inverted-coaster-track.json", CompactInvertedCoasterTrack.BuildStructure);
    public static readonly JsonTrackDefinition VirginiaReel = new("virginia-reel-track.json");
    public static readonly JsonTrackDefinition StandUp = new("stand-up-track.json");
    public static readonly JsonTrackDefinition BobsleighTracked = new("bobsleigh-tracked-track.json");
    public static readonly JsonTrackDefinition BobsleighBedded = new("bobsleigh-bedded-track.json");
    public static readonly JsonTrackDefinition Wooden = new("wooden-track.json");
    public static readonly JsonTrackDefinition WoodenLoop = new("wooden-loop-track.json");
    public static readonly JsonTrackDefinition SideFriction = new("side-friction-track.json");
    public static readonly JsonTrackDefinition SideFrictionLoop = new("side-friction-loop-track.json");

    public static JsonTrackDefinition SelectBobsleigh(RctTrackElementData track) =>
        track.HasChainLift != 0 || track.Part.IsStationPlatform() ? BobsleighTracked : BobsleighBedded;

    public static JsonTrackDefinition SelectWooden(RctTrackElementData track) =>
        track.Part.IsLoop() ? WoodenLoop : Wooden;

    public static JsonTrackDefinition SelectSideFriction(RctTrackElementData track) =>
        track.Part.IsLoop() ? SideFrictionLoop : SideFriction;
}
