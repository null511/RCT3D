using System.Runtime.InteropServices;

namespace RCT3D.Interop.Models;

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct RctTrackElementData
{
    public int TileX;
    public int TileY;
    public RctTrackElementType Part;
    public byte Sequence;
    public byte Direction;
    public byte BaseHeight;
    public byte MainPaletteIndex;
    public byte AdditionalPaletteIndex;
    public byte SupportPaletteIndex;
    public byte SequenceCount;
    public sbyte SequenceOffsetX;
    public sbyte SequenceOffsetY;
    public sbyte SequenceOffsetZ;
    public byte ClearanceHeight;
    public sbyte RotationBegin;
    public sbyte RotationEnd;
    public sbyte SplineZBegin;
    public sbyte SplineZEnd;
    public ushort RideId;
    public RctRideType RideType;
    public sbyte RollBegin;
    public sbyte RollEnd;
    public byte HasChainLift;
    public byte IsRidePlatformBase;
    public byte TunnelSideMask;
    public byte ConnectionSideMask;
    public byte IsShopOrFacility;
    public uint ObjectIdHash;
    public byte Invisible;
    // Unrotated native mask and raw wall style (0 brick, 1 hedge, 2 ice, 3 wood); zero for non-maze tracks.
    public ushort MazeEntry;
    public byte MazeStyle;
    public byte IsInvertedVariant;

    public bool IsInvisible => Invisible != 0;
}
