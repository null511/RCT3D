using ImGuiNET;
using RCT3D.Simulation;
using System.Numerics;

namespace RCT3D.Render.UI;

internal static class ParkStatusHud
{
    private const int GameMonthCount = 8;
    private static readonly string[] Weather = ["Sunny", "Partly cloudy", "Cloudy", "Rain", "Heavy rain", "Thunderstorm", "Snow", "Heavy snow", "Blizzard"];
    private static readonly string[] WeatherSprites = ["sunny", "partly-cloudy", "cloudy", "rain", "heavy-rain", "thunder", "snow", "heavy-snow", "blizzard"];
    
    private const ImGuiWindowFlags PanelFlags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove
        | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.AlwaysAutoResize;
    private const ImGuiWindowFlags InteractivePanelFlags = PanelFlags & ~ImGuiWindowFlags.NoInputs;


    public static bool ToolbarButton(UiSpriteAtlas? atlas, string spriteName, string label, bool pressed)
    {
        if (atlas is null)
            return ImGui.Button(label);

        if (pressed)
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.35f, 0.45f, 0.25f, 1.0f));

        var sprite = atlas[pressed ? $"{spriteName}-pressed" : spriteName];
        var size = sprite.Size;
        var clicked = ImGui.Button($"##{spriteName}", size);

        if (pressed)
            ImGui.PopStyleColor();

        var position = ImGui.GetItemRectMin() + sprite.Offset;
        ImGui.GetWindowDrawList().AddImage(atlas.TextureId, position, position + size, sprite.UvMin, sprite.UvMax);

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(label);

        return clicked;
    }

    private static void DrawSprite(UiSpriteAtlas atlas, string name, Vector2 bounds, Vector2 origin)
    {
        var sprite = atlas[name];
        var position = ImGui.GetCursorScreenPos() + origin + sprite.Offset;
        ImGui.GetWindowDrawList().AddImage(atlas.TextureId, position, position + sprite.Size, sprite.UvMin, sprite.UvMax);
        ImGui.Dummy(bounds);
    }

    public static (float Top, float Bottom) Draw(ParkStatusSnapshot? snapshot, string fps, bool showPerformanceOverlay, UiSpriteAtlas? atlas,
        Action openSkyWindow)
    {
        var viewport = ImGui.GetMainViewport();
        var top = viewport.Pos.Y;
        if (showPerformanceOverlay) {
            ImGui.SetNextWindowPos(viewport.Pos + new Vector2(viewport.Size.X - 5, 5), ImGuiCond.Always, new Vector2(1, 0));
            ImGui.SetNextWindowBgAlpha(0.75f);
            if (ImGui.Begin("Frame statistics", PanelFlags))
                ImGui.TextUnformatted(fps);
            top = Math.Min(viewport.Pos.Y + viewport.Size.Y, ImGui.GetWindowPos().Y + ImGui.GetWindowSize().Y + 5.0f);
            ImGui.End();
        }

        var bottom = viewport.Pos.Y + viewport.Size.Y;
        if (snapshot is null) return (top, bottom);
        var status = snapshot.Status;
        if ((uint)status.Month >= GameMonthCount || status.Day < 1 || status.Day > 31
            || status.Weather >= Weather.Length || status.NextWeather >= Weather.Length || status.GuestChange > 2)
            throw new InvalidOperationException("OpenRCT2 returned invalid park status values.");

        var money = snapshot.MoneyText;
        var trend = status.GuestChange switch { 1 => " (-)", 2 => " (+)", _ => "" };
        var guests = $"{status.Guests:N0} {(status.Guests == 1 ? "guest" : "guests")}{trend}";
        var padding = ImGui.GetStyle().WindowPadding.X;
        var ratingWidth = atlas is null ? 114.0f : 142.0f;
        var contentWidth = Math.Max(ratingWidth, ImGui.CalcTextSize(guests).X);
        if (status.NoMoney == 0)
            contentWidth = Math.Max(contentWidth, ImGui.CalcTextSize(money).X);
        contentWidth = Math.Min(contentWidth, Math.Max(0, viewport.Size.X - 2 * padding));

        ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0.29f, 0.39f, 0.22f, 0.95f));
        ImGui.SetNextWindowPos(viewport.Pos + new Vector2(0, viewport.Size.Y), ImGuiCond.Always, new Vector2(0, 1));
        ImGui.SetNextWindowSize(new Vector2(contentWidth + 2 * padding, 0), ImGuiCond.Always);
        if (ImGui.Begin("Park status", PanelFlags)) {
            if (status.NoMoney == 0) {
                ImGui.SetCursorPosX(padding + Math.Max(0, (contentWidth - ImGui.CalcTextSize(money).X) / 2));
                if (status.Cash < 0)
                    ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(1.0f, 0.25f, 0.25f, 1.0f));
                ImGui.TextUnformatted(money);
                if (status.Cash < 0)
                    ImGui.PopStyleColor();
            }
            ImGui.SetCursorPosX(padding + Math.Max(0, (contentWidth - ImGui.CalcTextSize(guests).X) / 2));
            ImGui.TextUnformatted(guests);
            var factor = Math.Max(10, ((status.Rating / 4) * 263) / 256);
            ImGui.SetCursorPosX(padding + Math.Max(0, (contentWidth - ratingWidth) / 2));
            if (atlas is not null) {
                DrawSprite(atlas, "rating-low", new Vector2(14, 10), Vector2.Zero);
                ImGui.SameLine(0, 0);
            }
            ImGui.PushStyleColor(ImGuiCol.FrameBg, new Vector4(0.13f, 0.22f, 0.10f, 1.0f));
            ImGui.PushStyleColor(ImGuiCol.PlotHistogram, new Vector4(0.28f, 0.69f, 0.15f, 1.0f));
            ImGui.ProgressBar(Math.Clamp(factor / 255.0f, 0, 1), new Vector2(114, 10), string.Empty);
            ImGui.PopStyleColor(2);
            if (atlas is not null) {
                ImGui.SameLine(0, 0);
                DrawSprite(atlas, "rating-high", new Vector2(14, 10), Vector2.Zero);
            }
        }
        ImGui.End();

        ImGui.SetNextWindowPos(viewport.Pos + viewport.Size, ImGuiCond.Always, new Vector2(1, 1));
        if (ImGui.Begin("Date and weather", InteractivePanelFlags)) {
            ImGui.TextUnformatted(snapshot.DateText);
            ImGui.TextUnformatted(snapshot.TemperatureText);
            ImGui.SameLine();
            if (atlas is null)
                ImGui.TextUnformatted(Weather[status.Weather]);
            else
                DrawSprite(atlas, WeatherSprites[status.Weather], new Vector2(27, 19), Vector2.Zero);
            if (status.Weather != status.NextWeather && status.WeatherTimer < 960) {
                ImGui.SameLine();
                if (atlas is null)
                    ImGui.TextUnformatted($"Next: {Weather[status.NextWeather]}");
                else {
                    DrawSprite(atlas, "next", new Vector2(13, 19), new Vector2(0, 5));
                    ImGui.SameLine(0, 0);
                    DrawSprite(atlas, WeatherSprites[status.NextWeather], new Vector2(27, 19), Vector2.Zero);
                }
            }
            if (ImGui.IsWindowHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                openSkyWindow();
        }
        bottom = Math.Max(viewport.Pos.Y, ImGui.GetWindowPos().Y - 5.0f);
        ImGui.End();
        ImGui.PopStyleColor();
        return (top, bottom);
    }
}
