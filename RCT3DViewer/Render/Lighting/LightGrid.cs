using System.Numerics;
using System.Runtime.InteropServices;
using Serilog;

namespace RCT3D.Render.Lighting;

internal static class LightGrid
{
    private const float LookupBias = 0.02f;
    private const float BinSize = 2 * WorldUnits.TileSize;
    private const int MaxGridBytes = 128 * 1024 * 1024;

    public static LightGridParameters CreateDomain(Vector3 min, Vector3 max)
    {
        var ox = Cell(min.X);
        var oy = Cell(min.Y);
        var oz = Cell(min.Z);
        return new LightGridParameters(new Vector4(ox * BinSize, oy * BinSize, oz * BinSize, 1f / BinSize),
            checked((uint)(Cell(max.X) - ox + 1)), checked((uint)(Cell(max.Y) - oy + 1)),
            checked((uint)(Cell(max.Z) - oz + 1)), LookupBias);
    }

    public static LightGridParameters Expand(LightGridParameters grid, IReadOnlyList<PointLight> lights)
    {
        if (lights.Count == 0) return grid;
        var min = new Vector3(float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity);
        foreach (var light in lights) {
            if (!float.IsFinite(light.Position.X) || !float.IsFinite(light.Position.Y) || !float.IsFinite(light.Position.Z)
                || !float.IsFinite(light.Range) || light.Range <= 0 || !float.IsFinite(light.Range * light.Range))
                throw new InvalidDataException("Point light position and positive range must be finite.");
            var extent = new Vector3(light.Range + LookupBias);
            min = Vector3.Min(min, light.Position - extent);
            max = Vector3.Max(max, light.Position + extent);
        }

        var required = CreateDomain(min, max);
        if (grid.Width == 0 || grid.Height == 0 || grid.Depth == 0) return required;
        var origin = new Vector3(grid.OriginAndInverseBinSize.X, grid.OriginAndInverseBinSize.Y, grid.OriginAndInverseBinSize.Z);
        var last = origin + new Vector3(grid.Width - 1, grid.Height - 1, grid.Depth - 1) * BinSize;
        var requiredOrigin = new Vector3(required.OriginAndInverseBinSize.X, required.OriginAndInverseBinSize.Y, required.OriginAndInverseBinSize.Z);
        var requiredLast = requiredOrigin + new Vector3(required.Width - 1, required.Height - 1, required.Depth - 1) * BinSize;
        if (requiredOrigin.X >= origin.X && requiredOrigin.Y >= origin.Y && requiredOrigin.Z >= origin.Z
            && requiredLast.X <= last.X && requiredLast.Y <= last.Y && requiredLast.Z <= last.Z) return grid;

        // Leave headroom so a moving emitter does not force static re-binning at every cell boundary.
        return CreateDomain(Vector3.Min(origin, requiredOrigin - new Vector3(4 * BinSize)),
            Vector3.Max(last, requiredLast + new Vector3(4 * BinSize)));
    }

    private static int Cell(float value)
    {
        var cell = checked((int)MathF.Floor(value / BinSize));
        if (cell == int.MaxValue) throw new InvalidOperationException("Light grid coordinates exceed the supported range.");
        return cell;
    }

    public static LightData Build(IReadOnlyList<PointLight> lights, LightGridParameters? grid, int maxLightsPerBin, bool logOverflow)
    {
        if (maxLightsPerBin <= 0) throw new ArgumentOutOfRangeException(nameof(maxLightsPerBin));
        var parameters = grid ?? Expand(default, lights);
        if (parameters.Width == 0 || parameters.Height == 0 || parameters.Depth == 0)
            return new LightData(parameters, [], [], []);
        var ox = Cell(parameters.OriginAndInverseBinSize.X);
        var oy = Cell(parameters.OriginAndInverseBinSize.Y);
        var oz = Cell(parameters.OriginAndInverseBinSize.Z);
        var nx = checked((int)parameters.Width);
        var ny = checked((int)parameters.Height);
        var nz = checked((int)parameters.Depth);
        var binCount = checked(nx * ny * nz);
        var baseSize = checked((long)Marshal.SizeOf<LightGridParameters>()
            + (long)binCount * Marshal.SizeOf<LightBin>()
            + (long)lights.Count * Marshal.SizeOf<GpuLight>());

        if (baseSize > MaxGridBytes)
            throw new InvalidOperationException("Point light grid exceeds the supported storage buffer size.");

        var bins = new Dictionary<int, List<(int Index, float Distance)>>();
        var excluded = new HashSet<int>();
        var affectedBins = new HashSet<int>();
        long excludedAssignments = 0;

        for (var index = 0; index < lights.Count; index++) {
            var light = lights[index];
            var radius = light.Range + LookupBias;
            var extent = new Vector3(radius);
            var low = light.Position - extent;
            var high = light.Position + extent;

            for (var z = Cell(low.Z); z <= Cell(high.Z); z++)
            for (var y = Cell(low.Y); y <= Cell(high.Y); y++)
            for (var x = Cell(low.X); x <= Cell(high.X); x++) {
                var bmin = new Vector3(x, y, z) * BinSize;
                var closest = Vector3.Clamp(light.Position, bmin, bmin + new Vector3(BinSize));
                if (Vector3.DistanceSquared(closest, light.Position) > radius * radius) continue;

                var bin = checked(((z - oz) * ny + (y - oy)) * nx + x - ox);
                if (!bins.TryGetValue(bin, out var list)) bins.Add(bin, list = []);

                var center = bmin + new Vector3(BinSize * 0.5f);
                var candidate = (Index: index, Distance: Vector3.DistanceSquared(center, light.Position));
                var insert = list.FindIndex(entry => candidate.Distance < entry.Distance
                    || (candidate.Distance == entry.Distance && candidate.Index < entry.Index));

                if (insert < 0) insert = list.Count;

                if (list.Count == maxLightsPerBin) {
                    affectedBins.Add(bin);
                    excludedAssignments++;
                    if (insert == list.Count) {
                        excluded.Add(index);
                        continue;
                    }
                    excluded.Add(list[^1].Index);
                    list.RemoveAt(list.Count - 1);
                }

                list.Insert(insert, candidate);
            }
        }

        var totalIndices = 0;
        foreach (var list in bins.Values)
            totalIndices = checked(totalIndices + list.Count);

        if (logOverflow && affectedBins.Count != 0)
            Log.Warning("Point light bin cap {Cap} excluded {LightCount} distinct lights from {BinCount} bins ({AssignmentCount} excluded assignments)",
                maxLightsPerBin, excluded.Count, affectedBins.Count, excludedAssignments);

        if (baseSize + (long)totalIndices * sizeof(uint) > MaxGridBytes)
            throw new InvalidOperationException("Point light indices exceed the supported storage buffer size.");

        var gpuLights = new GpuLight[lights.Count];
        for (var i = 0; i < lights.Count; i++) {
            var light = lights[i];
            gpuLights[i] = new GpuLight(light.Position, light.Range, light.Color);
        }

        var headers = new LightBin[binCount];
        var indices = new uint[totalIndices];
        var cursor = 0;
        foreach (var (bin, list) in bins) {
            headers[bin] = new LightBin((uint)cursor, (uint)list.Count);
            foreach (var entry in list) indices[cursor++] = (uint)entry.Index;
        }

        return new LightData(parameters, headers, gpuLights, indices) { Overflowed = affectedBins.Count != 0 };
    }
}
