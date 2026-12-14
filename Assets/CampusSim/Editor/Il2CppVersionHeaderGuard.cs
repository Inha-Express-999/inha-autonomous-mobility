using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// IL2CPP compiles the generated C++ with the project root as the working directory and passes -I".".
/// Windows file names are case-insensitive, so the root project version file "VERSION" shadows the
/// C++ standard header &lt;version&gt; that the Android NDK libc++ includes. The compiler then reads
/// "0.6.7.0" as C++ and every IL2CPP build fails ("expected unqualified-id" in version(1,1)).
/// The root VERSION file stays the single version source; it is moved aside only while an IL2CPP
/// player build runs and is always restored afterwards (also on the next domain load after a crash).
/// </summary>
[InitializeOnLoad]
public static class Il2CppVersionHeaderGuard
{
    private const string VersionPath = "VERSION";
    private const string HiddenPath = "VERSION.il2cpp-build-hidden";
    private static IDisposable hookScope;

    static Il2CppVersionHeaderGuard()
    {
        Restore();
        // Covers the legacy Build Settings window. Unity 6 Build Profiles and direct
        // BuildPipeline.BuildPlayer calls are covered by BuildHook below.
        BuildPlayerWindow.RegisterBuildPlayerHandler(options =>
        {
            using (HideFor(options.target)) BuildPlayerWindow.DefaultBuildMethods.BuildPlayer(options);
        });
    }

    public static IDisposable HideFor(BuildTarget target)
    {
        var group = BuildPipeline.GetBuildTargetGroup(target);
        if (PlayerSettings.GetScriptingBackend(NamedBuildTarget.FromBuildTargetGroup(group)) != ScriptingImplementation.IL2CPP)
            return new Scope(false);
        if (!File.Exists(VersionPath) || File.Exists(HiddenPath)) return new Scope(false);
        File.Move(VersionPath, HiddenPath);
        Debug.Log("Il2CppVersionHeaderGuard: VERSION moved aside for the IL2CPP build (it shadows the C++ <version> header).");
        return new Scope(true);
    }

    private static void Restore()
    {
        if (!File.Exists(HiddenPath)) return;
        if (File.Exists(VersionPath))
        {
            Debug.LogWarning("Il2CppVersionHeaderGuard: both VERSION and " + HiddenPath + " exist; keeping VERSION. Check and delete the hidden copy.");
            return;
        }
        File.Move(HiddenPath, VersionPath);
    }

    private static void DisposeHookScope()
    {
        hookScope?.Dispose();
        hookScope = null;
    }

    private static void RestoreWhenBuildEnds()
    {
        if (BuildPipeline.isBuildingPlayer) return;
        EditorApplication.update -= RestoreWhenBuildEnds;
        DisposeHookScope();
    }

    private sealed class BuildHook : IPreprocessBuildWithReport, IPostprocessBuildWithReport
    {
        public int callbackOrder => int.MaxValue;

        public void OnPreprocessBuild(BuildReport report)
        {
            DisposeHookScope();
            hookScope = HideFor(report.summary.platform);
            // IPostprocessBuildWithReport is not invoked when a build fails or is cancelled.
            EditorApplication.update -= RestoreWhenBuildEnds;
            EditorApplication.update += RestoreWhenBuildEnds;
        }

        public void OnPostprocessBuild(BuildReport report)
        {
            EditorApplication.update -= RestoreWhenBuildEnds;
            DisposeHookScope();
        }
    }

    private sealed class Scope : IDisposable
    {
        private bool active;
        public Scope(bool active) { this.active = active; }
        public void Dispose()
        {
            if (!active) return;
            active = false;
            Restore();
        }
    }
}
