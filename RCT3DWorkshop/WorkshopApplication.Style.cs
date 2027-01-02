using ImGuiNET;
using System.Numerics;

namespace RCT3D.Workshop;

internal sealed partial class WorkshopApplication
{
    private static void ApplyWorkshopStyle()
    {
        ImGui.StyleColorsDark();
        var style = ImGui.GetStyle();
        style.WindowPadding = new Vector2(14, 14);
        style.FramePadding = new Vector2(8, 5);
        style.ItemSpacing = new Vector2(8, 8);
        style.ItemInnerSpacing = new Vector2(6, 4);
        style.CellPadding = new Vector2(8, 5);
        style.WindowRounding = 6;
        style.ChildRounding = 4;
        style.FrameRounding = 3;
        style.PopupRounding = 6;
        style.ScrollbarRounding = 4;
        style.GrabRounding = 3;
        style.WindowBorderSize = 1;
        style.ChildBorderSize = 1;
        style.FrameBorderSize = 0;
        style.PopupBorderSize = 1;
        style.ScrollbarSize = 12;
        style.GrabMinSize = 10;
        var colors = style.Colors;
        colors[(int)ImGuiCol.Text] = new Vector4(0.9f, 0.92f, 0.95f, 1);
        colors[(int)ImGuiCol.TextDisabled] = new Vector4(0.52f, 0.57f, 0.64f, 1);
        colors[(int)ImGuiCol.WindowBg] = new Vector4(0.08f, 0.095f, 0.12f, 1);
        colors[(int)ImGuiCol.ChildBg] = new Vector4(0.105f, 0.12f, 0.15f, 1);
        colors[(int)ImGuiCol.PopupBg] = new Vector4(0.12f, 0.14f, 0.175f, 1);
        colors[(int)ImGuiCol.Border] = new Vector4(0.25f, 0.29f, 0.35f, 0.6f);
        colors[(int)ImGuiCol.FrameBg] = new Vector4(0.17f, 0.195f, 0.24f, 1);
        colors[(int)ImGuiCol.FrameBgHovered] = new Vector4(0.23f, 0.285f, 0.35f, 1);
        colors[(int)ImGuiCol.FrameBgActive] = new Vector4(0.24f, 0.35f, 0.45f, 1);
        colors[(int)ImGuiCol.MenuBarBg] = new Vector4(0.12f, 0.14f, 0.175f, 1);
        colors[(int)ImGuiCol.Button] = new Vector4(0.19f, 0.26f, 0.34f, 1);
        colors[(int)ImGuiCol.ButtonHovered] = new Vector4(0.24f, 0.38f, 0.5f, 1);
        colors[(int)ImGuiCol.ButtonActive] = new Vector4(0.2f, 0.45f, 0.62f, 1);
        colors[(int)ImGuiCol.Header] = new Vector4(0.19f, 0.3f, 0.4f, 1);
        colors[(int)ImGuiCol.HeaderHovered] = new Vector4(0.24f, 0.38f, 0.5f, 1);
        colors[(int)ImGuiCol.HeaderActive] = new Vector4(0.2f, 0.45f, 0.62f, 1);
        colors[(int)ImGuiCol.CheckMark] = new Vector4(0.4f, 0.75f, 0.95f, 1);
        colors[(int)ImGuiCol.SliderGrab] = new Vector4(0.35f, 0.65f, 0.85f, 1);
        colors[(int)ImGuiCol.SliderGrabActive] = new Vector4(0.5f, 0.8f, 1, 1);
        colors[(int)ImGuiCol.Separator] = colors[(int)ImGuiCol.Border];
        colors[(int)ImGuiCol.ResizeGrip] = new Vector4(0.35f, 0.65f, 0.85f, 0.2f);
        colors[(int)ImGuiCol.TextSelectedBg] = new Vector4(0.3f, 0.6f, 0.85f, 0.4f);
        colors[(int)ImGuiCol.ModalWindowDimBg] = new Vector4(0.02f, 0.03f, 0.05f, 0.7f);
    }
}
