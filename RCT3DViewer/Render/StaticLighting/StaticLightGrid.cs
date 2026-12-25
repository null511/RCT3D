using Serilog;
using System.Numerics;
using System.Runtime.InteropServices;

namespace RCT3D.Render.StaticLighting;

internal static class StaticLightGrid
{
    private const float BinSize = 2 * WorldUnits.TileSize;
    private const int MaxLightsPerBin = 16;
    private const float LookupBias = 0.02f;
    private const int MaxGridBytes = 128 * 1024 * 1024;

    public static StaticLightData Build(IReadOnlyList<StaticPointLight> lights)
    {
        if (lights.Count == 0) return new StaticLightData(default, [], [], []);
        var min = new Vector3(float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity);
        foreach (var light in lights) {
            var extent = new Vector3(light.Range + LookupBias);
            min = Vector3.Min(min, light.Position - extent);
            max = Vector3.Max(max, light.Position + extent);
        }

        static int Cell(float value) => checked((int)MathF.Floor(value / BinSize));
        var ox = Cell(min.X);
        var oy = Cell(min.Y);
        var oz = Cell(min.Z);
        var nx = checked(Cell(max.X) - ox + 1);
        var ny = checked(Cell(max.Y) - oy + 1);
        var nz = checked(Cell(max.Z) - oz + 1);
        if (Cell(max.X) == int.MaxValue || Cell(max.Y) == int.MaxValue || Cell(max.Z) == int.MaxValue)
            throw new InvalidOperationException("Static light grid coordinates exceed the supported range.");
        var binCount = checked(nx * ny * nz);
        var baseSize = checked((long)Marshal.SizeOf<StaticLightGridParameters>()
            + (long)binCount * Marshal.SizeOf<StaticLightBin>()
            + (long)lights.Count * Marshal.SizeOf<StaticGpuLight>());
        if (baseSize > MaxGridBytes)
            throw new InvalidOperationException("Static light grid exceeds the supported storage buffer size.");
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
                if (list.Count == MaxLightsPerBin) {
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
        if (affectedBins.Count != 0)
            Log.Warning("Static light bin cap excluded {LightCount} distinct lights from {BinCount} bins ({AssignmentCount} excluded assignments)",
                excluded.Count, affectedBins.Count, excludedAssignments);

        if (baseSize + (long)totalIndices * sizeof(uint) > MaxGridBytes)
            throw new InvalidOperationException("Static light indices exceed the supported storage buffer size.");
        var parameters = new StaticLightGridParameters(new Vector4(ox * BinSize, oy * BinSize, oz * BinSize, 1f / BinSize),
            (uint)nx, (uint)ny, (uint)nz, LookupBias);
        var gpuLights = new StaticGpuLight[lights.Count];
        for (var i = 0; i < lights.Count; i++) {
            var light = lights[i];
            gpuLights[i] = new StaticGpuLight(light.Position, light.Range, light.Color);
        }
        var headers = new StaticLightBin[binCount];
        var indices = new uint[totalIndices];
        var cursor = 0;
        foreach (var (bin, list) in bins) {
            headers[bin] = new StaticLightBin((uint)cursor, (uint)list.Count);
            foreach (var entry in list) indices[cursor++] = (uint)entry.Index;
        }
        return new StaticLightData(parameters, headers, gpuLights, indices);
    }
}
