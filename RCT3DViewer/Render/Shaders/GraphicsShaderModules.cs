using System.Runtime.InteropServices;
using Silk.NET.Vulkan;

namespace RCT3D.Render.Shaders;

internal sealed unsafe class GraphicsShaderModules : IDisposable
{
    private readonly VulkanDeviceContext context;

    public ShaderModule Vertex { get; private set; }
    public ShaderModule Fragment { get; private set; }
    public IntPtr EntryPoint { get; private set; }

    public GraphicsShaderModules(VulkanDeviceContext context, string vertexPath, string fragmentPath)
    {
        this.context = context;
        try {
            Vertex = Create(context.Shaders.Get(vertexPath), vertexPath);
            Fragment = Create(context.Shaders.Get(fragmentPath), fragmentPath);
            EntryPoint = Marshal.StringToHGlobalAnsi("main");
        }
        catch {
            Dispose();
            throw;
        }
    }

    private ShaderModule Create(byte[] code, string path)
    {
        fixed (byte* pointer = code) {
            var info = new ShaderModuleCreateInfo {
                SType = StructureType.ShaderModuleCreateInfo,
                CodeSize = (nuint)code.Length,
                PCode = (uint*)pointer
            };
            if (context.Api.CreateShaderModule(context.LogicalDevice, in info, null, out var module) != Result.Success)
                throw new InvalidOperationException($"Failed to create shader module: {path}");
            return module;
        }
    }

    public void Dispose()
    {
        if (Vertex.Handle != 0) context.Api.DestroyShaderModule(context.LogicalDevice, Vertex, null);
        if (Fragment.Handle != 0) context.Api.DestroyShaderModule(context.LogicalDevice, Fragment, null);
        Marshal.FreeHGlobal(EntryPoint);
        Vertex = default;
        Fragment = default;
        EntryPoint = IntPtr.Zero;
    }
}
