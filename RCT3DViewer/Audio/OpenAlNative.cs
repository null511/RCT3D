using System.Numerics;
using System.Runtime.InteropServices;

namespace RCT3D.Audio;

// Only the packaged OpenAL Soft library is loaded; no installation of OpenAL is required.
internal sealed unsafe class OpenAlNative : IDisposable
{
    private readonly delegate* unmanaged[Cdecl]<byte*, nint> _openDevice;
    private readonly delegate* unmanaged[Cdecl]<nint, byte> _closeDevice;
    private readonly delegate* unmanaged[Cdecl]<nint, int*, nint> _createContext;
    private readonly delegate* unmanaged[Cdecl]<nint, byte> _makeCurrent;
    private readonly delegate* unmanaged[Cdecl]<nint, void> _destroyContext;
    private readonly delegate* unmanaged[Cdecl]<int> _getError;
    private readonly delegate* unmanaged[Cdecl]<int, float, void> _listenerf;
    private readonly delegate* unmanaged[Cdecl]<int, float, float, float, void> _listener3f;
    private readonly delegate* unmanaged[Cdecl]<int, float*, void> _listenerfv;
    private readonly delegate* unmanaged[Cdecl]<int, uint*, void> _genSources, _deleteSources, _genBuffers, _deleteBuffers;
    private readonly delegate* unmanaged[Cdecl]<uint, int, float, void> _sourcef;
    private readonly delegate* unmanaged[Cdecl]<uint, int, float, float, float, void> _source3f;
    private readonly delegate* unmanaged[Cdecl]<uint, int, int*, void> _getSourcei;
    private readonly delegate* unmanaged[Cdecl]<uint, void> _play, _pause, _stop;
    private readonly delegate* unmanaged[Cdecl]<uint, int, uint*, void> _queue, _unqueue;
    private readonly delegate* unmanaged[Cdecl]<uint, int, void*, int, int, void> _bufferData;

    private nint _library, _device, _context;


    public OpenAlNative()
    {
        if ((!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux()) || RuntimeInformation.ProcessArchitecture != Architecture.X64)
            throw new PlatformNotSupportedException("Audio is packaged for Windows x64 and Linux x64 only.");
        
        var name = OperatingSystem.IsWindows() ? "soft_oal.dll" : "libopenal.so";
        var rid = OperatingSystem.IsWindows() ? "win-x64" : "linux-x64";
        var root = AppContext.BaseDirectory;
        var path = Path.Combine(root, name);

        if (!File.Exists(path)) path = Path.Combine(root, "runtimes", rid, "native", name);

        if (!File.Exists(path)) throw new DllNotFoundException($"Packaged OpenAL Soft library is missing: {path}. Publish the {rid} native NuGet assets.");

        try {
            _library = NativeLibrary.Load(path);

            nint Get(string symbol) => NativeLibrary.GetExport(_library, symbol);

            _openDevice = (delegate* unmanaged[Cdecl]<byte*, nint>)Get("alcOpenDevice");
            _closeDevice = (delegate* unmanaged[Cdecl]<nint, byte>)Get("alcCloseDevice");
            _createContext = (delegate* unmanaged[Cdecl]<nint, int*, nint>)Get("alcCreateContext");
            var getProcAddress = (delegate* unmanaged[Cdecl]<nint, byte*, nint>)Get("alcGetProcAddress");
            _destroyContext = (delegate* unmanaged[Cdecl]<nint, void>)Get("alcDestroyContext");
            _getError = (delegate* unmanaged[Cdecl]<int>)Get("alGetError");
            _listenerf = (delegate* unmanaged[Cdecl]<int, float, void>)Get("alListenerf");
            _listener3f = (delegate* unmanaged[Cdecl]<int, float, float, float, void>)Get("alListener3f");
            _listenerfv = (delegate* unmanaged[Cdecl]<int, float*, void>)Get("alListenerfv");
            _genSources = (delegate* unmanaged[Cdecl]<int, uint*, void>)Get("alGenSources");
            _deleteSources = (delegate* unmanaged[Cdecl]<int, uint*, void>)Get("alDeleteSources");
            _genBuffers = (delegate* unmanaged[Cdecl]<int, uint*, void>)Get("alGenBuffers");
            _deleteBuffers = (delegate* unmanaged[Cdecl]<int, uint*, void>)Get("alDeleteBuffers");
            _sourcef = (delegate* unmanaged[Cdecl]<uint, int, float, void>)Get("alSourcef");
            _source3f = (delegate* unmanaged[Cdecl]<uint, int, float, float, float, void>)Get("alSource3f");
            _getSourcei = (delegate* unmanaged[Cdecl]<uint, int, int*, void>)Get("alGetSourcei");
            _play = (delegate* unmanaged[Cdecl]<uint, void>)Get("alSourcePlay");
            _pause = (delegate* unmanaged[Cdecl]<uint, void>)Get("alSourcePause");
            _stop = (delegate* unmanaged[Cdecl]<uint, void>)Get("alSourceStop");
            _queue = (delegate* unmanaged[Cdecl]<uint, int, uint*, void>)Get("alSourceQueueBuffers");
            _unqueue = (delegate* unmanaged[Cdecl]<uint, int, uint*, void>)Get("alSourceUnqueueBuffers");
            _bufferData = (delegate* unmanaged[Cdecl]<uint, int, void*, int, int, void>)Get("alBufferData");
            _device = _openDevice(null);

            if (_device == 0) throw new InvalidOperationException("OpenAL Soft could not open the default playback device.");

            var functionName = "alcSetThreadContext\0"u8;
            fixed (byte* p = functionName) _makeCurrent = (delegate* unmanaged[Cdecl]<nint, byte>)getProcAddress(_device, p);
            if (_makeCurrent == null) throw new NotSupportedException("OpenAL Soft does not provide thread-local contexts.");
            
            _context = _createContext(_device, null);
            if (_context == 0 || _makeCurrent(_context) == 0) throw new InvalidOperationException("OpenAL Soft could not create or activate a playback context.");
        }
        catch {
            Dispose();
            throw;
        }
    }

    public void Check(string operation)
    {
        var error = _getError();
        if (error != 0) throw new InvalidOperationException($"OpenAL {operation} failed (0x{error:X}).");
    }

    public void Listener(Vector3 position, Vector3 forward, Vector3 up, float gain)
    {
        _listener3f(0x1004, position.X, position.Y, position.Z);

        var orientation = stackalloc float[] {
            forward.X, forward.Y, forward.Z,
            up.X, up.Y, up.Z,
        };

        _listenerfv(0x100F, orientation);
        _listenerf(0x100A, gain);
        Check("listener update");
    }

    public uint GenSource()
    {
        uint id;
        _genSources(1, &id);
        Check("source allocation");
        return id;
    }

    public uint GenBuffer()
    {
        uint id;
        _genBuffers(1, &id);
        Check("buffer allocation");
        return id;
    }

    public void DeleteSource(uint id)
    {
        if (id != 0) _deleteSources(1, &id);
    }

    public void DeleteBuffer(uint id)
    {
        if (id != 0) _deleteBuffers(1, &id);
    }

    public void Configure(uint id, AudioSourceParameters p)
    {
        _source3f(id, 0x1004, p.Position.X, p.Position.Y, p.Position.Z);
        _sourcef(id, 0x100A, p.Gain);
        _sourcef(id, 0x1003, p.Pitch);
        _sourcef(id, 0x1020, p.ReferenceDistance);
        _sourcef(id, 0x1023, p.MaxDistance);
        _sourcef(id, 0x1021, p.Rolloff);
        Check("source update");
    }

    public void Play(uint id)
    {
        _play(id);
        Check("play");
    }

    public void Pause(uint id)
    {
        _pause(id);
        Check("pause");
    }
    
    public void Stop(uint id) => _stop(id);

    public int Get(uint id, int property)
    {
        int value;
        _getSourcei(id, property, &value);
        Check("source query");
        return value;
    }

    public void Queue(uint source, uint buffer)
    {
        _queue(source, 1, &buffer);
        Check("queue");
    }

    public uint Unqueue(uint source)
    {
        uint buffer;
        _unqueue(source, 1, &buffer);
        Check("unqueue");
        return buffer;
    }
    
    public void Buffer(uint buffer, short[] samples, int count, int sampleRate)
    {
        fixed (short* p = samples) _bufferData(buffer, 0x1101, p, count * sizeof(short), sampleRate);
        Check("buffer upload");
    }

    public void Dispose()
    {
        if (_context != 0) {
            _makeCurrent(0);
            _destroyContext(_context);
            _context = 0;
        }

        if (_device != 0) {
            _closeDevice(_device);
            _device = 0;
        }

        if (_library != 0) {
            NativeLibrary.Free(_library);
            _library = 0;
        }
    }
}
