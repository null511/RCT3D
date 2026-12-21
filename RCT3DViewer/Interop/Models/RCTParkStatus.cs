using System.Runtime.InteropServices;

namespace RCT3D.Interop.Models;

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct RctParkStatus
{
    public long Cash;
    public uint Guests;
    public int Year;
    public int Month;
    public int Day;
    public int Temperature;
    public ushort Rating;
    public ushort WeatherTimer;
    public byte NoMoney;
    public byte GuestChange;
    public byte Weather;
    public byte NextWeather;
    public byte WeatherGloom;
}
