using ImGuiNET;
using RCT3D.Render.Rides;
using System.Numerics;

namespace RCT3D.Workshop;

internal sealed partial class WorkshopApplication
{
    private void DrawAddBraceMeshPopup()
    {
        if (openBraceMeshPopup) {
            ImGui.OpenPopup("Add Mesh");
            openBraceMeshPopup = false;
        }

        if (!ImGui.BeginPopupModal("Add Mesh", ImGuiWindowFlags.AlwaysAutoResize)) return;

        ImGui.SetNextItemWidth(300);
        ImGui.InputText("Name", ref newBraceName, 256);
        var shapes = new[] { "Box", "Cylinder", "Cone" };
        ImGui.Combo("Shape", ref newBraceShape, shapes, shapes.Length);
        ImGui.InputFloat3("Size (X / Y / Z)", ref newBraceSize, "%.3f");
        ImGui.InputFloat3("Center (X / Y / Z)", ref newBracePosition, "%.3f");
        if (newBraceShape != 0) {
            ImGui.InputInt("Radial edges", ref newBraceEdges);
            ImGui.TextUnformatted("Radial shapes extend along local Y; X/Z set the diameters.");
        }
        var validSize = float.IsFinite(newBraceSize.X) && float.IsFinite(newBraceSize.Y) && float.IsFinite(newBraceSize.Z) &&
            newBraceSize.X >= 0.05f && newBraceSize.Y >= 0.05f && newBraceSize.Z >= 0.05f;
        var extent = Vector3.Abs(newBracePosition) + newBraceSize * 0.5f;
        var validBounds = float.IsFinite(extent.X) && float.IsFinite(extent.Y) && float.IsFinite(extent.Z) &&
            extent.X <= RailShape.MaximumOffset && extent.Y <= RailShape.MaximumOffset && extent.Z <= RailShape.MaximumOffset;
        var validEdges = newBraceShape == 0 || newBraceEdges is >= 3 and <= 64;
        if (!validSize) ImGui.TextUnformatted("Each size must be finite and at least 0.05.");
        if (!validBounds) ImGui.TextUnformatted($"The entire mesh must fit within +/-{RailShape.MaximumOffset} on each axis.");
        if (!validEdges) ImGui.TextUnformatted("Radial edges must be between 3 and 64.");
        var canInsert = editor == 1 && rideEditMode == 1 && rideDocument.Edited?.Braces is not null;
        ImGui.BeginDisabled(!validSize || !validBounds || !validEdges || !canInsert);
        if (ImGui.Button("Insert")) {
            TryFileOperation(() => {
                var mesh = newBraceShape == 0 ? CreateBraceBox(newBraceSize)
                    : CreateBraceRadial(newBraceSize, newBraceEdges, newBraceShape == 2);
                mesh.Name = string.IsNullOrWhiteSpace(newBraceName) ? null : newBraceName.Trim();
                foreach (var point in mesh.Vertices) {
                    point.X += newBracePosition.X;
                    point.Y += newBracePosition.Y;
                    point.Z += newBracePosition.Z;
                }
                mesh.Validate();
                var braces = rideDocument.Edited!.Braces!;
                braces.Meshes.Add(mesh);
                braceMeshIndex = braces.Meshes.Count - 1;
                braceVertexIndex = braceTriangleIndex = 0;
                ResetBraceSelection(mesh);
                rebuild = true;
                status = $"Inserted {shapes[newBraceShape]} mesh.";
                ImGui.CloseCurrentPopup();
            });
        }
        ImGui.EndDisabled();
        ImGui.SameLine();
        if (ImGui.Button("Cancel")) ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
    }

    private static BraceMesh CreateBraceRadial(Vector3 size, int edges, bool cone)
    {
        var mesh = new BraceMesh();
        var half = size * 0.5f;

        for (var ring = 0; ring < (cone ? 1 : 2); ring++) {
            for (var i = 0; i < edges; i++) {
                var angle = MathF.Tau * i / edges;
                mesh.Vertices.Add(new BracePoint {
                    X = MathF.Cos(angle) * half.X,
                    Y = ring == 0 ? -half.Y : half.Y,
                    Z = MathF.Sin(angle) * half.Z,
                });
            }
        }

        var bottom = mesh.Vertices.Count;
        mesh.Vertices.Add(new BracePoint { Y = -half.Y });

        var top = mesh.Vertices.Count;
        mesh.Vertices.Add(new BracePoint { Y = half.Y });

        for (var i = 0; i < edges; i++) {
            var next = (i + 1) % edges;
            mesh.Triangles.Add(new BraceTriangle { A = bottom, B = next, C = i });

            if (cone) {
                mesh.Triangles.Add(new BraceTriangle { A = i, B = next, C = top });
            }
            else {
                mesh.Triangles.Add(new BraceTriangle { A = i, B = next, C = edges + next });
                mesh.Triangles.Add(new BraceTriangle { A = i, B = edges + next, C = edges + i });
                mesh.Triangles.Add(new BraceTriangle { A = top, B = edges + i, C = edges + next });
            }
        }

        return mesh;
    }
}
