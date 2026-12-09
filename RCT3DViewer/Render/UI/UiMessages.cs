using ImGuiNET;
using System.Numerics;

namespace RCT3D.Render.UI;

internal static class UiMessages
{
    public static void ConstrainWindowToViewport()
    {
        var size = ImGui.GetMainViewport().WorkSize * 0.9f;
        ImGui.SetNextWindowSizeConstraints(Vector2.Zero, Vector2.Max(size, Vector2.One));
    }

    public static void TextWrapped(string text)
    {
        var style = ImGui.GetStyle();
        var availableWidth = ImGui.GetMainViewport().WorkSize.X * 0.9f - 2.0f * style.WindowPadding.X - style.ScrollbarSize;
        var wrapWidth = Math.Max(1.0f, Math.Min(480.0f, availableWidth));
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + wrapWidth);
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
    }

    public static void DrawError(string title, ref bool open, string message)
    {
        if (!open) return;

        ConstrainWindowToViewport();
        if (ImGui.Begin(title, ref open, ImGuiWindowFlags.AlwaysAutoResize)) {
            TextWrapped(message);
            if (ImGui.Button("OK"))
                open = false;
        }
        ImGui.End();
    }
}
