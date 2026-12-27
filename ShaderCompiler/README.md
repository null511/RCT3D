# ShaderCompiler

This .NET 10 build tool compiles the viewer's Slang shaders into SPIR-V using Slangc.NET. The viewer project invokes it automatically; it is not needed when running a packaged release. The compiler loads the native Slang runtime for the build host, which may differ from the publish target.

To compile shaders manually from the repository root:

```powershell
dotnet run --project .\ShaderCompiler\ShaderCompiler.csproj -- .\ShaderDefinitions\Shaders .\artifacts\shaders
```

The tool accepts the shader source directory or a catalogued `.slang` file and an output directory. Single-file compilation writes that shader's stages and variants directly to the output directory. `ShaderDefinitions` provides the shared stage, feature, and supported-variant catalog used by both the compiler and viewer. For each feature combination, the compiler links a generated module exporting typed Slang constants before generating SPIR-V; the viewer selects the corresponding precompiled pipeline. The normal viewer build generates `Shaders/manifest.txt`; it and every declared compiled variant must accompany the executable. Release packaging runs `ShaderCompiler --validate <shadersDir>` to check the manifest and binaries against that catalog. See [viewer development](../RCT3DViewer/README.md) for the full build.
