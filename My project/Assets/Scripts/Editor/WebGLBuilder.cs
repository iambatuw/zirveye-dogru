using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class WebGLBuilder
{
    private const string ScenePath = "Assets/Scenes/ZirveyeDogru.unity";

    [MenuItem("Tools/Build WebGL (GitHub Pages)")]
    public static void BuildGitHubPages()
    {
        string outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "docs"));
        if (Directory.Exists(outDir))
        {
            Directory.Delete(outDir, true);
        }
        Directory.CreateDirectory(outDir);

        NamedBuildTarget target = NamedBuildTarget.WebGL;

        PlayerSettings.companyName = "ZirveStudios";
        PlayerSettings.productName = "Zirveye Dogru";
        PlayerSettings.defaultWebScreenWidth = 1280;
        PlayerSettings.defaultWebScreenHeight = 720;
        PlayerSettings.runInBackground = true;
        PlayerSettings.stripEngineCode = true;
        PlayerSettings.SetManagedStrippingLevel(target, ManagedStrippingLevel.Medium);
        PlayerSettings.SetIl2CppCodeGeneration(target, Il2CppCodeGeneration.OptimizeSize);
        PlayerSettings.SetApiCompatibilityLevel(target, ApiCompatibilityLevel.NET_Standard);

        // GitHub Pages does not serve custom Content-Encoding headers for .br/.gz files.
        // Enable decompressionFallback so the loader decompresses Brotli payloads in-browser.
        PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Brotli;
        PlayerSettings.WebGL.decompressionFallback = true;
        PlayerSettings.WebGL.exceptionSupport = WebGLExceptionSupport.ExplicitlyThrownExceptionsOnly;
        PlayerSettings.WebGL.debugSymbolMode = WebGLDebugSymbolMode.Off;
        PlayerSettings.WebGL.dataCaching = true;
        PlayerSettings.WebGL.wasm2023 = true;
        PlayerSettings.WebGL.initialMemorySize = 64;
        PlayerSettings.WebGL.maximumMemorySize = 2048;
        PlayerSettings.WebGL.memoryGrowthMode = WebGLMemoryGrowthMode.Geometric;
        PlayerSettings.WebGL.template = "APPLICATION:Default";

        SetWebCodeOptimization("DiskSize");
        AssetDatabase.SaveAssets();

        var opts = new BuildPlayerOptions
        {
            scenes = new[] { ScenePath },
            locationPathName = outDir,
            target = BuildTarget.WebGL,
            options = BuildOptions.None
        };

        BuildReport report = BuildPipeline.BuildPlayer(opts);
        BuildSummary sum = report.summary;

        File.WriteAllText(Path.Combine(outDir, ".nojekyll"), string.Empty);

        Debug.Log($"[WebGLBuilder] {sum.result} | out={outDir} | sizeMB={(sum.totalSize / (1024f * 1024f)):F1} | time={sum.totalTime.TotalSeconds:F1}s | errors={sum.totalErrors} | warnings={sum.totalWarnings}");

        if (sum.result != BuildResult.Succeeded)
        {
            if (Application.isBatchMode)
            {
                EditorApplication.Exit(1);
            }
            throw new Exception($"WebGL build failed: {sum.result} ({sum.totalErrors} errors)");
        }
    }

    private static void SetWebCodeOptimization(string preferredName)
    {
        Type ubs = Type.GetType("UnityEditor.WebGL.UserBuildSettings, UnityEditor.WebGL.Extensions");
        if (ubs == null) return;
        var prop = ubs.GetProperty("codeOptimization");
        if (prop == null) return;
        if (Enum.TryParse(prop.PropertyType, preferredName, out object val))
        {
            prop.SetValue(null, val);
        }
    }
}
