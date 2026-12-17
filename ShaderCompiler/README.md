# ShaderCompiler

This .NET 10 build tool compiles the viewer's Slang shaders into SPIR-V using Slangc.NET. The viewer project invokes it automatically; it is not needed when running a packaged release. The compiler loads the native Slang runtime for the build host, which may differ from the publish target.

To compile shaders manually from the repository root:

```powershell
dotnet run --project .\ShaderCompiler\ShaderCompiler.csproj -- .\RCT3DViewer\Shaders .\artifacts\shaders
```

The tool accepts a single `.slang` file or a directory and an output directory. In a normal viewer build, the compiled stages and the generated `Shaders/manifest.txt` must accompany the executable. See [viewer development](../RCT3DViewer/README.md) for the full build.
