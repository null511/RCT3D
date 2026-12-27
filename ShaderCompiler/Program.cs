using System.Buffers.Binary;
using System.Runtime.InteropServices;
using ShaderDefinitions.Internal;

namespace ShaderCompiler
{
    internal class Program
    {
        private static int Main(string[] args)
        {
            if (args.Length < 2 || (args[0] == "--validate" && args.Length != 2)) {
                Console.WriteLine("Usage: ShaderCompiler <input.slang|shadersDir> <outputDir> | --validate <shadersDir>");
                return 1;
            }

            if (args[0] == "--validate") {
                try {
                    ValidateShaders(args[1]);
                    return 0;
                }
                catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) {
                    Console.WriteLine($"ERROR: Shader validation failed: {ex.Message}");
                    return 4;
                }
            }

            var input = args[0];
            var outputBase = args[1];
            var anyCompiled = false;
            var hasCompilationFailures = false;

            // Ensure Slang native runtime assets are discoverable (from NuGet package runtimes/*/native)
            if (!TryEnsureSlangNativeDependencies(out var nativeMsg)) {
                Console.WriteLine($"ERROR: Could not locate Slang native runtime assets: {nativeMsg}");
                return 2;
            }

            try {
                var singleFile = File.Exists(input);
                var fullInput = Path.GetFullPath(input);
                var shaders = ShaderCatalog.Stages;
                string importRoot;
                if (singleFile) {
                    var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                    shaders = shaders.Where(shader => fullInput.EndsWith(Path.DirectorySeparatorChar + shader.SourcePath, comparison)).ToArray();
                    if (shaders.Count == 0) {
                        Console.WriteLine($"ERROR: Shader file is not in the catalog: {input}");
                        return 1;
                    }
                    importRoot = fullInput[..^(shaders[0].SourcePath.Length + 1)];
                }
                else if (Directory.Exists(input)) {
                    importRoot = fullInput;
                }
                else {
                    Console.WriteLine($"Input path not found: {input}");
                    return 1;
                }
                foreach (var shader in shaders) {
                    var file = Path.Combine(importRoot, shader.SourcePath);
                    if (!File.Exists(file)) {
                        Console.WriteLine($"ERROR: Shader source not found: {file}");
                        hasCompilationFailures = true;
                        continue;
                    }
                    foreach (var features in shader.Variants) {
                        var relativeOutput = shader.OutputPath(features);
                        var outputPath = Path.Combine(outputBase, singleFile ? Path.GetFileName(relativeOutput) : relativeOutput);
                        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
                        var stage = shader.Stage switch { "comp" => "compute", "vert" => "vertex", "frag" => "fragment", _ => throw new InvalidOperationException($"Unknown shader stage {shader.Stage}.") };
                        var ok = CompileStage(file, importRoot, outputPath, stage, shader.EntryPoint, shader.Features, features);
                        anyCompiled |= ok;
                        hasCompilationFailures |= !ok;
                    }
                }

                if (hasCompilationFailures)
                    return 5;

                if (!anyCompiled) {
                    Console.WriteLine("ERROR: No shaders were compiled. Ensure Slang runtime native dependencies are present and shaders contain expected entry points.");
                    return 3;
                }

                return 0;
            }
            catch (Exception ex) {
                Console.WriteLine($"CRITICAL ERROR during shader compile pass: {ex.Message}");
                return 4;
            }
        }

        private static void ValidateShaders(string directory)
        {
            var root = Path.GetFullPath(directory);
            var rootPrefix = Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar;
            var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var expected = new HashSet<string>(comparer);
            foreach (var stage in ShaderCatalog.Stages)
            foreach (var variant in stage.Variants) {
                var path = Path.GetFullPath(Path.Combine(root, stage.OutputPath(variant)));
                if (!expected.Add(path))
                    throw new InvalidDataException($"Duplicate shader catalog output: {path}");
            }
            if (expected.Count == 0)
                throw new InvalidDataException("The shader catalog is empty.");

            var listed = new HashSet<string>(comparer);
            foreach (var entry in File.ReadLines(Path.Combine(root, "manifest.txt"))) {
                var path = Path.GetFullPath(Path.Combine(root, entry));
                if (!path.StartsWith(rootPrefix, comparison) || !path.EndsWith(".spv", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Invalid shader manifest entry: {entry}");
                if (!listed.Add(path))
                    throw new InvalidDataException($"Duplicate shader manifest entry: {entry}");
                if (!expected.Contains(path))
                    throw new InvalidDataException($"Unexpected shader manifest entry: {entry}");
                var bytes = File.ReadAllBytes(path);
                if (bytes.Length < 20 || bytes.Length % sizeof(uint) != 0 || BinaryPrimitives.ReadUInt32LittleEndian(bytes) != 0x07230203)
                    throw new InvalidDataException($"Invalid SPIR-V shader: {path}");
            }
            foreach (var path in expected) {
                if (!listed.Contains(path))
                    throw new InvalidDataException($"Required shader variant missing from manifest: {path}");
            }
            foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)) {
                if (path.EndsWith(".spv", StringComparison.OrdinalIgnoreCase) && !listed.Contains(Path.GetFullPath(path)))
                    throw new InvalidDataException($"Unlisted shader binary: {path}");
            }
            Console.WriteLine($"Validated {listed.Count} catalogued shader variants in {root}.");
        }

        private static bool CompileStage(string file, string importRoot, string outputPath, string stage, string entry, ShaderFeatures supported, ShaderFeatures features)
        {
            var tempDirectory = Path.Combine(Path.GetTempPath(), "rct3d-shader-" + Guid.NewGuid().ToString("N"));
            try {
                var args = new List<string> { file, "-I", importRoot, "-stage", stage, "-entry", entry };
                if (supported != ShaderFeatures.None) {
                    Directory.CreateDirectory(tempDirectory);
                    var sourcePath = Path.Combine(tempDirectory, "features.slang");
                    var modulePath = Path.Combine(tempDirectory, "features.slang-module");
                    var declarations = ShaderCatalog.Features.Where(feature => (supported & feature.Flag) != 0)
                        .Select(feature => $"export static const bool {feature.ConstantName} = {((features & feature.Flag) != 0 ? "true" : "false")};");
                    File.WriteAllLines(sourcePath, declarations);
                    var module = Slangc.NET.SlangCompiler.Compile(new[] { sourcePath, "-o", modulePath });
                    File.WriteAllBytes(modulePath, module);
                    args.Add(modulePath);
                }
                args.AddRange(["-target", "spirv"]);
                var bytes = Slangc.NET.SlangCompiler.Compile(args.ToArray());
                if (bytes is not { Length: > 0 }) {
                    Console.WriteLine($" Warning: {stage} compile produced no output for {file}");
                }
                else {
                    File.WriteAllBytes(outputPath, bytes);
                    Console.WriteLine($" Wrote: {outputPath}");
                    return true;
                }
            }
            catch (Exception ex) {
                Console.WriteLine($" Error: {stage} compile failed for {file}: {ex.Message}");
            }
            finally {
                if (Directory.Exists(tempDirectory))
                    Directory.Delete(tempDirectory, true);
            }

            try {
                File.Delete(outputPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                Console.WriteLine($" ERROR: Could not remove stale shader output '{outputPath}': {ex.Message}");
            }
            return false;
        }

        private static bool TryEnsureSlangNativeDependencies(out string message)
        {
            message = string.Empty;

            try {
                var slangType = typeof(Slangc.NET.SlangCompiler);
                var asmPath = slangType.Assembly.Location;

                if (string.IsNullOrEmpty(asmPath) || !File.Exists(asmPath)) {
                    message = $"Could not locate Slang managed assembly location ('{asmPath}').";
                    return false;
                }

                var dir = Path.GetDirectoryName(asmPath) ?? string.Empty;
                var compilerName = OperatingSystem.IsWindows() ? "slang-compiler.dll" : "libslang-compiler.so";
                var pluginName = OperatingSystem.IsWindows() ? "slang-glslang.dll" : "libslang-glslang-2026.14.1.so";
                if (File.Exists(Path.Combine(dir, compilerName)) && File.Exists(Path.Combine(dir, pluginName))) {
                    AddNativeSearchPath(dir);
                    NativeLibrary.Load(Path.Combine(dir, pluginName));
                    message = dir;
                    return true;
                }

                // Walk up to package root (common layout: .../packages/slangc.net/<version>/lib/<tfm>/)
                var packageRoot = Directory.GetParent(dir)?.Parent?.Parent?.FullName;
                if (string.IsNullOrEmpty(packageRoot) || !Directory.Exists(packageRoot)) {
                    // Fallback: search near assembly for runtimes
                    packageRoot = Path.GetDirectoryName(dir) ?? string.Empty;
                }

                var runtimesDir = Path.Combine(packageRoot, "runtimes");
                if (!Directory.Exists(runtimesDir)) {
                    // Sometimes native assets are copied to output; check assembly dir
                    runtimesDir = dir;
                }

                // Search for candidate native dirs that contain slang-glslang or spirv-opt
                var candidates = Directory.Exists(runtimesDir)
                    ? Directory.GetDirectories(runtimesDir, "*", SearchOption.AllDirectories)
                    : Array.Empty<string>();

                foreach (var c in candidates) {
                    // look for native folder
                    if (!Path.GetFileName(c).Equals("native", StringComparison.OrdinalIgnoreCase)) continue;
                    if (Path.GetFileName(Path.GetDirectoryName(c)) != RuntimeInformation.RuntimeIdentifier) continue;
                    var files = Directory.GetFiles(c);

                    foreach (var f in files) {
                        var name = Path.GetFileNameWithoutExtension(f).ToLowerInvariant();
                        if (!name.Contains("slang-glslang") && !name.Contains("spirv-opt") && !name.Contains("slang")) continue;

                        // Add this native dir to PATH/LD_LIBRARY_PATH/DYLD_LIBRARY_PATH
                        AddNativeSearchPath(c);
                        message = c;
                        return true;
                    }
                }

                // As a last resort, check assembly directory itself for native libs
                foreach (var f in Directory.GetFiles(dir)) {
                    var name = Path.GetFileNameWithoutExtension(f).ToLowerInvariant();
                    if (!name.Contains("slang-glslang") && !name.Contains("spirv-opt") && !name.Contains("slang")) continue;

                    AddNativeSearchPath(dir);
                    message = dir;
                    return true;
                }

                // Fallback: probe global NuGet package cache for Slangc.NET native runtimes
                var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                var nugetPackages = Path.Combine(userProfile, ".nuget", "packages", "slangc.net");

                if (Directory.Exists(nugetPackages)) {
                    var versions = Directory.GetDirectories(nugetPackages);
                    // Choose latest version by name sort (semver-ish)
                    var latest = versions.OrderByDescending(p => p).FirstOrDefault();

                    if (!string.IsNullOrEmpty(latest) && Directory.Exists(latest)) {
                        var runtimesRoot = Path.Combine(latest, "runtimes");

                        if (Directory.Exists(runtimesRoot)) {
                            var nativeDirs = Directory.GetDirectories(runtimesRoot, "native", SearchOption.AllDirectories);

                            foreach (var nd in nativeDirs) {
                                if (Path.GetFileName(Path.GetDirectoryName(nd)) != RuntimeInformation.RuntimeIdentifier) continue;
                                var nativeFiles = Directory.GetFiles(nd);

                                foreach (var nf in nativeFiles) {
                                    var nname = Path.GetFileNameWithoutExtension(nf).ToLowerInvariant();
                                    if (!nname.Contains("slang-glslang") && !nname.Contains("spirv-opt") && !nname.Contains("slang")) continue;

                                    AddNativeSearchPath(nd);
                                    message = nd;
                                    return true;
                                }
                            }
                        }
                    }
                }

                message = "Could not find native runtimes under NuGet package 'runtimes/*/native', assembly output directory, or global NuGet cache.";
                return false;
            }
            catch (Exception ex) {
                message = ex.Message;
                return false;
            }
        }

        private static void AddNativeSearchPath(string nativeDir)
        {
            if (!Directory.Exists(nativeDir)) return;

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) {
                var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;

                if (!path.Split(Path.PathSeparator).Contains(nativeDir, StringComparer.OrdinalIgnoreCase)) {
                    path = nativeDir + Path.PathSeparator + path;
                    Environment.SetEnvironmentVariable("PATH", path);
                }
            }
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux)) {
                var ld = Environment.GetEnvironmentVariable("LD_LIBRARY_PATH") ?? string.Empty;

                if (!ld.Split(Path.PathSeparator).Contains(nativeDir, StringComparer.Ordinal)) {
                    ld = nativeDir + Path.PathSeparator + ld;
                    Environment.SetEnvironmentVariable("LD_LIBRARY_PATH", ld);
                }
            }
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) {
                var dyld = Environment.GetEnvironmentVariable("DYLD_LIBRARY_PATH") ?? string.Empty;

                if (!dyld.Split(Path.PathSeparator).Contains(nativeDir, StringComparer.Ordinal)) {
                    dyld = nativeDir + Path.PathSeparator + dyld;
                    Environment.SetEnvironmentVariable("DYLD_LIBRARY_PATH", dyld);
                }
            }
        }
    }
}
